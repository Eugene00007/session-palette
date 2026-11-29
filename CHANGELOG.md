# Changelog

All notable changes are listed here. Versions follow [Semantic Versioning](https://semver.org/).

## [0.1.0] - 2026-11-29

First public release.

- Alt + . (or Alt + /) opens a list of Claude Code sessions from the Claude desktop app.
- Sorted by the time of the last reply. Subsessions and forks are nested under their parent.
- Status dots: working, waiting for you, finished and unread, error, idle.
- Project tags and chips, search, filters by stage, and a 24 h / 7 day window.
- Details pane: model, effort, mode, git branch, plan, result or question, artifacts, linked sessions.
- Tray icon with a counter of sessions waiting for you.
- `--render` (with `--demo`), `--dump` and `--version` command line modes.
- Only `claude://` and `https://` links are opened. Session ids are checked before they go into a link.

[0.1.0]: https://github.com/Eugene00007/session-palette/releases/tag/v0.1.0
