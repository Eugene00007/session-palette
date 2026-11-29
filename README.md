# Session Palette

A small Windows tray app that shows your Claude Code sessions from the Claude desktop app in one list. Press **Alt + .** (or **Alt + /**) anywhere, see which sessions are working, which ones wait for you and which ones finished, and jump into any of them with Enter.

Unofficial and not affiliated with Anthropic. It only reads the files the desktop app keeps on your disk and never changes them.

![Session Palette](docs/screenshot.png)

## What it shows

- One list sorted by the time of the last reply, newest on top.
- Subsessions and forks sit under their parent session.
- A dot on the left tells the state:
  - spinner: working right now, with the current plan step and a progress bar;
  - yellow: waiting for you (a question, an approval, an interrupted turn);
  - blue: finished and not opened yet;
  - red: the turn stopped with an error or went quiet for 10 minutes;
  - no dot: finished and already seen.
- The project of each session as a colored tag, filter chips per project.
- A details pane: model, effort, mode, git branch with ahead/behind/dirty, the plan, the last result or the open question, artifacts, parent and child sessions.
- Tray icon with the number of sessions waiting for you and a dot while something runs.

## Keys

| Key | Action |
| --- | --- |
| Alt + . or Alt + / | Open or hide the window (also left click on the tray icon) |
| Up / Down, Page Up / Page Down, Home / End | Move |
| Enter | Open the session in the Claude desktop app |
| Tab / Shift + Tab | Next / previous project |
| Ctrl + 1…5 | Filter by stage, Ctrl + 0 resets |
| Ctrl + H | Last 24 hours / 7 days |
| Ctrl + C | Copy the session link |
| Ctrl + O | Open the session folder |
| Esc | Close |

Typing filters by title, project, branch and result text.

## Requirements

- Windows 10 or 11.
- .NET Framework 4.x (ships with Windows). No other installs: the build uses the `csc.exe` that comes with it.
- The Claude desktop app with Claude Code sessions.

## Build and run

```powershell
git clone https://github.com/Eugene00007/session-palette.git
cd session-palette
.\build.ps1
.\bin\SessionPalette.exe
```

Start with Windows:

```powershell
.\install-autostart.ps1
```

To quit, right click the tray icon and choose Exit.

## How it works

- Session metadata comes from `%LOCALAPPDATA%\Claude-Data\claude_*\claude-code-sessions\**\local_*.json`. Only the needed keys are parsed, so a cold load of a few hundred sessions takes under a second.
- The stage comes from the tail of each session transcript in `%USERPROFILE%\.claude\projects`: whether the turn is still open, the last plan and the wrap-up question or recap. Transcripts are read backward from the end, at most 8 MB per file.
- The list refreshes every 1.5 s while the window is open and every 15 s in the background for the tray icon.
- Sessions open through the `claude://` link the desktop app registers.

These file formats are internal to the Claude desktop app and Claude Code and can change with any update. If the list looks wrong after an update, please open an issue.

## Command line

```text
SessionPalette.exe --render out.png [project] [--select N] [--stage needs|running|error|review|done] [--width 1000] [--window 7d] [--demo]
SessionPalette.exe --dump out.json [--window 7d]
```

`--render` draws the window to a PNG without showing it; the optional project name goes right after the file name; `--demo` uses made-up sessions (that is how the screenshot above was made). `--dump` writes the parsed sessions to JSON and prints load timings.

Hotkey events go to `%TEMP%\session-palette.log`.

## Notes

- The hotkey uses a low-level keyboard hook on physical keys, so it works on any keyboard layout. Right Alt that acts as AltGr works too.
- The app has no network access and sends nothing anywhere.

## License

MIT
