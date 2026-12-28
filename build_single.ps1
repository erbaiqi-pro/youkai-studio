param([string]$PythonPath='python', [switch]$ProofPreview)
$ErrorActionPreference='Stop'
$taskRoot=$PSScriptRoot
$taskOutputName=if ($ProofPreview) {'YOUKAI_效果图核对版.exe'} else {'YOUKAI_完整版.exe'}
& "$taskRoot\build.ps1" -SkipWorker -PythonPath $PythonPath
if ($LASTEXITCODE -ne 0) {throw 'Shell build failed'}
& $PythonPath "$taskRoot\tools\package_release.py" --folder-only
if ($LASTEXITCODE -ne 0) {throw 'Portable preparation failed'}
& $PythonPath "$taskRoot\tools\create_payload.py"
if ($LASTEXITCODE -ne 0) {throw 'Payload build failed'}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$options=@('/nologo','/target:winexe','/platform:x64','/optimize+','/codepage:65001','/main:Youkai.Standalone.Program',"/out:$taskRoot\发布\$taskOutputName", "/win32icon:$taskRoot\assets\youkai.ico", "/win32manifest:$taskRoot\assets\app.manifest", "/resource:$taskRoot\assets\youkai.ico,CardAssets.youkai.ico", "/resource:$taskRoot\build\standalone\Payload.zip,YOUKAI.Payload", "/resource:$taskRoot\build\standalone\Manifest.json,YOUKAI.Manifest")
foreach($reference in @('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll','System.Web.Extensions.dll')) {$options += "/reference:$reference"}
$options += "$taskRoot\launcher\Bootstrap.cs"
$options += "$taskRoot\launcher\CacheCleaner.cs"
$options += "$taskRoot\launcher\AssemblyInfo.cs"
$options += "$taskRoot\build\ReleaseVersion.cs"
& $compiler @options
if ($LASTEXITCODE -ne 0) {throw 'Standalone build failed'}
$hashStream=[IO.File]::OpenRead("$taskRoot\发布\$taskOutputName")
try {$hash=[BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($hashStream)).Replace('-','').ToLowerInvariant()} finally {$hashStream.Dispose()}
[IO.File]::WriteAllText("$taskRoot\发布\$taskOutputName.sha256",$hash+'  '+$taskOutputName+[Environment]::NewLine,[Text.UTF8Encoding]::new($false))
Write-Output 'YOUKAI standalone executable built.'
