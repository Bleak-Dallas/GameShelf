#requires -Version 7.0
param([switch]$CheckMenu)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$version=([xml](Get-Content -Raw "$root/app/GameShelf.csproj")).Project.PropertyGroup.Version
$msi=Get-Item "$root/dist/$version/GameShelf-$version-win-x64.msi"
$target=Join-Path $root ".local\QA $([guid]::NewGuid().ToString('N').Substring(0,8))"
if(Test-Path -LiteralPath $target){throw 'Test path already exists'}
$stage=Get-Content "$root/.local/sync-stage.txt"
$process=Start-Process -FilePath "$env:WINDIR\System32\msiexec.exe" -ArgumentList "/a ""$($msi.FullName)"" TARGETDIR=""$target"" /qn /norestart /L*v ""$root\.local\extract.log""" -WindowStyle Hidden -Wait -PassThru
if($process.ExitCode){throw "MSI extraction failed: $($process.ExitCode)"}
$folder=(Get-ChildItem -LiteralPath $target -Recurse -Filter GameShelf.exe -File | Select-Object -First 1).DirectoryName
$expected=@{
    'GameShelf.exe'="$root/.local/payload/GameShelf.exe"
    'Notices.txt'="$root/.local/payload/Notices.txt"
    'GameShelf Guide.txt'="$root/packaging/GameShelf Guide.txt"
}
foreach($file in (Get-ChildItem -LiteralPath $stage -File -Recurse -Force)){
    $expected["Sync\$([IO.Path]::GetRelativePath($stage,$file.FullName))"]=$file.FullName
}
$actual=@(Get-ChildItem -LiteralPath $target -File -Recurse -Force | Where-Object Name -ne $msi.Name)
if($expected.Count -ne $actual.Count){ throw "Unexpected file count: $($actual.Count) vs $($expected.Count)" }
foreach($file in $actual){
    $relative=[IO.Path]::GetRelativePath($folder,$file.FullName)
    if(!$expected.ContainsKey($relative) -or (Get-FileHash -LiteralPath $expected[$relative]).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash){
        throw "Unexpected payload: $relative"
    }
}
"Verified all $($actual.Count) files against the approved build inputs"
$testDir=New-Item -ItemType Directory -Path "$target\Test runner"
Copy-Item -Path "$root/tests/bin/Release/net10.0-windows/*" -Destination $testDir.FullName -Recurse
Copy-Item -LiteralPath "$folder/Sync" -Destination "$testDir/Sync" -Recurse
& "$testDir/Checks.exe" --packaged
if($LASTEXITCODE){throw 'Packaged tool check failed'}
if($CheckMenu){
    & "$testDir/Checks.exe" --menu
    if($LASTEXITCODE){throw 'Accounts menu visibility check failed'}
}
Copy-Item -LiteralPath "$root/sync/Verify-Offline.ps1" -Destination "$folder/Sync"
& "$folder/Sync/PowerShell/pwsh.exe" -NoProfile -NonInteractive -File "$folder/Sync/Verify-Offline.ps1"
if($LASTEXITCODE){throw 'Offline setup test failed'}
& "$folder/Sync/legendary.exe" --version
if($LASTEXITCODE){throw 'Epic client failed'}
$folder | Set-Content "$root/.local/verified-folder.txt"
