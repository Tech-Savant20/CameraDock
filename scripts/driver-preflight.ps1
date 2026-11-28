param([string]$PackageDirectory)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
if (-not $PackageDirectory) { $PackageDirectory = Join-Path $taskRoot 'artifacts\driver' }
$taskInventory = Join-Path $taskRoot 'artifacts\driver-preflight-inventory.json'
& (Join-Path $PSScriptRoot 'inspect-camera-driver.ps1') -OutputPath $taskInventory | Out-Null
$taskReport = Get-Content -LiteralPath $taskInventory -Raw | ConvertFrom-Json
$taskIssues = [Collections.Generic.List[string]]::new()
$taskCamera = @($taskReport.Cameras | Where-Object { $_.HardwareIds -contains 'USB\VID_04F2&PID_B7B8&MI_00' })
if ($taskCamera.Count -ne 1) { $taskIssues.Add('The package supports only the inspected USB VID_04F2 PID_B7B8 MI_00 camera.') }
else {
    if ($taskCamera[0].DriverVersion -ne '5.0.18.267' -or $taskCamera[0].Provider -ne 'SunplusIT') { $taskIssues.Add('The base camera driver differs from the inspected SunplusIT version.') }
    $taskExpected = @('{3D096DDE-8971-4AD5-98F9-C74F56492630}','{55DF2DA5-6817-486F-933B-2324858CAE30}','{D8AF2BBF-356C-4079-AEA7-2D80D7904E8E}') -join ','
    if (@($taskCamera[0].Interfaces).Count -ne 3) { $taskIssues.Add('Expected all three camera device interfaces to be present.') }
    foreach ($taskInterface in $taskCamera[0].Interfaces) {
        if (($taskInterface.Chain -join ',') -ine $taskExpected) { $taskIssues.Add('The existing device processing chain differs; no automatic overwrite is allowed.') }
    }
}
foreach ($taskName in @('CameraDock.Transform.dll','CameraDock.Extension.cat')) {
    $taskPath = Join-Path $PackageDirectory $taskName
    if (-not (Test-Path -LiteralPath $taskPath)) { $taskIssues.Add("Missing $taskName."); continue }
    if ((Get-AuthenticodeSignature -LiteralPath $taskPath).Status -ne 'Valid') { $taskIssues.Add("$taskName does not have a trusted signature.") }
}
$taskValidationValid = $false
$taskValidationPath = Join-Path $PackageDirectory 'wdk-validation.json'
if (Test-Path -LiteralPath $taskValidationPath) {
    try {
        $taskValidation = Get-Content -LiteralPath $taskValidationPath -Raw | ConvertFrom-Json
        $taskValidationValid = $taskValidation.SchemaVersion -eq 1 -and $taskValidation.PackageChecksPassed -eq $true -and $taskValidation.InfVerifWindowsExitCode -eq 0 -and $taskValidation.InfVerifSigningExitCode -eq 0 -and $taskValidation.Inf2CatExitCode -eq 0 -and @($taskValidation.Files).Count -eq 3
        foreach ($taskName in @('CameraDock.Extension.inf','CameraDock.Transform.dll','CameraDock.Extension.cat')) {
            $taskEntry = @($taskValidation.Files | Where-Object { $_.Name -eq $taskName })
            $taskPath = Join-Path $PackageDirectory $taskName
            if ($taskEntry.Count -ne 1 -or -not (Test-Path -LiteralPath $taskPath)) { $taskValidationValid=$false; continue }
            if ((Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash -ine $taskEntry[0].Sha256) { $taskValidationValid=$false }
        }
    } catch { $taskValidationValid=$false }
}
if (-not $taskValidationValid) { $taskIssues.Add('WDK validation evidence is missing, failed, or does not match the current INF, DLL, and catalog.') }
$taskIssues.Add('Live installation is not enabled in this prototype. A signed-package installation and rollback procedure must first be validated on an isolated test system.')
$taskResult = [pscustomobject]@{ ReadyForLiveInstall=$false; PackageChecksPassed=$taskValidationValid; Issues=@($taskIssues); DriverChanged=$false }
$taskResult | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $taskRoot 'artifacts\driver-preflight.json') -Encoding UTF8
$taskResult | ConvertTo-Json -Depth 4
# This is a read-only feasibility gate, not an installer. It never invokes pnputil
# to install, changes registry registration, or weakens signing enforcement.
