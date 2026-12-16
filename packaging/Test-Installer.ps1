#requires -Version 7.0
param([string]$Version='1.1.1')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$installer=New-Object -ComObject WindowsInstaller.Installer
$upgrade='{CAB4F509-BA1B-4870-91D7-CF7D4ECD81DB}'
$menu=Join-Path ([Environment]::GetFolderPath('Programs')) 'GameShelf'
$reg='HKCU:\Software\GameShelf'
if($installer.RelatedProducts($upgrade).Count -or (Test-Path $reg) -or (Test-Path $menu)){
    throw 'A GameShelf installation or menu already exists. Run the installer test on a clean profile.'
}
$msi=(Get-Item "$root\dist\$Version\GameShelf-$Version-win-x64.msi").FullName
$env:DOTNET_ROLL_FORWARD='Major'
Push-Location $root
try {
    & .\.local\tools\wix.exe build packaging/GameShelf.wxs .local/Sync.wxs -arch x64 -d Version=0.9.0 -intermediateFolder .local/wixupgrade -pdbtype none -out .local/TestUpgrade.msi
    if($LASTEXITCODE){throw 'Could not build the older MSI fixture'}
} finally {Pop-Location}
$old=(Get-Item "$root\.local\TestUpgrade.msi").FullName
$target=Join-Path $root ".local\Install check $([guid]::NewGuid())"
function Invoke-GameShelfInstaller([string]$Mode,[string]$Package,[string]$Step){
    $log="$root\.local\msi-$Step.log"
    $process=Start-Process -FilePath "$env:WINDIR\System32\msiexec.exe" -ArgumentList "$Mode ""$Package"" INSTALLFOLDER=""$target"" /qn /norestart /L*v ""$log""" -WindowStyle Hidden -Wait -PassThru
    if($process.ExitCode -ne 0){throw "MSI $Step failed with code $($process.ExitCode). See $log"}
}
$installed=$null
try {
    Invoke-GameShelfInstaller /i $old baseline
    $installed=$old
    if((Get-ItemPropertyValue $reg InstalledVersion) -ne '0.9.0'){throw 'Test baseline installation failed'}
    Invoke-GameShelfInstaller /i $msi upgrade
    $installed=$msi
    if((Get-ItemPropertyValue $reg InstalledVersion) -ne $Version -or $installer.RelatedProducts($upgrade).Count -ne 1){throw 'Upgrade registration failed'}
    foreach($file in @('GameShelf.exe','Notices.txt','GameShelf Guide.txt')){
        $expected=if($file -eq 'GameShelf Guide.txt'){"$root\packaging\$file"}else{"$root\.local\payload\$file"}
        if((Get-FileHash "$target\$file").Hash -ne (Get-FileHash $expected).Hash){throw "Incorrect installed payload $file"}
    }
    if(!(Test-Path "$menu\GameShelf.lnk") -or !(Test-Path "$menu\GameShelf Guide.lnk")){throw 'Missing Start menu shortcuts'}
    'Per-user install, upgrade, paths with spaces, both shortcuts and file hashes verified.'
} finally {
    if($installed){Invoke-GameShelfInstaller /x $installed uninstall}
}
if((Test-Path "$target\GameShelf.exe") -or (Test-Path "$menu\GameShelf.lnk") -or $installer.RelatedProducts($upgrade).Count){throw 'Uninstall left registered package or files'}
'Uninstall verified.'
