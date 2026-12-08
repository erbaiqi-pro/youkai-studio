param([string]$Label='after')
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskCompiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $taskCompiler /nologo /target:exe /platform:x64 /codepage:65001 "/out:$taskRoot\release\YOUKAI\ShellResizeTests.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll "/reference:$taskRoot\release\YOUKAI\YOUKAI.exe" "$PSScriptRoot\ShellResizeTests.cs"
if ($LASTEXITCODE -ne 0) { throw 'Resize test compilation failed' }
& "$taskRoot\release\YOUKAI\ShellResizeTests.exe" "$taskRoot\artifacts" $Label
if ($LASTEXITCODE -ne 0) { throw 'Resize tests failed' }
