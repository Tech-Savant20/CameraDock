$ErrorActionPreference = 'Stop'
if (Test-Path Variable:\PSNativeCommandUseErrorActionPreference) { $PSNativeCommandUseErrorActionPreference=$false }
$taskRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$taskHelper = Join-Path $taskRoot 'scripts\laptop-camera-trial-admin.ps1'
$taskTokens = $null
$taskErrors = $null
$taskAst = [Management.Automation.Language.Parser]::ParseFile($taskHelper,[ref]$taskTokens,[ref]$taskErrors)
if ($taskErrors.Count) { throw 'The privileged trial helper has syntax errors.' }

# Package installation already reconfigures/restarts this camera. Event 225 in
# the laptop trial showed CameraMonitor vetoing the extra restart requested by
# the helper. Enforce this workflow boundary without touching any real device.
$taskPnpCalls = @($taskAst.FindAll({ param($node) $node -is [Management.Automation.Language.CommandAst] -and $node.GetCommandName() -eq 'Pnp' },$true))
$taskForcedRestarts = @($taskPnpCalls | Where-Object { $_.Extent.Text -match '/restart-device' })
if ($taskForcedRestarts.Count) { throw "Trial helper contains $($taskForcedRestarts.Count) redundant device restart calls. Use package install/uninstall results instead." }
Write-Output 'PASS No extra device restarts after package installation or removal'

# Exercise the real Pnp wrapper in isolation. Replace ONLY its native command
# boundary with a throwaway executable script returning selected exit codes.
# The helper's top-level administrator/install/registry code is never executed.
$taskDefinition = $taskAst.Find({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Pnp' },$true)
$taskBoundary = '& "$env:windir\System32\pnputil.exe" @Arguments 2>&1'
if (-not $taskDefinition -or -not $taskDefinition.Extent.Text.Contains($taskBoundary)) { throw 'Native-command isolation seam changed; refusing to run this test.' }
$taskFixture = Join-Path ([IO.Path]::GetTempPath()) ('CameraDockFlowChecks-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskFixture | Out-Null
$taskFakePnP = Join-Path $taskFixture 'fake-pnputil.cmd'
$RunDirectory = $taskFixture
function Log([string]$Message) { }
try {
    [IO.File]::WriteAllText($taskFakePnP,'@exit /b %1')
    $taskIsolatedFunction = $taskDefinition.Extent.Text.Replace($taskBoundary,'& $taskFakePnP @Arguments 2>&1')
    . ([scriptblock]::Create($taskIsolatedFunction))
    $script:taskRebootRequired=$false
    Pnp -Arguments @('0')
    if ($script:taskRebootRequired) { throw 'A successful operation incorrectly requires reboot.' }
    Write-Output 'PASS Native success remains successful'
    Pnp -Arguments @('3010')
    if (-not $script:taskRebootRequired -or -not (Test-Path (Join-Path $RunDirectory 'reboot-required.flag'))) { throw 'Reboot-required success was not recorded.' }
    Write-Output 'PASS Reboot-required success is recorded without a generic error'
    $taskCaught=$false
    try { Pnp -Arguments @('50') } catch { $taskCaught=$true }
    if (-not $taskCaught) { throw 'An actual native error was suppressed.' }
    Write-Output 'PASS Actual native failures still fail'
} finally {
    foreach ($taskName in @('fake-pnputil.cmd','reboot-required.flag')) {
        $taskFile = Join-Path $taskFixture $taskName
        if (Test-Path -LiteralPath $taskFile) { Remove-Item -LiteralPath $taskFile }
    }
    Remove-Item -LiteralPath $taskFixture
}
# The deliberately simulated failure must not become the test process's exit code.
$global:LASTEXITCODE=0
