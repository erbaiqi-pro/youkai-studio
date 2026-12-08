$ErrorActionPreference = 'Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:exe /codepage:65001 "/out:$PSScriptRoot\NamingTests.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Xml.dll /reference:System.Xml.Linq.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:Microsoft.CSharp.dll "$taskRoot\src\modules\assets\Core.cs" "$taskRoot\src\modules\assets\FolderRenamer.cs" "$taskRoot\src\modules\assets\FuzzyMatcher.cs" "$taskRoot\src\modules\assets\Processing.cs" "$PSScriptRoot\NamingTests.cs"
if ($LASTEXITCODE -ne 0) {throw 'Test compilation failed'}
& "$PSScriptRoot\NamingTests.exe"
if ($LASTEXITCODE -ne 0) {throw 'Naming tests failed'}
& $compiler /nologo /target:exe /codepage:65001 "/out:$taskRoot\release\YOUKAI\MatchingUiTests.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll "/reference:$taskRoot\release\YOUKAI\YOUKAI.exe" "$PSScriptRoot\MatchingUiTests.cs"
if ($LASTEXITCODE -ne 0) {throw 'Matching UI test compilation failed'}
& "$taskRoot\release\YOUKAI\MatchingUiTests.exe" "$taskRoot\artifacts"
if ($LASTEXITCODE -ne 0) {throw 'Matching UI tests failed'}
& "$PSScriptRoot\run_folders.ps1"
if ($LASTEXITCODE -ne 0) {throw 'Folder naming tests failed'}
& "$PSScriptRoot\run_cleanup.ps1"
if ($LASTEXITCODE -ne 0) {throw 'Cleanup tests failed'}
& "$PSScriptRoot\run_resize.ps1"
if ($LASTEXITCODE -ne 0) {throw 'Resize tests failed'}
python -m unittest discover -s "$PSScriptRoot" -p 'test_*.py' -v
if ($LASTEXITCODE -ne 0) {throw 'Python regression tests failed'}
& $compiler /nologo /target:winexe /codepage:65001 "/out:$taskRoot\release\YOUKAI\Render.exe" /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll "/reference:$taskRoot\release\YOUKAI\YOUKAI.exe" "$PSScriptRoot\Render.cs"
if ($LASTEXITCODE -ne 0) {throw 'Render compilation failed'}
New-Item -ItemType Directory -Force -Path "$taskRoot\artifacts" | Out-Null
$renderJob = Start-Process -FilePath "$taskRoot\release\YOUKAI\Render.exe" -ArgumentList "`"$taskRoot\artifacts`"" -WindowStyle Hidden -PassThru
$renderJob.WaitForExit()
if ($renderJob.ExitCode -ne 0) {throw 'Rendering failed'}
