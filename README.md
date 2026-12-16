<div align="center">

<img src="app/Assets/gameshelf-96.png" width="80" alt="GameShelf icon">

# GameShelf

**Check whether you already own a game before you buy it again.**

Search Steam, GOG, and Epic Games together from any Windows app.

[**Download GameShelf 1.1.1 for Windows x64**](https://github.com/Bleak-Dallas/GameShelf/releases/download/v1.1.1/GameShelf-1.1.1-win-x64.msi) · [Release notes and checksum](https://github.com/Bleak-Dallas/GameShelf/releases/tag/v1.1.1) · [Setup](#get-started) · [Build from source](CONTRIBUTING.md)

</div>

![GameShelf gallery showing illustrated covers and the stores that list each game](docs/images/library.png)

*Screenshots use a fictional library with original sample covers, titles, IDs, and playtime.*

## Check a game while shopping

Leave GameShelf running and choose **Hide to tray**. When you see a game on sale, press <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>G</kbd> and type part of its name. Use the arrow keys to inspect each match. Press <kbd>Esc</kbd> to return to the store.

In the example below, searching for `signal` finds four games. The selected game, *Signal North*, appears in both the Epic and GOG libraries. The two listings at the bottom show exactly what each store reported.

<p align="center"><img src="docs/images/quick-search.png" width="645" alt="Quick search for signal with separate Epic and GOG listings for Signal North"></p>

Quick search always checks **all stores**, even when the main window is filtered. Change the shortcut in **Quick search hotkey**. If another application has claimed your new combination, the previous shortcut stays active.

## Get started

1. **Install.** Download the [Windows x64 MSI](https://github.com/Bleak-Dallas/GameShelf/releases/download/v1.1.1/GameShelf-1.1.1-win-x64.msi). Quit any running copy from the tray, run the installer, then open GameShelf from Start. The per-user installer is unsigned. It includes .NET, a private PowerShell runtime, the account scripts, and Legendary.
2. **Connect.** Choose **Accounts → Connect all three stores**. A terminal opens for setup. Follow the instructions below.
3. **Refresh.** Select **Sync library**. Keep browsing while it runs. The footer shows the last successful export date for each store.

<img align="right" src="docs/images/accounts.png" width="230" alt="Accounts menu with all-store setup and individual sign-in options">

**Steam** — Enter your 17-digit SteamID64 and [personal Web API key](https://steamcommunity.com/dev/apikey) in the terminal. The key prompt hides your input. Steam must allow the API to see your game details.

**GOG** — Sign in on GOG’s website. Copy the final redirect address containing `code=` and paste it into the hidden terminal prompt. Treat that address like a password.

**Epic Games** — Follow the prompts from [Legendary](https://github.com/legendary-gl/legendary). It manages its own Epic session.

<br clear="right">

**Already have a GameShelf export?** Choose **Import JSON** to browse it without connecting any accounts. Manual imports can cover a single store. The built-in **Sync library** action requires all three stores. **Reload** reads your last imported file again.

## Explore the library

![List view showing four matching games, ownership across stores, and available Steam playtime](docs/images/list.png)

| To do this | Use |
| --- | --- |
| Find a title in the current view | <kbd>Ctrl</kbd> + <kbd>K</kbd>, then a partial name, alias, or approximate spelling |
| See titles listed by several stores | **Multi-store** in the sidebar |
| Check editions and store IDs | Select a cover or double-click a list row |
| Separate two different games with the same name | **Show this listing separately** in the details window |
| Replace missing or incorrect artwork | **Choose local cover** in game details, then pick a JPEG or PNG |
| Browse without artwork requests | Disable downloads in **Cover settings**. Cached and custom covers remain available |
| Keep the shortcut active | **Hide to tray**. Closing the main window or choosing **Quit** exits GameShelf |

Store counts measure listings. A title owned twice can appear on one card with both store labels. Steam playtime appears when available. A dash means the store supplied no playtime.

> **Check the exact edition before buying.** Matching titles may represent different products. A base game does not confirm a deluxe upgrade or DLC. Shared licenses, bundles, add-ons, and some free games may be missing from store responses. A search miss is inconclusive.

## Troubleshooting

<details>
<summary>Sync failed or a store needs a new login</summary>

Reconnect just that store from **Accounts**, then select **Sync library** again. A failed, incomplete, or cancelled refresh leaves the previous library available. If a refresh would remove games, check the signed-in accounts before accepting the changes.

For an existing standalone setup, choose **Accounts → Use external exporter** and select a folder you trust. This option runs scripts and an executable from the selected folder.
</details>

<details>
<summary>The shortcut does nothing</summary>

Open GameShelf from Start. Check **Quick search hotkey**, choose an available combination, and save. Use **Hide to tray** when you want the shortcut to keep working in the background.
</details>

<details>
<summary>How do I verify the installer?</summary>

Download the MSI and [SHA256SUMS.txt](https://github.com/Bleak-Dallas/GameShelf/releases/download/v1.1.1/SHA256SUMS.txt) from the same release. Run this in PowerShell from the download folder and compare the result with the checksum file.

```powershell
(Get-FileHash .\GameShelf-1.1.1-win-x64.msi -Algorithm SHA256).Hash
```

</details>

## Privacy and storage

GameShelf keeps its SQLite library, preferences, and artwork in `%LOCALAPPDATA%\GameShelf`. Search works offline. Sync contacts the stores, and the gallery requests artwork for visible games from store services. Epic artwork uses URLs from Legendary’s local metadata.

Windows DPAPI protects the saved Steam key and GOG refresh token for the current Windows user. The Steam ID is readable in the account file. Legendary keeps its own profile. Keep account files, exports, databases, and sign-in URLs private.

Uninstalling leaves your library and account state in place. See the [backup and recovery guide](packaging/GameShelf%20Guide.txt) for details.

## Project

[Build and test](CONTRIBUTING.md) · [Changes](CHANGELOG.md) · [Report a security concern](SECURITY.md) · [License](LICENSE)

GameShelf is an independent Windows desktop project licensed under GPL-3.0. It uses [PowerShell](https://github.com/PowerShell/PowerShell/releases/tag/v7.7.1) and [Legendary](https://github.com/legendary-gl/legendary/releases/tag/0.21.1) as separate tools. Their licenses, notices, and the matching Legendary source archive are included with the installer. GameShelf is unaffiliated with Valve, GOG, and Epic Games.
