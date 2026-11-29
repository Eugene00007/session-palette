# Contributing

Thanks for helping.

- **Bugs:** open an issue with the Windows version, the Claude desktop app version, and what you expected to see. If stages look wrong, the output of `SessionPalette.exe --dump out.json` helps a lot. Remove session titles you don't want to share first.
- **Changes:** keep them small and focused. The project is one file on purpose: C# 5, WinForms, no NuGet packages. Run `.\build.ps1` before you open a pull request. For UI changes, attach a `--render --demo` screenshot.
- **Rules that don't change:** no network access, no writes to Claude's files, no logging of typed keys.
