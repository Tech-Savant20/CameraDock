param([switch]$LiveLaptopTest, [switch]$ShowAdminWindow)
$ErrorActionPreference = 'Stop'
if (-not $LiveLaptopTest) { throw 'This temporary physical-camera trial requires the explicit -LiveLaptopTest switch. It invokes a UAC-protected helper and always attempts rollback.' }
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskPolicy = Get-Content -LiteralPath (Join-Path $taskRoot 'driver\validation.json') -Raw | ConvertFrom-Json
if ($taskPolicy.driverChangesAllowed -ne $true) { throw 'CameraDock driver testing is disabled at the user''s request. Original camera drivers must remain unchanged. No camera, certificate, or driver changes were made by this launch.' }
if ($taskPolicy.localTrialsPaused -eq $true) { throw ('Local driver trials are paused. ' + $taskPolicy.pauseReason + ' No camera, certificate, or driver changes were made by this launch.') }
$taskRunId = [Guid]::NewGuid().ToString('N')
$taskRunDirectory = Join-Path $taskRoot ('artifacts\laptop-test\' + $taskRunId)
New-Item -ItemType Directory -Force -Path $taskRunDirectory | Out-Null
$taskFirstTrial = $false
$taskTrialMutex = [Threading.Mutex]::new($true,'Local\CameraDock-LaptopCameraTrial',[ref]$taskFirstTrial)
if (-not $taskFirstTrial) { $taskTrialMutex.Dispose(); throw 'Another laptop camera trial is already active. Finish or cancel it before starting another.' }
$taskCertificate = $null
try {
    # Refuse another driver trial while the original camera already needs reboot
    # or cannot stream. This runs without elevation and before creating a signer.
    $taskBaseline = Join-Path $taskRunDirectory 'baseline-camera.json'
    $taskApp = Join-Path $taskRoot 'src\CameraDock\bin\x64\Release\net10.0-windows10.0.26100.0\CameraDock.dll'
    $taskDotnet = Join-Path $taskRoot '.tools\dotnet\dotnet.exe'
    $taskBaselineArguments = @(('"' + $taskApp + '"'),'--diagnose','--verify-preview','--output',('"' + $taskBaseline + '"'))
    $taskBaselineProcess = Start-Process -FilePath $taskDotnet -ArgumentList $taskBaselineArguments -WindowStyle Hidden -PassThru
    if (-not $taskBaselineProcess.WaitForExit(45000)) { $taskBaselineProcess.Kill(); throw 'Original camera health check timed out; no driver changes were made.' }
    if (-not (Test-Path -LiteralPath $taskBaseline)) { throw 'Original camera health check failed; no driver changes were made.' }
    $taskBaselineReport = Get-Content -LiteralPath $taskBaseline -Raw | ConvertFrom-Json
    $taskBaselineCamera = @($taskBaselineReport.Cameras | Where-Object Name -eq 'Integrated Camera')
    if ($taskBaselineCamera.Count -ne 1 -or $taskBaselineCamera[0].PreviewCheck -notlike 'Received a live frame*') {
        throw 'The original camera is not ready for a trial. If Windows reports reboot required, save your work and restart the laptop first. No certificate or driver changes were made.'
    }
    $taskTools = & (Join-Path $PSScriptRoot 'setup-wdk-tools.ps1')
    $taskSignTool = Get-ChildItem (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin') -Recurse -Filter signtool.exe | Where-Object FullName -Match '\\x64\\' | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
    if (-not $taskSignTool) { throw 'SignTool is required.' }
    Copy-Item -LiteralPath (Join-Path $taskRoot 'artifacts\native\CameraDock.Transform.dll') -Destination (Join-Path $taskRunDirectory 'CameraDock.Transform.dll')
    Copy-Item -LiteralPath (Join-Path $taskRoot 'driver\CameraDock.Extension.inf') -Destination (Join-Path $taskRunDirectory 'CameraDock.Extension.inf')
    $taskCertificate = New-SelfSignedCertificate -Type CodeSigningCert -Subject ('CN=CameraDock Local Laptop Test ' + $taskRunId) -CertStoreLocation 'Cert:\CurrentUser\My' -KeyExportPolicy NonExportable -HashAlgorithm SHA256 -NotBefore (Get-Date).AddMinutes(-5) -NotAfter (Get-Date).AddDays(2)
    Export-Certificate -Cert $taskCertificate -FilePath (Join-Path $taskRunDirectory 'test-certificate.cer') | Out-Null
    & $taskSignTool sign /s My /sha1 $taskCertificate.Thumbprint /fd SHA256 (Join-Path $taskRunDirectory 'CameraDock.Transform.dll')
    if ($LASTEXITCODE -ne 0) { throw 'Could not test-sign the user-mode processing DLL.' }
    & $taskTools.InfVerif /w (Join-Path $taskRunDirectory 'CameraDock.Extension.inf')
    if ($LASTEXITCODE -ne 0) { throw 'Trial INF validation failed.' }
    & $taskTools.Inf2Cat ('/driver:' + $taskRunDirectory) /os:10_GE_X64,10_25H2_X64
    if ($LASTEXITCODE -ne 0) { throw 'Trial catalog generation failed.' }
    & $taskSignTool sign /s My /sha1 $taskCertificate.Thumbprint /fd SHA256 (Join-Path $taskRunDirectory 'CameraDock.Extension.cat')
    if ($LASTEXITCODE -ne 0) { throw 'Could not test-sign the catalog.' }
    $taskFiles = foreach ($taskName in @('CameraDock.Extension.inf','CameraDock.Extension.cat','CameraDock.Transform.dll','test-certificate.cer')) {
        [pscustomobject]@{ Name=$taskName; Sha256=(Get-FileHash -LiteralPath (Join-Path $taskRunDirectory $taskName) -Algorithm SHA256).Hash }
    }
    [pscustomobject]@{ RunId=$taskRunId; CertificateThumbprint=$taskCertificate.Thumbprint; WatchdogTaskName=('CameraDock-LaptopTrial-' + $taskRunId); Files=@($taskFiles) } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskRunDirectory 'trial.json') -Encoding UTF8
    Write-Output "Prepared signed trial and rollback helper in $taskRunDirectory"
    Write-Output 'Windows administrator confirmation is required for the temporary install. Boot security is not changed.'
    $taskHelper = Join-Path $PSScriptRoot 'laptop-camera-trial-admin.ps1'
    $taskArguments = @('-NoProfile','-ExecutionPolicy','Bypass','-File',('"' + $taskHelper + '"'),'-RunDirectory',('"' + $taskRunDirectory + '"'))
    $taskWindowStyle = if ($ShowAdminWindow) { 'Normal' } else { 'Hidden' }
    try {
        $taskElevated = Start-Process -FilePath "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe" -Verb RunAs -WindowStyle $taskWindowStyle -ArgumentList $taskArguments -PassThru
    } catch {
        [pscustomobject]@{ Stage='Administrator elevation'; HelperStarted=$false; CameraChanged=$false; Error=$_.Exception.Message } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskRunDirectory 'elevation-error.json') -Encoding UTF8
        throw "Windows did not start the administrator helper. No camera driver changes were made. Start this test from your desktop or an administrator PowerShell window. Details: $($_.Exception.Message)"
    }
    $taskDeadline = (Get-Date).AddMinutes(5)
    while (-not $taskElevated.HasExited) {
        if ((Get-Date) -gt $taskDeadline) { throw 'The helper is still running. Its four-minute SYSTEM rollback watchdog should restore the camera; inspect this run directory before any further trials.' }
        Start-Sleep -Seconds 2
    }
    $taskResult = Join-Path $taskRunDirectory 'result.json'
    if (-not (Test-Path -LiteralPath $taskResult)) { throw "The elevated helper did not return a result. Inspect $taskRunDirectory." }
    Get-Content -LiteralPath $taskResult
} finally {
    # The public test certificate may remain in this ignored run folder, but its
    # private signing identity is never exported and is removed after the trial.
    if ($taskCertificate) { Remove-Item -LiteralPath ('Cert:\CurrentUser\My\' + $taskCertificate.Thumbprint) -Force -ErrorAction SilentlyContinue }
    $taskTrialMutex.ReleaseMutex()
    $taskTrialMutex.Dispose()
}
