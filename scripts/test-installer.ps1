param([switch]$KeepInstalled)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskProduct = [xml](Get-Content (Join-Path $taskRoot 'src\CameraDock\CameraDock.csproj') -Raw)
$taskVersion = [string]$taskProduct.Project.PropertyGroup.Version
$taskSetup = Join-Path $taskRoot "artifacts\CameraDock-Setup-$taskVersion-win-x64.exe"
$taskDirectory = Join-Path $env:LOCALAPPDATA 'Programs\CameraDock'
$taskExe = Join-Path $taskDirectory 'CameraDock.exe'
$taskRegistration = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{AAACB7F7-A258-4DC2-A53A-44ED34E84BA4}_is1'
if (-not (Test-Path -LiteralPath $taskSetup)) { throw 'Build the installer first.' }
if ((Test-Path -LiteralPath $taskExe) -and -not $KeepInstalled) { throw 'An app installation already exists. Use -KeepInstalled to test and restore it, or test on a clean Windows account.' }
# Only stop this installation, never another process that happens to share its name.
Get-Process CameraDock -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $taskExe } | Stop-Process
function Install-Release {
    $taskArguments = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/TASKS=desktopicon',('/DIR="' + $taskDirectory + '"'))
    $taskProcess = Start-Process -FilePath $taskSetup -ArgumentList $taskArguments -WindowStyle Hidden -PassThru -Wait
    if ($taskProcess.ExitCode -ne 0) { throw "Installer failed with exit code $($taskProcess.ExitCode)." }
    if (-not (Test-Path -LiteralPath $taskExe)) { throw 'Installer did not install the executable.' }
    $taskInstalledVersion = (Get-ItemProperty -LiteralPath $taskRegistration).DisplayVersion
    if ($taskInstalledVersion -ne $taskVersion) { throw 'Installed-app registration has the wrong version.' }
    if ((Get-FileHash -LiteralPath $taskExe).Hash -ne (Get-FileHash -LiteralPath (Join-Path $taskRoot 'artifacts\CameraDock\CameraDock.exe')).Hash) { throw 'Installed executable does not match the release.' }
}
Install-Release
Write-Output 'PASS EXE installer installs and registers the correct application'
$taskDiagnostic = Join-Path $taskRoot 'artifacts\setup-diagnostics.json'
$taskProcess = Start-Process -FilePath $taskExe -ArgumentList @('--diagnose','--verify-preview','--output',('"' + $taskDiagnostic + '"')) -WindowStyle Hidden -PassThru -Wait
if ($taskProcess.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $taskDiagnostic)) { throw 'Installed executable could not run diagnostics.' }
Write-Output 'PASS Installed executable runs with its bundled runtime'
Install-Release
Write-Output 'PASS Reinstalling the same version succeeds'
$taskUninstaller = Join-Path $taskDirectory 'unins000.exe'
$taskProcess = Start-Process -FilePath $taskUninstaller -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART') -WindowStyle Hidden -PassThru -Wait
if ($taskProcess.ExitCode -ne 0 -or (Test-Path -LiteralPath $taskExe) -or (Test-Path -LiteralPath $taskRegistration)) { throw 'Uninstaller did not remove the executable and app registration.' }
Write-Output 'PASS Uninstaller removes application files and registration'
if ($KeepInstalled) {
    Install-Release
    Start-Process -FilePath $taskExe -ArgumentList '--background' -WindowStyle Hidden
    Write-Output 'Restored the installation and started CameraDock in the tray.'
}
