[CmdletBinding(SupportsShouldProcess=$true)]
param([switch]$KeepExpandedRuntime)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$taskPrefix=$taskRoot.TrimEnd([IO.Path]::DirectorySeparatorChar)+[IO.Path]::DirectorySeparatorChar
$taskComplete=Join-Path $taskRoot '发布\YOUKAI_完整版.exe'
$taskHashFile=$taskComplete+'.sha256'
if (!(Test-Path -LiteralPath $taskComplete) -or !(Test-Path -LiteralPath $taskHashFile)) {throw 'Keep the complete EXE and its SHA256 before cleaning the offline runtime.'}
$taskExpected=([IO.File]::ReadAllText($taskHashFile).Trim() -split '\s+')[0].ToLowerInvariant()
$taskHashStream=[IO.File]::OpenRead($taskComplete)
try {$taskActual=[BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($taskHashStream)).Replace('-','').ToLowerInvariant()} finally {$taskHashStream.Dispose()}
if ($taskActual -ne $taskExpected) {throw 'The complete EXE checksum does not match. Runtime cleanup stopped.'}
$taskTargets=@('build','发布\YOUKAI')
if (!$KeepExpandedRuntime) {$taskTargets+=@('release\YOUKAI\runtime','release\YOUKAI\modules')}
$taskArtifacts=Join-Path $taskRoot 'artifacts'
if (Test-Path -LiteralPath $taskArtifacts) {
    $taskTargets+=Get-ChildItem -LiteralPath $taskArtifacts -Directory | Where-Object {$_.Name -like 'standalone-*' -or $_.Name -like 'pdfppt-*'} | ForEach-Object {'artifacts\'+$_.Name}
}
$taskTargets+=Get-ChildItem -LiteralPath $taskRoot -Directory -Recurse -Force -Filter '__pycache__' | ForEach-Object {$_.FullName.Substring($taskPrefix.Length)}
foreach ($taskRelative in $taskTargets) {
    $taskTarget=[IO.Path]::GetFullPath((Join-Path $taskRoot $taskRelative))
    if (!$taskTarget.StartsWith($taskPrefix,[StringComparison]::OrdinalIgnoreCase) -or $taskTarget -eq $taskRoot) {throw 'Invalid cleanup directory.'}
    if (!(Test-Path -LiteralPath $taskTarget)) {continue}
    $taskReparse=@(Get-Item -LiteralPath $taskTarget -Force; Get-ChildItem -LiteralPath $taskTarget -Recurse -Force) | Where-Object {($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0}
    if ($taskReparse) {throw "Reparse point in cleanup directory: $taskTarget"}
    if ($PSCmdlet.ShouldProcess($taskTarget,'Remove generated build/runtime files')) {Remove-Item -LiteralPath $taskTarget -Recurse -Force}
}
$taskGeneratedFiles=@()
foreach ($taskFolder in @('tests','release\YOUKAI')) {
    $taskPath=Join-Path $taskRoot $taskFolder
    if (Test-Path -LiteralPath $taskPath) {$taskGeneratedFiles+=Get-ChildItem -LiteralPath $taskPath -File | Where-Object {$_.Extension -in @('.exe','.pdb')}}
}
$taskPdfiumCopy=Join-Path $taskRoot 'release\YOUKAI\pdfium.dll'
if (Test-Path -LiteralPath $taskPdfiumCopy) {$taskGeneratedFiles+=Get-Item -LiteralPath $taskPdfiumCopy}
foreach ($taskFile in $taskGeneratedFiles) {
    $taskResolved=[IO.Path]::GetFullPath($taskFile.FullName)
    if (!$taskResolved.StartsWith($taskPrefix,[StringComparison]::OrdinalIgnoreCase)) {throw 'Generated file outside project.'}
    if ($PSCmdlet.ShouldProcess($taskResolved,'Remove generated executable')) {Remove-Item -LiteralPath $taskResolved -Force}
}
Write-Output 'Build cleanup complete. Current installer, complete EXE, sources, archives, manuals and licenses retained.'
