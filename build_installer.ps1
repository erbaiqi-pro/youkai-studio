param([switch]$SkipStandalone, [string]$PythonPath='python')
$ErrorActionPreference = 'Stop'
$taskRoot = $PSScriptRoot
$taskVersion = (Get-Content -Raw -LiteralPath "$taskRoot\VERSION").Trim()
if ($taskVersion -notmatch '^\d+\.\d+(\.\d+)?$') { throw 'VERSION must be major.minor or major.minor.patch.' }
$taskFileVersion = if ($taskVersion.Split('.').Count -eq 2) { "$taskVersion.0.0" } else { "$taskVersion.0" }
if (!$SkipStandalone) {
    & "$taskRoot\build_single.ps1" -PythonPath $PythonPath
    if ($LASTEXITCODE -ne 0) { throw 'Standalone build failed' }
}
$taskCompiler = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
if (!(Test-Path -LiteralPath $taskCompiler)) {
    $taskCommand = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($null -eq $taskCommand) { throw 'Install Inno Setup 6 or add ISCC.exe to PATH.' }
    $taskCompiler = $taskCommand.Source
}
& $taskCompiler "/DAppVersion=$taskVersion" "/DAppFileVersion=$taskFileVersion" "$taskRoot\installer\setup.iss"
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed' }
$taskInstaller = Join-Path $taskRoot "发布\YOUKAI_创作工具箱_${taskVersion}_安装包.exe"
$taskHashStream = [IO.File]::OpenRead($taskInstaller)
try {$taskDigest = [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($taskHashStream)).Replace('-','').ToLowerInvariant()} finally {$taskHashStream.Dispose()}
[IO.File]::WriteAllText($taskInstaller + '.sha256', $taskDigest + '  ' + [IO.Path]::GetFileName($taskInstaller) + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))
Write-Output "Built $taskInstaller"
