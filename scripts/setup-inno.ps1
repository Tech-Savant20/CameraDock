$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskTools = Join-Path $taskRoot '.tools'
$taskInnoDirectory = Join-Path $taskTools 'inno'
$taskCompiler = Join-Path $taskInnoDirectory 'ISCC.exe'
if (Test-Path -LiteralPath $taskCompiler) { Write-Output $taskCompiler; return }
New-Item -ItemType Directory -Path $taskTools -Force | Out-Null
$taskDownload = Join-Path $taskTools 'innosetup-6.7.4.exe'
$taskExpectedHash = 'A549929319F9120716677C685535CA4671E4B937B5FDC87E2585F32D8EB30E8C'
if (-not (Test-Path -LiteralPath $taskDownload)) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/jrsoftware/issrc/releases/download/is-6_7_4/innosetup-6.7.4.exe' -OutFile $taskDownload
}
if ((Get-FileHash -LiteralPath $taskDownload -Algorithm SHA256).Hash -ne $taskExpectedHash) { throw 'Inno Setup download checksum does not match the official release.' }
$taskInstall = Start-Process -FilePath $taskDownload -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/CURRENTUSER',('/DIR="' + $taskInnoDirectory + '"')) -WindowStyle Hidden -PassThru -Wait
if ($taskInstall.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $taskCompiler)) { throw 'Inno Setup compiler installation failed.' }
Write-Output $taskCompiler
