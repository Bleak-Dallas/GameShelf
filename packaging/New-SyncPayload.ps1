#requires -Version 7.0
param([switch]$Offline)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$cache=New-Item -ItemType Directory -Path "$root/.local/deps" -Force
function Get-VerifiedPackage([string]$Name,[string]$Url,[string]$Hash){
    $path=Join-Path $cache.FullName $Name
    if(!(Test-Path -LiteralPath $path)){
        if($Offline){throw "Missing $Name in .local/deps. Run Build.ps1 online first."}
        Invoke-WebRequest -Uri $Url -OutFile $path -TimeoutSec 300
    }
    if((Get-FileHash -LiteralPath $path).Hash -ne $Hash){throw "Checksum mismatch for $Name"}
    return $path
}
$legendary=Get-VerifiedPackage 'legendary.exe' 'https://github.com/legendary-gl/legendary/releases/download/0.21.1/legendary_windows_x64.exe' '6BE77857DC0A6DD33EA7442CE8B5291944EC6DA53757F81CA95B57CE794BAF5B'
$source=Get-VerifiedPackage 'legendary-0.21.1-source.zip' 'https://codeload.github.com/legendary-gl/legendary/zip/refs/tags/0.21.1' '967E0D68BE7AA7CF7341A763B4C4C3862912D87337085D7FC35C7C6607741BDA'
$runtime=Get-VerifiedPackage 'PowerShell.zip' 'https://github.com/PowerShell/PowerShell/releases/download/v7.7.1/PowerShell-7.7.1-win-x64.zip' '8F4C3878C8DA9A5A599C23294FD585AB3C4269A4EC140CF18B7904CDCA132A48'

# Stage only approved files and a fresh extraction of the verified upstream runtime.
$stage=New-Item -ItemType Directory -Path "$root/.local/stage-$([guid]::NewGuid())/Sync"
Copy-Item -LiteralPath $legendary,$source,"$root/sync/Setup-GameLibrary.ps1","$root/sync/Export-GameLibrary.ps1" -Destination $stage.FullName
$zip=[IO.Compression.ZipFile]::OpenRead($source)
try { [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('legendary-0.21.1/LICENSE'),"$stage/Legendary-LICENSE.txt") }
finally { $zip.Dispose() }
[IO.Compression.ZipFile]::ExtractToDirectory($runtime,"$stage/PowerShell")
# Each installed folder has a stable per-user component. No user data is harvested.
function Write-SyncDirectory([IO.DirectoryInfo]$Dir) {
    $rel=[IO.Path]::GetRelativePath($stage.Parent.FullName,$Dir.FullName)
    $digest=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($rel)))
    $id="Sync$($digest.Substring(0,24))"
    $guid=([guid]::ParseExact($digest.Substring(0,32),'N')).ToString()
    $name=[Security.SecurityElement]::Escape($Dir.Name)
    '<Directory Name="{0}" Id="D{1}">' -f $name,$id
    '<Component Id="{0}" Guid="{1}">' -f $id,$guid
    '<RegistryValue Root="HKCU" Key="Software\GameShelf\Sync" Name="{0}" Type="integer" Value="1" KeyPath="yes"/>' -f $id
    '<RemoveFolder Id="Remove{0}" On="uninstall"/>' -f $id
    $i=0
    foreach($f in ($Dir.GetFiles() | Sort-Object Name)){
        '<File Id="F{0}_{1}" Source="{2}"/>' -f $id,($i++),[Security.SecurityElement]::Escape($f.FullName)
    }
    '</Component>'
    foreach($child in ($Dir.GetDirectories() | Sort-Object Name)){Write-SyncDirectory $child}
    '</Directory>'
}
$rows=@(Write-SyncDirectory $stage)
@(
    '<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs"><Fragment><DirectoryRef Id="INSTALLFOLDER">'
    $rows
    '</DirectoryRef><ComponentGroup Id="SyncTools">'
    foreach($line in $rows){if($line -match '^<Component Id="([^"]+)"'){ '<ComponentRef Id="{0}"/>' -f $Matches[1] }}
    '</ComponentGroup></Fragment></Wix>'
) | Set-Content "$root/.local/Sync.wxs"
$stage.FullName | Set-Content "$root/.local/sync-stage.txt"
