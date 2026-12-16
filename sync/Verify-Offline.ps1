#requires -Version 7.0
# Offline contract checks: no store requests or credentials required.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Export-GameLibrary.ps1"
$scratch = Join-Path ([System.IO.Path]::GetTempPath()) ('game-library-check-' + [guid]::NewGuid())
$OutputDirectory = $scratch
$StateDirectory = Join-Path $scratch '.private'
$SteamId = '00000000000000000'
$envKeyBefore = $env:STEAM_API_KEY
$envIdBefore = $env:STEAM_ID
$env:STEAM_API_KEY = 'offline-test'

function Assert-True($Condition, $Message) {
    if (-not $Condition) { throw $Message }
}

try {
    if ($IsWindows) {
        New-Item -ItemType Directory -Path $scratch | Out-Null
        $fakeExe = Join-Path $scratch 'legendary.ps1'
        @'
switch ($args[0]) {
    'auth' { Set-Content "$PSScriptRoot/auth-check" 'ok' }
    'list-games' { '[{"app_name":"test","app_title":"Epic game"}]' }
    default { exit 1 }
}
exit 0
'@ | Set-Content -LiteralPath $fakeExe
        $env:STEAM_ID = $null
        $env:STEAM_API_KEY = $null
        function Start-Process { param($Url) Assert-True ($Url -like 'https://auth.gog.com/*') 'Wrong login page' }
        function Read-Host {
            param($Prompt, [switch]$AsSecureString)
            switch -Wildcard ($Prompt) {
                '*SteamID64*' { return '00000000000000000' }
                'Steam Web*' { $value = 'fake-steam-key' }
                'Paste*' { $value = 'https://embed.gog.com/on_login_success?code=test-code' }
                default { throw 'Unexpected prompt' }
            }
            Assert-True $AsSecureString.IsPresent 'Secret prompt must be hidden'
            ConvertTo-SecureString $value -AsPlainText -Force
        }
        function Invoke-RestMethod {
            param($Uri, $Headers, $TimeoutSec)
            switch -Regex ($Uri) {
                'GetOwnedGames' {
                    Assert-True ($Uri.Contains('key=fake-steam-key') -and $Uri.Contains('steamid=00000000000000000')) 'Steam credentials mismatch'
                    return @{ response = @{ game_count = 0 } }
                }
                'auth.gog.com/token' {
                    Assert-True ($Uri.Contains('code=test-code') -or $Uri.Contains('refresh_token=fake-refresh')) 'GOG credentials mismatch'
                    return @{ access_token = 'fake-access'; refresh_token = 'fake-refresh' }
                }
                'getFilteredProducts' { return @{ products = @(); totalPages = 1 } }
                default { throw 'Unexpected store request' }
            }
        }
        $options = @{ StateDirectory = $StateDirectory; LegendaryPath = $fakeExe }
        & "$PSScriptRoot/Setup-GameLibrary.ps1" @options
        Assert-True (Test-Path "$scratch/auth-check") 'Epic auth was skipped'
        Assert-True (-not (Select-String -Path "$StateDirectory/*.xml" -Pattern 'fake-steam-key|fake-refresh')) 'Secret saved in plaintext'
        function Read-Host { throw 'Unexpected prompt after setup' }
        & "$PSScriptRoot/Export-GameLibrary.ps1" @options -OutputDirectory $scratch
        Assert-True ((Import-Csv "$scratch/game-library.csv").Store -eq 'Epic') 'Epic export failed'
        $env:STEAM_API_KEY = 'invalid-key'
        $failed = $false
        try { & "$PSScriptRoot/Setup-GameLibrary.ps1" @options -Stores Steam -SteamId $SteamId } catch { $failed = $true }
        Assert-True $failed 'Invalid Steam credentials accepted'
        $env:STEAM_API_KEY = $null
        & "$PSScriptRoot/Export-GameLibrary.ps1" @options -Stores Steam -OutputDirectory $scratch
        Write-Host 'Offline setup and credential reuse checks passed.'
    }
    $env:STEAM_API_KEY = 'offline-test'
    function Invoke-LibraryJson {
        param($Uri, $Headers)
        switch -Regex ($Uri) {
            'GetOwnedGames' {
                return @{ response = @{ game_count = 1; games = @(@{
                    appid = 42; name = 'Game, "Deluxe"'; playtime_forever = 123
                }) } }
            }
            'page=1$' {
                return @{ totalPages = 2; products = @(@{ id = 1; title = 'Café' }) }
            }
            'page=2$' {
                return @{ totalPages = 2; products = @(@{ id = 2; title = 'Second game' }) }
            }
            default { throw 'Unexpected offline request' }
        }
    }
    function Get-GogAccessToken { 'offline-token' }
    $Stores = @('Steam', 'GOG')
    Export-GameLibraries
    $csv = @(Import-Csv (Join-Path $scratch 'game-library.csv'))
    $json = Get-Content (Join-Path $scratch 'game-library.json') -Raw | ConvertFrom-Json
    Assert-True ($csv.Count -eq 3) 'GOG pagination or combined export failed'
    Assert-True ($json.Entries.Count -eq 3) 'JSON entry count mismatch'
    Assert-True ($csv.Title -contains 'Café') 'UTF-8 round trip failed'
    Assert-True ($csv.Title -contains 'Game, "Deluxe"') 'CSV escaping failed'
    Assert-True (($csv | Where-Object Store -eq Steam).PlaytimeMinutes -eq '123') 'Playtime lost'

    $before = Get-Content (Join-Path $scratch 'game-library.json') -Raw
    function Invoke-LibraryJson { @{ response = @{} } }
    $failed = $false
    try { Export-GameLibraries } catch { $failed = $true }
    Assert-True $failed 'Private Steam library must fail, not become an empty library'
    Assert-True ((Get-Content (Join-Path $scratch 'game-library.json') -Raw) -eq $before) 'Failed fetch replaced output'

    function Invoke-LibraryJson { @{ response = @{ game_count = 0 } } }
    $Stores = @('Steam')
    Export-GameLibraries
    $empty = Get-Content (Join-Path $scratch 'game-library.json') -Raw | ConvertFrom-Json
    Assert-True ($empty.Entries.Count -eq 0) 'Empty library did not export'
    Assert-True ((Get-Content (Join-Path $scratch 'game-library.csv')).StartsWith('"Store"')) 'Empty CSV missing header'
    Write-Host 'Offline checks passed: pagination, export, Unicode, quoting, playtime, failure preservation, empty libraries.'
} finally {
    $env:STEAM_ID = $envIdBefore
    $env:STEAM_API_KEY = $envKeyBefore
    # Delete only this check's uniquely named directory under the system temp path.
    $resolvedScratch = [System.IO.Path]::GetFullPath($scratch)
    $resolvedTemp = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if ($resolvedScratch.StartsWith($resolvedTemp, [System.StringComparison]::OrdinalIgnoreCase) -and
        (Split-Path $resolvedScratch -Leaf) -like 'game-library-check-*' -and
        (Test-Path -LiteralPath $resolvedScratch)) {
        Remove-Item -LiteralPath $resolvedScratch -Recurse -Force
    }
}
