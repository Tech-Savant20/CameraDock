param([Parameter(Mandatory=$true)][string]$RunDirectory, [switch]$RollbackOnly)
$ErrorActionPreference = 'Stop'
$taskRoot = [IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$taskAllowedRoot = [IO.Path]::GetFullPath((Join-Path $taskRoot 'artifacts\laptop-test')).TrimEnd('\') + '\'
$RunDirectory = [IO.Path]::GetFullPath($RunDirectory)
if (-not ($RunDirectory + '\').StartsWith($taskAllowedRoot,[StringComparison]::OrdinalIgnoreCase)) { throw 'Trial directory must be inside artifacts\laptop-test.' }
if (-not $RollbackOnly) {
    $taskPolicy = Get-Content -LiteralPath (Join-Path $taskRoot 'driver\validation.json') -Raw | ConvertFrom-Json
    if ($taskPolicy.driverChangesAllowed -ne $true) { throw 'CameraDock driver testing is disabled at the user''s request. Original camera drivers must remain unchanged.' }
    if ($taskPolicy.localTrialsPaused -eq $true) { throw ('Local driver trials are paused. ' + $taskPolicy.pauseReason) }
}
if (-not ([Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'The camera trial helper requires administrator elevation.' }
$taskManifest = Get-Content -LiteralPath (Join-Path $RunDirectory 'trial.json') -Raw | ConvertFrom-Json
$taskExtensionId = '{230ec79f-f73b-469d-9d6e-47117dd92abf}'
$taskClsid = '{26677DD4-C577-4F7A-851E-87D19AD9D178}'
$taskSnapshotPath = Join-Path $RunDirectory 'backup.json'
$taskResultPath = Join-Path $RunDirectory 'result.json'
$taskLogPath = Join-Path $RunDirectory 'admin.log'
$script:taskRebootRequired = Test-Path -LiteralPath (Join-Path $RunDirectory 'reboot-required.flag')
function Log([string]$Message) { Add-Content -LiteralPath $taskLogPath -Value ((Get-Date -Format o) + ' ' + $Message) }
function PublishedPackages {
    foreach ($taskInf in (Get-ChildItem "$env:windir\INF" -Filter 'oem*.inf')) {
        if ([IO.File]::ReadAllText($taskInf.FullName).IndexOf($taskExtensionId,[StringComparison]::OrdinalIgnoreCase) -ge 0) { $taskInf.Name }
    }
}
function Pnp([string[]]$Arguments) {
    Log ('pnputil ' + ($Arguments -join ' '))
    $taskText = & "$env:windir\System32\pnputil.exe" @Arguments 2>&1
    $taskExit = $LASTEXITCODE
    $taskText | ForEach-Object { Log ([string]$_) }
    if ($taskExit -eq 3010) {
        $script:taskRebootRequired = $true
        [IO.File]::WriteAllText((Join-Path $RunDirectory 'reboot-required.flag'),'Windows accepted the operation and requires a full system restart.')
        Log 'Operation accepted; system reboot required. Further device restarts will be skipped.'
        return
    }
    if ($taskExit -ne 0) { throw "PnPUtil failed with exit code $taskExit. See admin.log." }
}
function Probe([string]$Name,[switch]$Exercise) {
    $taskOutput = Join-Path $RunDirectory $Name
    $taskDll = Join-Path $taskRoot 'src\CameraDock\bin\x64\Release\net10.0-windows10.0.26100.0\CameraDock.dll'
    $taskDotnet = Join-Path $taskRoot '.tools\dotnet\dotnet.exe'
    $taskArguments = @(('"' + $taskDll + '"'),'--diagnose','--verify-preview','--output',('"' + $taskOutput + '"'))
    if ($Exercise) { $taskArguments += '--exercise-software-zoom' }
    $taskProcess = Start-Process -FilePath $taskDotnet -ArgumentList $taskArguments -WindowStyle Hidden -PassThru
    if (-not $taskProcess.WaitForExit(45000)) { $taskProcess.Kill(); throw 'Camera diagnostics timed out.' }
    if ($taskProcess.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $taskOutput)) { throw 'Camera diagnostics failed to produce a report.' }
    return Get-Content -LiteralPath $taskOutput -Raw | ConvertFrom-Json
}
function RemoveTrialTrust {
    foreach ($taskStoreName in @('Root','TrustedPublisher')) {
        $taskStore = [Security.Cryptography.X509Certificates.X509Store]::new($taskStoreName,'LocalMachine')
        try {
            $taskStore.Open('ReadWrite')
            foreach ($taskCertificate in $taskStore.Certificates) {
                if ($taskCertificate.Thumbprint -eq $taskManifest.CertificateThumbprint -and $taskCertificate.Subject -like 'CN=CameraDock Local Laptop Test *') { $taskStore.Remove($taskCertificate) }
            }
        } finally { $taskStore.Close() }
    }
}
function RestoreCamera {
    $taskErrors = [Collections.Generic.List[string]]::new()
    if (Test-Path -LiteralPath $taskSnapshotPath) {
        $taskBackup = Get-Content -LiteralPath $taskSnapshotPath -Raw | ConvertFrom-Json
        foreach ($taskInterface in $taskBackup.Interfaces) {
            try {
                if (-not $taskInterface.RegistryPath.StartsWith('SYSTEM\CurrentControlSet\Control\DeviceClasses\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected backup registry path.' }
                $taskKey = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($taskInterface.RegistryPath,$true)
                if (-not $taskKey) { throw 'Original device interface is missing.' }
                try {
                    $taskCurrent = @($taskKey.GetValue('CameraDeviceMftCLSIDChain'))
                    $taskBefore = @($taskInterface.Chain)
                    if (($taskCurrent -join ',') -ine ($taskBefore -join ',') -and ($taskCurrent -join ',') -ine ((@($taskBefore) + $taskClsid) -join ',')) { throw 'Camera chain changed unexpectedly; refusing an unrelated overwrite.' }
                    $taskKey.SetValue('CameraDeviceMftCLSIDChain',[string[]]$taskBefore,[Microsoft.Win32.RegistryValueKind]::MultiString)
                } finally { $taskKey.Dispose() }
            } catch { $taskErrors.Add($_.Exception.Message) }
        }
        # Package removal owns device reconfiguration. Extra restart-device calls
        # raced CameraMonitor and caused outstanding-open vetoes on this laptop.
        # No base/OEM driver is deleted or force-removed.
        foreach ($taskPublished in @(PublishedPackages)) {
            try {
                if ($taskPublished -notmatch '^oem\d+\.inf$') { throw 'Unexpected published INF name.' }
                Pnp -Arguments @('/delete-driver',$taskPublished,'/uninstall')
            } catch { $taskErrors.Add($_.Exception.Message) }
        }
        foreach ($taskInterface in $taskBackup.Interfaces) {
            try {
                $taskAfter = (Get-ItemProperty -LiteralPath ('HKLM:\' + $taskInterface.RegistryPath)).CameraDeviceMftCLSIDChain
                if (($taskAfter -join ',') -ine ($taskInterface.Chain -join ',')) { throw 'Original chain was not restored.' }
            } catch { $taskErrors.Add($_.Exception.Message) }
        }
    }
    try { RemoveTrialTrust } catch { $taskErrors.Add($_.Exception.Message) }
    if ($taskManifest.WatchdogTaskName) { Unregister-ScheduledTask -TaskName $taskManifest.WatchdogTaskName -Confirm:$false -ErrorAction SilentlyContinue }
    $taskConfigurationRestored = $taskErrors.Count -eq 0 -and @(PublishedPackages).Count -eq 0
    [pscustomobject]@{ Restored=($taskConfigurationRestored -and -not $script:taskRebootRequired); ConfigurationRestored=$taskConfigurationRestored; RebootRequired=$script:taskRebootRequired; Errors=@($taskErrors); Timestamp=[DateTimeOffset]::Now.ToString('o') } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $RunDirectory 'rollback.json') -Encoding UTF8
    if (-not $taskConfigurationRestored) { throw 'Automatic configuration restoration was incomplete; see rollback.json and the exported driver backup.' }
}
if ($RollbackOnly) { RestoreCamera; exit }
$taskResult = [ordered]@{ TrialStarted=[DateTimeOffset]::Now.ToString('o'); Installed=$false; ZoomControlAndFrameDeliveryPassed=$false; VisualCropVerified=$false; CrossApplicationVerified=$false; Restored=$false; RebootRequired=$false; Error=$null }
try {
    foreach ($taskFile in $taskManifest.Files) {
        if ($taskFile.Name -notin @('CameraDock.Extension.inf','CameraDock.Extension.cat','CameraDock.Transform.dll','test-certificate.cer')) { throw 'Unexpected trial file.' }
        if ((Get-FileHash -LiteralPath (Join-Path $RunDirectory $taskFile.Name) -Algorithm SHA256).Hash -ine $taskFile.Sha256) { throw 'Trial package changed after preparation.' }
    }
    $taskCertificate = [Security.Cryptography.X509Certificates.X509Certificate2]::new((Join-Path $RunDirectory 'test-certificate.cer'))
    if ($taskCertificate.Thumbprint -ne $taskManifest.CertificateThumbprint -or $taskCertificate.Subject -notlike 'CN=CameraDock Local Laptop Test *' -or $taskCertificate.NotAfter -gt (Get-Date).AddDays(3)) { throw 'Unexpected trial certificate.' }
    $taskCamera = @(Get-PnpDevice -PresentOnly -Class Camera | Where-Object { (Get-PnpDeviceProperty -InstanceId $_.InstanceId -KeyName DEVPKEY_Device_HardwareIds).Data -contains 'USB\VID_04F2&PID_B7B8&MI_00' })
    if ($taskCamera.Count -ne 1) { throw 'Expected exactly the inspected physical camera.' }
    if (@(PublishedPackages).Count -ne 0) { throw 'An existing CameraDock driver package is already installed.' }
    $taskDevice = $taskCamera[0]
    $taskBaseInf = (Get-PnpDeviceProperty -InstanceId $taskDevice.InstanceId -KeyName DEVPKEY_Device_DriverInfPath).Data
    $taskBaseVersion = (Get-PnpDeviceProperty -InstanceId $taskDevice.InstanceId -KeyName DEVPKEY_Device_DriverVersion).Data
    if ($taskBaseVersion -ne '5.0.18.267') { throw 'Base driver differs from the inspected version.' }
    $taskInterfaces = @()
    $taskPrefix = '##?#' + $taskDevice.InstanceId.Replace('\','#') + '#'
    foreach ($taskCategory in @('{E5323777-F976-4F5B-9B55-B94699C46E44}','{6994AD05-93EF-11D0-A3CC-00A0C9223196}','{65E8773D-8F56-11D0-A3B9-00A0C9223196}')) {
        Get-ChildItem -LiteralPath ('HKLM:\SYSTEM\CurrentControlSet\Control\DeviceClasses\' + $taskCategory) -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName.StartsWith($taskPrefix,[StringComparison]::OrdinalIgnoreCase) } | ForEach-Object {
            $taskKeyPath = Join-Path $_.PSPath '#GLOBAL\Device Parameters'
            $taskValues = Get-ItemProperty -LiteralPath $taskKeyPath
            $taskChain = @($taskValues.CameraDeviceMftCLSIDChain)
            if (($taskChain -join ',') -ine '{3D096DDE-8971-4AD5-98F9-C74F56492630},{55DF2DA5-6817-486F-933B-2324858CAE30},{D8AF2BBF-356C-4079-AEA7-2D80D7904E8E}') { throw 'Unexpected original chain.' }
            $taskInterfaces += [pscustomobject]@{ RegistryPath=$taskValues.PSPath.Substring($taskValues.PSPath.IndexOf('HKEY_LOCAL_MACHINE\') + 'HKEY_LOCAL_MACHINE\'.Length); Chain=$taskChain }
        }
    }
    if ($taskInterfaces.Count -ne 3) { throw 'Expected all three original camera interfaces.' }
    $taskExport = Join-Path $RunDirectory 'original-driver'
    New-Item -ItemType Directory -Force -Path $taskExport | Out-Null
    Pnp -Arguments @('/export-driver',[string]$taskBaseInf,$taskExport)
    [pscustomobject]@{ InstanceId=$taskDevice.InstanceId; BaseInf=$taskBaseInf; BaseVersion=$taskBaseVersion; Interfaces=$taskInterfaces } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $taskSnapshotPath -Encoding UTF8
    # A SYSTEM watchdog restores the exact snapshot if this helper crashes or hangs.
    $taskPowerShell = "$env:windir\System32\WindowsPowerShell\v1.0\powershell.exe"
    $taskAction = New-ScheduledTaskAction -Execute $taskPowerShell -Argument ('-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + $PSCommandPath + '" -RunDirectory "' + $RunDirectory + '" -RollbackOnly')
    $taskTrigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(4)
    $taskPrincipal = New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    Register-ScheduledTask -TaskName $taskManifest.WatchdogTaskName -Action $taskAction -Trigger $taskTrigger -Principal $taskPrincipal -Force | Out-Null
    foreach ($taskStoreName in @('Root','TrustedPublisher')) {
        $taskStore = [Security.Cryptography.X509Certificates.X509Store]::new($taskStoreName,'LocalMachine')
        try { $taskStore.Open('ReadWrite'); $taskStore.Add($taskCertificate) } finally { $taskStore.Close() }
    }
    foreach ($taskName in @('CameraDock.Extension.cat','CameraDock.Transform.dll')) {
        $taskSignature = Get-AuthenticodeSignature -LiteralPath (Join-Path $RunDirectory $taskName)
        if ($taskSignature.Status -ne 'Valid' -or $taskSignature.SignerCertificate.Thumbprint -ne $taskManifest.CertificateThumbprint) { throw 'Test signature was not trusted after temporary certificate import.' }
    }
    Pnp -Arguments @('/add-driver',(Join-Path $RunDirectory 'CameraDock.Extension.inf'),'/install')
    $taskResult.Installed = $true
    if ($script:taskRebootRequired) { throw 'Windows accepted installation but requires a system restart. The trial will remove the extension and restore configuration; restart before checking camera health.' }
    if (Test-Path -LiteralPath (Join-Path $RunDirectory 'rollback.json')) { throw 'Watchdog has already restored the camera.' }
    # /add-driver /install already reconfigured the camera. Use its result and
    # probe directly; a second forced restart can be vetoed by CameraMonitor.
    $taskProbe = Probe 'live-camera.json' -Exercise
    $taskActual = @($taskProbe.Cameras | Where-Object { $null -ne $_.State.SoftwareCrop })
    if ($taskActual.Count -ne 1 -or $taskActual[0].SoftwareZoomTrial.Failed -eq $true -or $null -eq $taskActual[0].SoftwareZoomTrial.Frames) { throw 'The physical camera did not deliver frames through the CameraDock zoom extension. See live-camera.json.' }
    $taskResult.ZoomControlAndFrameDeliveryPassed = $true
} catch {
    $taskResult.Error = $_.Exception.Message
    Log $_.Exception.ToString()
    Get-WinEvent -FilterHashtable @{ LogName='Microsoft-Windows-CodeIntegrity/Operational'; StartTime=(Get-Date).AddMinutes(-10) } -ErrorAction SilentlyContinue | Where-Object Message -Match 'CameraDock' | Select-Object TimeCreated,Id,Message | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $RunDirectory 'code-integrity-events.json') -Encoding UTF8
} finally {
    try { RestoreCamera; $taskRollback = Get-Content -LiteralPath (Join-Path $RunDirectory 'rollback.json') -Raw | ConvertFrom-Json; $taskResult.Restored=$taskRollback.Restored } catch { $taskResult.Error = [string]$taskResult.Error + ' ROLLBACK: ' + $_.Exception.Message }
    $taskResult.RebootRequired=$script:taskRebootRequired
    if (-not $script:taskRebootRequired) { try { $null = Probe 'after-rollback-camera.json' } catch { Log ('Post-rollback diagnostic: ' + $_.Exception.Message) } }
    $taskResult | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $taskResultPath -Encoding UTF8
}
