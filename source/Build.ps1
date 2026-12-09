param([string]$OutputPath = (Join-Path $PSScriptRoot 'ModeSwitch.exe'))

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework C# compiler is unavailable.' }

$sources = Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Select-Object -ExpandProperty FullName
$arguments = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/warnaserror+', '/codepage:65001',
    '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:System.Net.Http.dll',
    '/reference:System.Web.Extensions.dll', '/reference:System.IO.Compression.dll', "/win32manifest:$PSScriptRoot\ModeSwitch.manifest", "/out:$OutputPath"
)
$icon = Join-Path $PSScriptRoot 'ModeSwitch.ico'
if (Test-Path -LiteralPath $icon) { $arguments += "/win32icon:$icon" }
& $compiler @arguments @sources
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
