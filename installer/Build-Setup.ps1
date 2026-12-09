param([string]$OutputPath = (Join-Path $PSScriptRoot 'ModeSwitch-Setup-1.4.0-x64.exe'))

$ErrorActionPreference = 'Stop'
$buildDirectory = Join-Path ([IO.Path]::GetTempPath()) ('ModeSwitch-build-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $buildDirectory | Out-Null
$source = Join-Path (Split-Path $PSScriptRoot) 'source'
$app = Join-Path $buildDirectory 'ModeSwitch.exe'
try {
    & (Join-Path $source 'Build.ps1') -OutputPath $app
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
    $arguments = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/warnaserror+', '/codepage:65001',
        '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', "/resource:$app,ModeSwitch.exe", "/win32manifest:$PSScriptRoot\Setup.manifest",
        "/win32icon:$source\ModeSwitch.ico", "/out:$destination")
    & $compiler @arguments (Join-Path $PSScriptRoot 'Setup.cs') (Join-Path $PSScriptRoot 'LocationDialog.cs') (Join-Path $source 'Language.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Could not build the installer.' }
    Write-Output $destination
} finally {
    if (Test-Path -LiteralPath $app) { Remove-Item -LiteralPath $app }
    if ((Get-ChildItem -LiteralPath $buildDirectory -Force | Measure-Object).Count -eq 0) {
        Remove-Item -LiteralPath $buildDirectory
    }
}
