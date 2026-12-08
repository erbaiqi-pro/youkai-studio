$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskCompiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $taskCompiler /nologo /target:exe /platform:x64 /codepage:65001 "/out:$PSScriptRoot\CacheCleanerTests.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Web.Extensions.dll "$taskRoot\launcher\CacheCleaner.cs" "$PSScriptRoot\CacheCleanerTests.cs"
if ($LASTEXITCODE -ne 0) { throw 'Cleanup test compilation failed' }
& "$PSScriptRoot\CacheCleanerTests.exe" "$taskRoot\release\YOUKAI\YOUKAI.exe" "$taskRoot\artifacts"
if ($LASTEXITCODE -ne 0) { throw 'Cleanup tests failed' }
