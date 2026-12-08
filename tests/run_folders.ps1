$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskCompiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $taskCompiler /nologo /target:exe /platform:x64 /codepage:65001 "/out:$taskRoot\release\YOUKAI\FolderNamingTests.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll "/reference:$taskRoot\release\YOUKAI\YOUKAI.exe" "$PSScriptRoot\FolderNamingTests.cs"
if ($LASTEXITCODE -ne 0) { throw 'Folder test compilation failed' }
& "$taskRoot\release\YOUKAI\FolderNamingTests.exe" $taskRoot
if ($LASTEXITCODE -ne 0) { throw 'Folder tests failed' }
& $taskCompiler /nologo /target:exe /platform:x64 /codepage:65001 "/out:$taskRoot\release\YOUKAI\FolderFuzzyTests.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll "/reference:$taskRoot\release\YOUKAI\YOUKAI.exe" "$PSScriptRoot\FolderFuzzyTests.cs"
if ($LASTEXITCODE -ne 0) { throw 'Folder fuzzy test compilation failed' }
& "$taskRoot\release\YOUKAI\FolderFuzzyTests.exe" $taskRoot
if ($LASTEXITCODE -ne 0) { throw 'Folder fuzzy tests failed' }
