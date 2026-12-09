param([Parameter(Mandatory=$true)][string]$Installer, [string]$WorkingRoot = ([IO.Path]::GetTempPath()))
$ErrorActionPreference = 'Stop'
$src = Join-Path (Split-Path $PSScriptRoot) 'source'
$area = Join-Path (Resolve-Path -LiteralPath $WorkingRoot).Path ('ModeSwitch-tests-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $area | Out-Null
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$future = Join-Path $area 'ModeSwitch-Setup-99.0.0-x64.exe'
$runner = Join-Path $area 'Regression.exe'
$stub = Join-Path $area 'Fixture.cs'
@'
using System.Reflection;
[assembly: AssemblyProduct("ModeSwitch")]
[assembly: AssemblyTitle("ModeSwitch 安装程序")]
[assembly: AssemblyVersion("99.0.0.0")]
[assembly: AssemblyFileVersion("99.0.0.0")]
internal static class Fixture { static void Main() {} }
'@ | Set-Content -LiteralPath $stub -Encoding UTF8
& $csc /nologo /codepage:65001 /platform:x64 /target:winexe "/out:$future" $stub
if ($LASTEXITCODE) {throw 'Fixture build failed.'}
$sourceFiles = @(Get-ChildItem -LiteralPath $src -Filter '*.cs' | Select-Object -ExpandProperty FullName)
& $csc /nologo /codepage:65001 /platform:x64 /warnaserror+ /r:System.Net.Http.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /main:Regression "/out:$runner" @sourceFiles (Join-Path $PSScriptRoot 'Regression.cs')
if ($LASTEXITCODE) {throw 'Test build failed.'}
& $runner $area $future (Resolve-Path -LiteralPath $Installer).Path
if ($LASTEXITCODE) {throw 'Regression checks failed.'}

