#requires -Version 7.0
param([switch]$Offline)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
Push-Location (Split-Path $PSScriptRoot)
try {
    $env:DOTNET_CLI_HOME="$PWD\.local"
    $env:DOTNET_ROLL_FORWARD='Major'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
    $env:DOTNET_NOLOGO='1'
    $source='https://api.nuget.org/v3/index.json'
    $version=([xml](Get-Content -Raw app/GameShelf.csproj)).Project.PropertyGroup.Version
    $wix="$PWD\.local\tools\wix.exe"
    $params=@('-r','win-x64','-p:SelfContained=true','-p:PublishSingleFile=true',
        "-p:NuGetLockFilePath=$PWD\.local\release.lock.json",
        "-p:BaseIntermediateOutputPath=$PWD\.local\obj-release/",'-p:DefaultItemExcludes=obj/**')
    if(!$Offline){
        if(!(Test-Path $wix)){
            dotnet tool install wix --tool-path .local/tools --version 4.0.6 --allow-roll-forward --add-source $source
        }
        dotnet restore app --source $source @params
    }
    dotnet publish app -c Release --no-restore @params -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:UseSharedCompilation=false -o .local/payload
    $assets=Get-Content -Raw .local/obj-release/project.assets.json | ConvertFrom-Json -AsHashtable
    $packages=$assets.packageFolders.Keys | Select-Object -First 1
    $runtime=($assets.project.frameworks.Values.downloadDependencies | Where-Object name -eq Microsoft.NETCore.App.Runtime.win-x64 | Select-Object -First 1).version.Split(',')[0].Trim('[',']',' ')
    $net=Join-Path $packages "microsoft.netcore.app.runtime.win-x64/$runtime"
    $desktop=Join-Path $packages "microsoft.windowsdesktop.app.runtime.win-x64/$runtime"
    & "$PSScriptRoot/New-SyncPayload.ps1" -Offline:$Offline
    @(
        'Legendary 0.21.1 (GPL v3). License and matching source in Sync. https://github.com/legendary-gl/legendary/releases/tag/0.21.1'
        'PowerShell 7.7.1 (MIT). License and notices in Sync/PowerShell. https://github.com/PowerShell/PowerShell/releases/tag/v7.7.1'
        'Microsoft.Data.Sqlite and .NET Runtime / Microsoft and .NET Foundation contributors'
        Get-Content -Raw "$net/LICENSE.TXT"
        Get-Content -Raw "$desktop/LICENSE"
        Get-Content -Raw "$net/THIRD-PARTY-NOTICES.TXT"
        'SQLitePCLRaw.core and SQLitePCLRaw.provider.winsqlite3 / Copyright 2014-2024 SourceGear, LLC'
        Get-Content -Raw packaging/Apache-2.0.txt
    ) | Set-Content .local/payload/Notices.txt
    $name="GameShelf-$version-win-x64"
    $release=New-Item -ItemType Directory -Force "dist/$version"
    & $wix build packaging/GameShelf.wxs .local/Sync.wxs -arch x64 -d "Version=$version" -intermediateFolder .local/wixobj -pdbtype none -out "$release/$name.msi"
    Copy-Item -LiteralPath 'packaging/GameShelf Guide.txt' -Destination $release.FullName -Force
    "$((Get-FileHash "$release/$name.msi").Hash)  $name.msi" | Set-Content "$release/SHA256SUMS.txt" -Encoding ascii
} finally { Pop-Location }
