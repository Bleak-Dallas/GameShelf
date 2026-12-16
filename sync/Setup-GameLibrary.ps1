#requires -Version 7.0
<#
.SYNOPSIS
Connect Steam, GOG and Epic without replacing existing library exports.
.EXAMPLE
.\Setup-GameLibrary.ps1 -Stores Steam
#>
[CmdletBinding()]
param(
    [ValidateSet('Steam', 'GOG', 'Epic')]
    [string[]]$Stores = @('Steam', 'GOG', 'Epic'),
    [string]$SteamId,
    [string]$StateDirectory,
    [string]$LegendaryPath
)

# Use the exporter's defaults and shared store functions.
. "$PSScriptRoot/Export-GameLibrary.ps1" @PSBoundParameters -GogLogin
if (-not $IsWindows) { throw 'Setup requires Windows for encrypted credential storage.' }

foreach ($store in ($Stores | Select-Object -Unique)) {
    Write-Host "Connecting $store..."
    switch ($store) {
        'Steam' {
            if (-not $SteamId) { $SteamId = (Read-Host '17-digit SteamID64').Trim() }
            if ($SteamId -notmatch '^[0-9]{17}$') { throw 'SteamID64 must contain 17 digits.' }
            if ($env:STEAM_API_KEY) {
                Write-Host 'Using the key from STEAM_API_KEY.'
                $secret = ConvertTo-SecureString $env:STEAM_API_KEY -AsPlainText -Force
            } else {
                Write-Host 'Get your personal key at https://steamcommunity.com/dev/apikey'
                $secret = Read-Host 'Steam Web API key (input hidden)' -AsSecureString
            }
            if (-not $secret.Length) { throw 'A Steam Web API key is required.' }
            $credential = [pscredential]::new($SteamId, $secret)
            # Validate access before replacing any saved key.
            Get-SteamLibrary -Credential $credential | Out-Null
            New-Item -ItemType Directory -Path $StateDirectory -Force | Out-Null
            $credential | Export-Clixml -LiteralPath (Join-Path $StateDirectory 'steam.xml')
        }
        'GOG' {
            Get-GogAccessToken | Out-Null
        }
        'Epic' {
            $exe = Resolve-LegendaryPath
            & $exe auth
            if ($LASTEXITCODE -ne 0) { throw 'Epic sign-in failed. Retry setup with -Stores Epic.' }
        }
    }
    Write-Host "$store setup complete."
}
Write-Host 'Return to GameShelf and select Sync library.'
