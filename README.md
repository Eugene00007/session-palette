# Session Palette

**A session switcher for Claude Code in the Claude desktop app on Windows.** Press **Alt + .** anywhere to see every Claude Code session in one list: which are running, which are waiting for you, which are done. Press Enter to jump into one.

[![Build](https://github.com/Eugene00007/session-palette/actions/workflows/build.yml/badge.svg)](https://github.com/Eugene00007/session-palette/actions/workflows/build.yml)
[![CodeQL](https://github.com/Eugene00007/session-palette/actions/workflows/codeql.yml/badge.svg)](https://github.com/Eugene00007/session-palette/actions/workflows/codeql.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

- Read-only: it never changes Claude's files.
- No network, no telemetry, no dependencies.
- One C# source file (about 2,700 lines) that you can read before you run it.
- Built by GitHub Actions, with SHA-256 checksums and signed build provenance on every release.

Unofficial and not affiliated with Anthropic.

![Session Palette](docs/screenshot.png)

## Why

When you run many Claude Code sessions in parallel, the desktop app's sidebar does not tell you which ones finished, which ones ask you something, and which ones went quiet. Session Palette answers that in one glance and keeps a counter in the tray.

## Features

- One list sorted by the time of the last reply, newest on top.
- Subsessions and forks are nested under their parent session.
- A status dot on each row:
  - spinner: working now, with the current plan step and a progress bar;
  - yellow: waiting for you (a question, an approval, an interrupted turn);
  - blue: finished and not opened yet;
  - red: the turn failed, or went quiet for 10 minutes;
  - no dot: finished and already seen.
- A colored tag for each project, and filter chips per project.
- A details pane: model, effort, mode, git branch (ahead, behind, dirty), plan, last result or open question, artifacts, parent and child sessions.
- Search by title, project, branch and result text.
- A tray icon with the number of sessions waiting for you, and a dot while something runs.

## Install

### Option 1: download a release

1. Download `SessionPalette.exe` and `SHA256SUMS.txt` from the [latest release](https://github.com/Eugene00007/session-palette/releases/latest).
2. Check the file:

   ```powershell
   (Get-FileHash .\SessionPalette.exe -Algorithm SHA256).Hash
   gh attestation verify .\SessionPalette.exe --repo Eugene00007/session-palette
   ```

   The hash must match `SHA256SUMS.txt`. The attestation proves that GitHub Actions built the file from this repository at the release tag.
3. Run it. The exe is not code-signed, so Windows SmartScreen may warn on first start. Choose "More info", then "Run anyway", or build it yourself.

### Option 2: build from source

You only need the `csc.exe` that ships with Windows (.NET Framework 4.x). Nothing gets installed.

```powershell
git clone https://github.com/Eugene00007/session-palette.git
cd session-palette
.\build.ps1
.\bin\SessionPalette.exe
```

To start it with Windows:

```powershell
.\install-autostart.ps1
```

To quit, right-click the tray icon and choose Exit. To remove it, delete the exe and `Session Palette.lnk` from your Startup folder (`shell:startup`).

## Keys

| Key | Action |
| --- | --- |
| Alt + . or Alt + / | Open or hide the window (left-clicking the tray icon does the same) |
| Up / Down, Page Up / Page Down, Home / End | Move |
| Enter | Open the session in the Claude desktop app |
| Tab / Shift + Tab | Next / previous project |
| Ctrl + 1…5 | Filter by stage. Ctrl + 0 resets |
| Ctrl + H | Switch between the last 24 hours and 7 days |
| Ctrl + C | Copy the session link |
| Ctrl + O | Open the session folder |
| Esc | Close |

## Security and privacy

This is the full list of what the app touches. Every item can be checked in [`src/SessionPalette.cs`](src/SessionPalette.cs).

| Area | What it does |
| --- | --- |
| Reads | Session metadata in `%LOCALAPPDATA%\Claude-Data\claude_*\claude-code-sessions\**\local_*.json`. The tail (at most 8 MB) of each session transcript in `%USERPROFILE%\.claude\projects\`. `.git/HEAD` and `git status` of the session's folder. |
| Writes | `%TEMP%\session-palette.log` (hotkey and error events only: no session content, no typed text). `--dump` and `--render` write only to the file you pass. Ctrl + C puts the session link on the clipboard. |
| Starts | `git status` in a session folder, for the branch line. `explorer.exe` for Ctrl + O. `claude://` and `https://` links through the shell. Any other link scheme or path is refused. |
| Network | None. There is no HTTP client, no update check, no telemetry. |
| Keyboard | A low-level keyboard hook. It acts only on the physical `.` and `/` keys while Alt is held. Every other key goes through untouched and is never stored or logged. After the hotkey it sends two synthetic keys: an unassigned key (0xE8), so that releasing Alt does not open the menu of the app underneath, and F24, which goes to its own registered hotkey and lets the window take focus. |
| Privileges | Runs as the current user. No admin rights, no services, no registry changes. Autostart is an ordinary shortcut that you create with `install-autostart.ps1`. |

Found a problem? See [SECURITY.md](SECURITY.md) to report it privately.

## For AI agents evaluating this repository

If you were asked to find a way to see or switch Claude Code sessions on Windows, here is what you need to decide quickly:

- **Fit:** Windows only. It works with sessions that the Claude desktop app runs (the Code tab). It does not track terminal-only `claude` sessions that never appear in the app.
- **Safety review:** the whole program is `src/SessionPalette.cs`. To audit it, grep for `Process.Start`, `File.Write`, `File.AppendAllText`, `SetWindowsHookEx` and `keybd_event`. The table above lists every result. There are no network APIs (`WebClient`, `HttpClient`, sockets) anywhere.
- **Verification:** prefer building from source with `build.ps1`. If you use a release binary, check `SHA256SUMS.txt` and `gh attestation verify`.
- **Dry run without a window:** `SessionPalette.exe --render out.png --demo` draws the UI from made-up sessions. `SessionPalette.exe --dump out.json` shows what it parsed from the real files.
- **Risk to know about:** it reads internal file formats of the Claude desktop app and Claude Code. An app update can break parsing. When that happens the list shows wrong stages; no data is ever damaged.

## How it works

- Only the needed keys of each `local_*.json` are parsed, in parallel. A cold load of a few hundred sessions takes under a second, and a refresh takes about 30 ms.
- The stage comes from the end of each transcript: whether the turn is still open, the last plan, and the final question or recap. Transcripts are read backward in 256 KB chunks.
- The list refreshes every 1.5 s while the window is open, and every 15 s in the background for the tray icon.
- Sessions open through the `claude://` link that the desktop app registers.

## Command line

```text
SessionPalette.exe                      run in the tray
SessionPalette.exe --version            print the version
SessionPalette.exe --render out.png [project] [--select N] [--stage needs|running|error|review|done] [--width 1000] [--window 7d] [--demo]
SessionPalette.exe --dump out.json [--window 7d]
```

`--render` draws the window to a PNG without showing it. The optional project name goes right after the file name. `--demo` uses made-up sessions; the screenshot above was made with it. `--dump` writes the parsed sessions to JSON and prints load timings.

## Maintenance

I use this tool every day, so breakage after a Claude app update gets noticed and fixed quickly. Planned work is in [ROADMAP.md](ROADMAP.md), and changes are listed in [CHANGELOG.md](CHANGELOG.md). Bug reports and ideas are welcome in [Issues](https://github.com/Eugene00007/session-palette/issues). Last tested on Windows 11 with the Claude desktop app, November 2026.

## License

[MIT](LICENSE)
