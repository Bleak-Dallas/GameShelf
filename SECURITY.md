# Security and privacy

Please do not post API keys, browser redirect URLs, Steam IDs, refresh tokens, account XML files, local database files, or unredacted installation logs in GitHub issues.

If **Security → Report a vulnerability** is available, use it to send a private report. Otherwise, open a public issue asking for a private contact channel without disclosing the vulnerability. Include the affected version and send reproduction steps privately using synthetic account data.

If a credential was exposed, revoke or replace it through the relevant store. Removing a screenshot or deleting a commit may leave other copies accessible.

## Running GameShelf

- Download the MSI from this repository’s Releases page. The build is unsigned. Check its SHA-256 digest against the published checksum before installing.
- Only select an external exporter folder you trust. Selecting it authorizes GameShelf to execute the script and Legendary client in that folder.
- The bundled scripts store the Steam key and GOG refresh token using Windows DPAPI. Other programs running as the same Windows user can potentially read those secrets. The Steam ID, local database, settings and artwork are not encrypted by GameShelf.
- The GOG integration uses a shared Galaxy application identifier and client credential. They identify the client software. Personal sign-in codes and refresh tokens are obtained at runtime.
- Uninstalling preserves local data. See the [recovery guide](packaging/GameShelf%20Guide.txt) for removing saved state.
