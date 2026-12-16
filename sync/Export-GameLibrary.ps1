#requires -Version 7.0
<#
.SYNOPSIS
Export owned library entries from Steam, GOG and Epic to CSV and JSON.
.EXAMPLE
./Export-GameLibrary.ps1 -GogLogin
#>
[CmdletBinding()]
param(
    [ValidateSet('Steam', 'GOG', 'Epic')]
    [string[]]$Stores = @('Steam', 'GOG', 'Epic'),
    [string]$SteamId = $env:STEAM_ID,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'output'),
    [string]$StateDirectory = (Join-Path $env:LOCALAPPDATA 'GameShelf/Accounts'),
    [string]$LegendaryPath = $(if (Test-Path -LiteralPath "$PSScriptRoot/legendary.exe" -PathType Leaf) {
        "$PSScriptRoot/legendary.exe"
    } else { 'legendary' }),
    [switch]$GogLogin
)

$ErrorActionPreference = 'Stop'

function Invoke-LibraryJson {
    param([string]$Uri, [hashtable]$Headers = @{})
    try {
        Invoke-RestMethod -Uri $Uri -Headers $Headers -TimeoutSec 60
    } catch {
        # Request URLs can contain API keys or login tokens. Never echo them.
        throw 'Store request failed. Check your connection, credentials, and account privacy settings.'
    }
}

function New-QueryString {
    param([hashtable]$Values)
    ($Values.GetEnumerator() | ForEach-Object {
        '{0}={1}' -f [uri]::EscapeDataString($_.Key), [uri]::EscapeDataString([string]$_.Value)
    }) -join '&'
}

function New-LibraryEntry {
    param([string]$Store, [string]$Id, [string]$Title, $Minutes = $null)
    if (-not $Id -or -not $Title) { throw "$Store returned an entry without an ID or title." }
    [pscustomobject][ordered]@{
        Store = $Store
        Id = $Id
        Title = $Title
        PlaytimeMinutes = $Minutes
    }
}

function Get-SteamLibrary {
    param([pscredential]$Credential)
    $key = $env:STEAM_API_KEY
    $credentialPath = Join-Path $StateDirectory 'steam.xml'
    if ($Credential) {
        $SteamId = $Credential.UserName
        $key = $Credential.GetNetworkCredential().Password
    } elseif ((-not $SteamId -or -not $key) -and (Test-Path -LiteralPath $credentialPath)) {
        if (-not $IsWindows) { throw 'Saved Steam credentials require Windows.' }
        $saved = Import-Clixml -LiteralPath $credentialPath
        if (-not $SteamId) { $SteamId = $saved.UserName }
        if (-not $key -and $SteamId -eq $saved.UserName) {
            $key = $saved.GetNetworkCredential().Password
        }
    }
    if ($SteamId -notmatch '^\d{17}$') { throw 'Set STEAM_ID or pass -SteamId with your 17-digit SteamID64.' }
    if (-not $key) {
        $secret = Read-Host 'Steam Web API key (input hidden)' -AsSecureString
        $key = [System.Net.NetworkCredential]::new('', $secret).Password
    }
    $query = New-QueryString @{
        key = $key; steamid = $SteamId; include_appinfo = 1
        include_played_free_games = 1; skip_unvetted_apps = 0
    }
    $data = Invoke-LibraryJson "https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/?$query"
    if ($null -eq $data.response.game_count) {
        throw 'Steam did not expose a library. Check the API key, Steam ID and Game details privacy.'
    }
    $games = @($data.response.games | Where-Object { $null -ne $_ })
    if ($games.Count -ne [int]$data.response.game_count) { throw 'Steam returned an incomplete library.' }
    foreach ($game in $games) {
        New-LibraryEntry 'Steam' ([string]$game.appid) $game.name $game.playtime_forever
    }
}

function Get-GogAccessToken {
    if (-not $IsWindows) { throw 'GOG token storage in this script requires Windows (DPAPI).' }
    $tokenPath = Join-Path $StateDirectory 'gog-refresh-token.xml'
    $values = @{
        client_id = '46899977096215655'
        # Public Galaxy application credential also used by community GOG clients.
        client_secret = '9d85c43b1482497dbbce61f6e4aa173a433796eeae2ca8c5f6129f2dc4de46d9'
    }
    if ($GogLogin) {
        $redirect = 'https://embed.gog.com/on_login_success?origin=client'
        $loginQuery = New-QueryString @{
            client_id = $values.client_id; redirect_uri = $redirect
            response_type = 'code'; layout = 'client2'
        }
        $loginUrl = "https://auth.gog.com/auth?$loginQuery"
        Write-Host "Sign in to GOG in your browser: $loginUrl"
        Start-Process $loginUrl
        $secret = Read-Host 'Paste the final redirect URL or its code value (input hidden)' -AsSecureString
        $inputValue = [System.Net.NetworkCredential]::new('', $secret).Password.Trim()
        if ($inputValue -match '^https?://') {
            $uri = [uri]$inputValue
            if ($uri.Host -ne 'embed.gog.com' -or $uri.AbsolutePath -ne '/on_login_success') {
                throw 'Expected the GOG login-success redirect URL.'
            }
            $match = [regex]::Match($uri.Query, '(?:^|[?&])code=([^&]+)')
            if (-not $match.Success) { throw 'The redirect URL has no authorization code.' }
            $inputValue = [uri]::UnescapeDataString($match.Groups[1].Value)
        }
        if (-not $inputValue) { throw 'No GOG authorization code supplied.' }
        $values.grant_type = 'authorization_code'
        $values.code = $inputValue
        $values.redirect_uri = $redirect
    } else {
        if (-not (Test-Path -LiteralPath $tokenPath)) { throw 'Run once with -GogLogin to connect GOG.' }
        $secret = Import-Clixml -LiteralPath $tokenPath
        $values.grant_type = 'refresh_token'
        $values.refresh_token = [System.Net.NetworkCredential]::new('', $secret).Password
    }
    $token = Invoke-LibraryJson ('https://auth.gog.com/token?' + (New-QueryString $values))
    if (-not $token.access_token -or -not $token.refresh_token) {
        throw 'GOG login or refresh failed. Run again with -GogLogin.'
    }
    New-Item -ItemType Directory -Path $StateDirectory -Force | Out-Null
    # Export-Clixml encrypts SecureString with Windows DPAPI for the current user.
    ConvertTo-SecureString $token.refresh_token -AsPlainText -Force | Export-Clixml -LiteralPath $tokenPath
    $token.access_token
}

function Get-GogLibrary {
    $headers = @{ Authorization = 'Bearer ' + (Get-GogAccessToken) }
    $page = 1
    do {
        $data = Invoke-LibraryJson "https://embed.gog.com/account/getFilteredProducts?mediaType=1&page=$page" $headers
        if ($null -eq $data.products -or $null -eq $data.totalPages) { throw 'Unexpected GOG library response.' }
        if ([int]$data.totalPages -gt 10000) { throw 'Unexpected GOG page count.' }
        foreach ($game in $data.products) {
            New-LibraryEntry 'GOG' ([string]$game.id) $game.title
        }
        $page++
    } while ($page -le [int]$data.totalPages)
}

function Resolve-LegendaryPath {
    $command = Get-Command $LegendaryPath -CommandType Application,ExternalScript -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $command) { throw 'Install Legendary and run legendary auth first. See README.md.' }
    $command.Source
}

function Get-EpicLibrary {
    $exe = Resolve-LegendaryPath
    # stderr goes to the console; stdout must contain only the library JSON.
    $raw = & $exe list-games --json --include-non-installable --force-refresh
    if ($LASTEXITCODE -ne 0) { throw 'Legendary failed. Try legendary auth and rerun.' }
    $text = $raw -join "`n"
    if (-not $text.TrimStart().StartsWith('[')) { throw 'Legendary did not return a JSON array.' }
    $games = ConvertFrom-Json -InputObject $text
    foreach ($game in $games) {
        New-LibraryEntry 'Epic' $game.app_name $game.app_title
    }
}

function Export-GameLibraries {
    $entries = [System.Collections.Generic.List[object]]::new()
    foreach ($store in ($Stores | Select-Object -Unique)) {
        Write-Host "Fetching $store library..."
        $games = @(switch ($store) {
            'Steam' { Get-SteamLibrary }
            'GOG' { Get-GogLibrary }
            'Epic' { Get-EpicLibrary }
        })
        foreach ($game in $games) { $entries.Add($game) }
        Write-Host ("{0}: {1} entries" -f $store, $games.Count)
    }
    # Keep ownership on each store; only deduplicate identical store/ID pairs.
    $rows = @($entries | Sort-Object Store, Id -Unique | Sort-Object Title, Store)
    $document = [ordered]@{
        ExportedAtUtc = [datetime]::UtcNow.ToString('o')
        Stores = @($Stores | Select-Object -Unique)
        Entries = $rows
    }
    # No export files are touched until every selected store succeeds.
    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    $csv = Join-Path $OutputDirectory 'game-library.csv'
    if ($rows.Count) { $rows | Export-Csv -LiteralPath $csv -Encoding utf8BOM }
    else { '"Store","Id","Title","PlaytimeMinutes"' | Set-Content -LiteralPath $csv -Encoding utf8BOM }
    $document | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'game-library.json') -Encoding utf8
    Write-Host "Exported $($rows.Count) entries to $OutputDirectory"
}

# Dot-source to load functions for offline verification without making requests.
if ($MyInvocation.InvocationName -ne '.') { Export-GameLibraries }
