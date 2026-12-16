# Contributing to GameShelf

Use a Windows x64 development machine with the .NET 10 SDK and PowerShell 7. The WPF project uses Windows SQLite. Run the following commands from the repository root.

## Build and test

```powershell
dotnet restore tests/Checks.csproj --source https://api.nuget.org/v3/index.json
dotnet build tests/Checks.csproj -c Release --no-restore
dotnet run --project tests -c Release --no-build
dotnet run --project tests -c Release --no-build -- --sync
./sync/Verify-Offline.ps1
```

The first two test runs check imports, search, migrations, artwork caching and sync failures with synthetic data. The PowerShell checks simulate all three stores. No account credentials are required.

Launch the development build with `dotnet run --project app -c Release --no-build`. It uses your current Windows profile. Quit other copies first. Use a separate Windows test profile for experimental database changes.

### Optional interactive tests

- `dotnet run --project tests -c Release --no-build -- --desktop` opens temporary windows, registers Ctrl+Alt+Shift+F8 and F9, and tests the shortcut picker, tray behavior, keyboard focus and recovery.
- Pass a synthetic export path instead of `--desktop` to exercise gallery rendering. Screenshots in `.local` can contain every visible title. Never commit captures of real accounts.
- The `--live-sync` option following an export path contacts the stores and can refresh saved sign-ins. Keep this out of CI.

## Build the MSI

Run `.\packaging\Build.ps1` in a fresh PowerShell session. This restores WiX and .NET runtime packs, checks upstream dependency hashes, and writes a versioned MSI, guide and checksum under `dist`. After the first successful restore, use `-Offline` to reuse cached dependencies. Use a short checkout path for Windows Installer.

The development build does not automatically include the sync payload. For packaged account setup, test the MSI. Run `.\packaging\Verify-SyncPackage.ps1 -CheckMenu` after building the Release tests and installer. The script extracts a local administrative image, compares the payload to build inputs and exercises setup with simulated store responses. Skip `-CheckMenu` outside an interactive desktop.

Run `.\packaging\Test-Installer.ps1` only on a dedicated test profile with no registered GameShelf installation. It performs an actual per-user install, upgrade and uninstall using a lower-version package fixture.

## Submitting a change

1. Create a branch from `main`. Describe the behavior you are changing and add a test for it.
2. Run the offline checks. For UI changes, include a screenshot using fictional listings.
3. Review `git diff --cached`. Exclude exports, profile folders, credentials, private paths, personal artwork, logs and installer binaries.
4. Open a focused pull request with the steps to reproduce and the checks you ran.

For a security concern, read [SECURITY.md](SECURITY.md) before opening an issue.
