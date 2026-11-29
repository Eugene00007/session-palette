$exe = Join-Path $PSScriptRoot 'bin\SessionPalette.exe'
if (-not (Test-Path $exe)) { throw 'Run build.ps1 first.' }
$startup = [Environment]::GetFolderPath('Startup')
$link = (New-Object -ComObject WScript.Shell).CreateShortcut("$startup\Session Palette.lnk")
$link.TargetPath = $exe
$link.WorkingDirectory = Split-Path $exe
$link.Save()
"Added: $startup\Session Palette.lnk"
