# Security policy

## Reporting a vulnerability

Please report security problems privately through GitHub: **Security → Report a vulnerability** on this repository. Do not open a public issue for them.

You can expect a first answer within 7 days. Confirmed problems get fixed in a new release, and the fix is credited in the changelog unless you ask otherwise.

## Supported versions

Only the latest release gets fixes.

## Scope

Session Palette is a local, read-only, offline tool. The README section "Security and privacy" lists everything it reads, writes and starts. Anything that goes beyond that list counts as a security bug. This includes:

- network access of any kind;
- writing outside `%TEMP%\session-palette.log` or a file passed on the command line;
- logging or keeping typed keys other than the hotkey;
- starting a program or link from session data that is not a `claude://` or `https://` link.

## Release integrity

Release binaries are built by GitHub Actions from the tagged commit. Each release comes with `SHA256SUMS.txt` and a build provenance attestation:

```powershell
gh attestation verify .\SessionPalette.exe --repo Eugene00007/session-palette
```
