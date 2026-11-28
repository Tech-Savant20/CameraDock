param([string]$Destination = (Join-Path $env:LOCALAPPDATA 'Programs\CameraDock'))
$ErrorActionPreference = 'Stop'
# Run this copy from the published CameraDock folder. No administrator access needed.
$taskSource = Join-Path $PSScriptRoot 'CameraDock.exe'
if (-not (Test-Path -LiteralPath $taskSource)) {
    $taskSource = Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts\CameraDock\CameraDock.exe'
}
if (-not (Test-Path -LiteralPath $taskSource)) { throw 'Build the release first with scripts\build.ps1 -Publish.' }
$taskInstallDirectory = [IO.Path]::GetFullPath($Destination)
New-Item -ItemType Directory -Path $taskInstallDirectory -Force | Out-Null
$taskInstalledExe = Join-Path $taskInstallDirectory 'CameraDock.exe'
if ([IO.Path]::GetFullPath($taskSource) -ne $taskInstalledExe) { Copy-Item -LiteralPath $taskSource -Destination $taskInstalledExe -Force }
$taskShell = New-Object -ComObject WScript.Shell
foreach ($taskShortcutDirectory in @([Environment]::GetFolderPath('Desktop'), (Join-Path ([Environment]::GetFolderPath('Programs')) 'CameraDock'))) {
    New-Item -ItemType Directory -Path $taskShortcutDirectory -Force | Out-Null
    $taskShortcut = $taskShell.CreateShortcut((Join-Path $taskShortcutDirectory 'CameraDock.lnk'))
    $taskShortcut.TargetPath = $taskInstalledExe
    $taskShortcut.WorkingDirectory = $taskInstallDirectory
    $taskShortcut.Description = 'Camera and microphone controls in the system tray'
    $taskShortcut.Save()
}
Write-Output "Installed CameraDock to $taskInstalledExe"
Write-Output 'Open the desktop shortcut. Enable launch at sign-in from inside the app if wanted.'
