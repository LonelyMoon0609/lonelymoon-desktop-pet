$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
$root = Split-Path -Parent $PSScriptRoot
$appName = -join @(0x5B64, 0x6708, 0x684C, 0x5BA0 | ForEach-Object { [char]$_ })
$output = Join-Path $root ($appName + '.exe')
$frames = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'frames') -Filter '*.png' -File
if ($frames.Count -ne 27) { throw 'Expected 27 extracted frames.' }
$embedded = @($frames | ForEach-Object { '/resource:' + $_.FullName + ',' + $_.Name })
& $compiler /nologo /warn:4 /optimize+ /target:winexe /codepage:65001 /reference:System.Drawing.dll /reference:System.Windows.Forms.dll "/out:$output" "/win32icon:$PSScriptRoot\moon.ico" "/win32manifest:$PSScriptRoot\app.manifest" @embedded "$PSScriptRoot\LonelyMoon.cs"
if ($LASTEXITCODE -ne 0) { throw "Build failed (exit code $LASTEXITCODE)." }
Get-Item -LiteralPath $output
