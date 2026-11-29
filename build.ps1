$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'csc.exe from .NET Framework 4.x was not found.' }

$out = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force $out | Out-Null
& $csc -nologo -target:winexe -optimize `
    "-out:$(Join-Path $out 'SessionPalette.exe')" `
    -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Web.Extensions.dll `
    (Join-Path $PSScriptRoot 'src\SessionPalette.cs')
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
"Built: $(Join-Path $out 'SessionPalette.exe')"
