param([switch]$SkipWorker, [switch]$SkipRemover, [string]$PythonPath='python')
$ErrorActionPreference = 'Stop'
$taskRoot = $PSScriptRoot
$taskVersion = (Get-Content -Raw -LiteralPath "$taskRoot\VERSION").Trim()
if ($taskVersion -notmatch '^\d+\.\d+(\.\d+)?$') { throw 'VERSION must be major.minor or major.minor.patch.' }
$taskFileVersion = if ($taskVersion.Split('.').Count -eq 2) { "$taskVersion.0.0" } else { "$taskVersion.0" }
New-Item -ItemType Directory -Force -Path "$taskRoot\build" | Out-Null
$taskVersionSource = Join-Path $taskRoot 'build\ReleaseVersion.cs'
[IO.File]::WriteAllLines($taskVersionSource, @(
    ('[assembly: System.Reflection.AssemblyVersion("{0}")]' -f $taskFileVersion)
    ('[assembly: System.Reflection.AssemblyFileVersion("{0}")]' -f $taskFileVersion)
))
$release = Join-Path $taskRoot 'release\YOUKAI'
$taskOfflineRequired = @('runtime\YOUKAI.Worker.exe','runtime\remover\YOUKAI.Remover.exe','modules\autoalign\YOUKAI.exe')
$taskMissingOffline = @($taskOfflineRequired | Where-Object { !(Test-Path -LiteralPath (Join-Path $release $_)) })
if ($taskMissingOffline.Count -gt 0) {
    & (Get-Process -Id $PID).Path -NoProfile -ExecutionPolicy Bypass -File "$taskRoot\tools\restore_runtime.ps1"
    if ($LASTEXITCODE -ne 0) {throw 'Offline runtime restoration failed'}
}
New-Item -ItemType Directory -Force -Path $release | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$compilerArgs = @('/nologo','/target:winexe','/platform:x64','/optimize+','/codepage:65001','/main:Youkai.Program',"/out:$release\YOUKAI.exe", "/win32icon:$taskRoot\assets\youkai.ico", "/win32manifest:$taskRoot\assets\app.manifest", "/resource:$taskRoot\assets\youkai.ico,CardAssets.youkai.ico")
foreach ($ref in @('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Xml.dll','System.Xml.Linq.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll','System.Web.Extensions.dll','Microsoft.CSharp.dll')) {$compilerArgs += "/reference:$ref"}
foreach ($src in Get-ChildItem -LiteralPath "$taskRoot\src" -Filter '*.cs') {$compilerArgs += $src.FullName}
foreach ($src in Get-ChildItem -LiteralPath "$taskRoot\src\modules\assets" -Filter '*.cs') {$compilerArgs += $src.FullName}
foreach ($src in Get-ChildItem -LiteralPath "$taskRoot\src\modules\pdfppt" -Filter '*.cs') {$compilerArgs += $src.FullName}
foreach ($src in Get-ChildItem -LiteralPath "$taskRoot\src\modules\aipdf" -Filter '*.cs') {$compilerArgs += $src.FullName}
foreach ($src in Get-ChildItem -LiteralPath "$taskRoot\src\modules\cardguide" -Filter '*.cs') {$compilerArgs += $src.FullName}
$compilerArgs += $taskVersionSource
& $compiler @compilerArgs
if ($LASTEXITCODE -ne 0) {throw 'YOUKAI shell compilation failed'}
if (!$SkipWorker) {
    & $PythonPath -m PyInstaller --noconfirm --clean --onedir --windowed --name YOUKAI.Worker --distpath "$taskRoot\build\worker" --workpath "$taskRoot\build\freeze" --specpath "$taskRoot\build" --paths "$taskRoot\src\modules" --paths "$taskRoot\dev_dependencies\pdfium-python" --icon "$taskRoot\assets\youkai.ico" --hidden-import pdfcheck.gui --hidden-import autoalign.launcher_ui --collect-all pypdfium2 --collect-all pypdfium2_raw --copy-metadata pypdf --exclude-module matplotlib --exclude-module scipy --exclude-module pandas --exclude-module reportlab --exclude-module IPython --exclude-module pytest --exclude-module notebook --hidden-import cv2 --exclude-module PyQt6 --exclude-module PySide6 "$taskRoot\src\worker.py"
    if ($LASTEXITCODE -ne 0) {throw 'Worker packaging failed'}
}
if (!$SkipWorker -and !$SkipRemover) {
    & $PythonPath -m PyInstaller --noconfirm --clean --onedir --windowed --name YOUKAI.Remover --distpath "$taskRoot\build\remover" --workpath "$taskRoot\build\freeze" --specpath "$taskRoot\build" --paths "$taskRoot\src\modules" --icon "$taskRoot\assets\youkai.ico" --exclude-module tkinter --exclude-module matplotlib --exclude-module scipy --exclude-module pandas --exclude-module reportlab --exclude-module IPython --exclude-module pytest --exclude-module notebook --exclude-module cv2 --exclude-module PyQt6 "$taskRoot\src\remover_worker.py"
    if ($LASTEXITCODE -ne 0) {throw 'PDF remover packaging failed'}
}
if (!$SkipWorker) {
    $runtimeTarget = Join-Path $release 'runtime'
    New-Item -ItemType Directory -Force -Path $runtimeTarget | Out-Null
    Copy-Item -Path "$taskRoot\build\worker\YOUKAI.Worker\*" -Destination $runtimeTarget -Recurse -Force
}
if (!$SkipWorker -and !$SkipRemover) {
    New-Item -ItemType Directory -Force -Path "$runtimeTarget\remover" | Out-Null
    Copy-Item -Path "$taskRoot\build\remover\YOUKAI.Remover\*" -Destination "$runtimeTarget\remover" -Recurse -Force
}
Copy-Item -LiteralPath "$taskRoot\src\modules\pdfppt\native\pdfium.dll" -Destination "$release\pdfium.dll" -Force
New-Item -ItemType Directory -Force -Path "$release\第三方许可\PDF转PPT" | Out-Null
Copy-Item -Path "$taskRoot\src\modules\pdfppt\licenses\*" -Destination "$release\第三方许可\PDF转PPT" -Force
New-Item -ItemType Directory -Force -Path "$release\使用说明" | Out-Null
Copy-Item -Path "$taskRoot\开发文档\模块使用说明\*" -Destination "$release\使用说明" -Force
$taskEngine = Join-Path $taskRoot 'src\modules\autoalign\engine'
Copy-Item -LiteralPath "$taskEngine\src\vision\review_template.html" -Destination "$release\modules\autoalign\_internal\src\vision\review_template.html" -Force
Copy-Item -LiteralPath "$taskEngine\packaging\使用说明.html" -Destination "$release\modules\autoalign\使用说明.html" -Force
Write-Output "Built $release\YOUKAI.exe"
