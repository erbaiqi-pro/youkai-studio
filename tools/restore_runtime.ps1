param()
$ErrorActionPreference='Stop'
$taskRoot=Split-Path -Parent $PSScriptRoot
$taskExe=Join-Path $taskRoot '发布\YOUKAI_完整版.exe'
$taskRelease=[IO.Path]::GetFullPath((Join-Path $taskRoot 'release\YOUKAI'))
if (!(Test-Path -LiteralPath $taskExe)) {throw 'Keep 发布\YOUKAI_完整版.exe with the project: it supplies the offline development runtime.'}
Add-Type -AssemblyName System.IO.Compression
$taskAssembly=[Reflection.Assembly]::LoadFile($taskExe)
$taskStream=$taskAssembly.GetManifestResourceStream('YOUKAI.Payload')
if ($null -eq $taskStream) {throw 'The complete EXE has no offline payload.'}
$taskZip=New-Object IO.Compression.ZipArchive($taskStream,[IO.Compression.ZipArchiveMode]::Read)
$taskPrefix=$taskRelease.TrimEnd([IO.Path]::DirectorySeparatorChar)+[IO.Path]::DirectorySeparatorChar
$taskRestored=0
try {
    foreach ($taskEntry in $taskZip.Entries) {
        if (!$taskEntry.FullName.StartsWith('YOUKAI/')) {throw 'Unexpected payload entry.'}
        $taskRelative=$taskEntry.FullName.Substring(7)
        if (!($taskRelative.StartsWith('runtime/') -or $taskRelative.StartsWith('modules/') -or $taskRelative.StartsWith('第三方许可/'))) {continue}
        if ($taskEntry.FullName.EndsWith('/')) {continue}
        $taskTarget=[IO.Path]::GetFullPath([IO.Path]::Combine($taskRelease,$taskRelative.Replace('/',[IO.Path]::DirectorySeparatorChar)))
        if (!$taskTarget.StartsWith($taskPrefix,[StringComparison]::OrdinalIgnoreCase)) {throw 'Payload path escapes the release directory.'}
        $taskProbe=[IO.Path]::GetDirectoryName($taskTarget)
        while ($taskProbe.StartsWith($taskPrefix,[StringComparison]::OrdinalIgnoreCase)) {
            if ([IO.Directory]::Exists($taskProbe) -and (([IO.File]::GetAttributes($taskProbe) -band [IO.FileAttributes]::ReparsePoint) -ne 0)) {throw 'Reparse point in runtime destination.'}
            $taskProbe=[IO.Path]::GetDirectoryName($taskProbe)
        }
        if ([IO.File]::Exists($taskTarget) -and (New-Object IO.FileInfo($taskTarget)).Length -eq $taskEntry.Length) {continue}
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($taskTarget)) | Out-Null
        $taskInput=$taskEntry.Open()
        try {$taskOutput=[IO.File]::Open($taskTarget,[IO.FileMode]::Create,[IO.FileAccess]::Write,[IO.FileShare]::None); try {$taskInput.CopyTo($taskOutput)} finally {$taskOutput.Dispose()}} finally {$taskInput.Dispose()}
        $taskRestored++
    }
} finally {$taskZip.Dispose();$taskStream.Dispose()}
Write-Output "Offline dependency files restored: $taskRestored"
