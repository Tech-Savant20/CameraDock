$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskNativeDll = Join-Path $taskRoot 'artifacts\native\CameraDock.Transform.dll'
if (-not (Test-Path -LiteralPath $taskNativeDll)) { throw 'Run scripts\build-native.ps1 first.' }
$taskTools = & (Join-Path $PSScriptRoot 'setup-wdk-tools.ps1')
$taskPackage = Join-Path $taskRoot 'artifacts\driver'
New-Item -ItemType Directory -Force -Path $taskPackage | Out-Null
$taskInf = Join-Path $taskPackage 'CameraDock.Extension.inf'
$taskDll = Join-Path $taskPackage 'CameraDock.Transform.dll'
$taskCatalog = Join-Path $taskPackage 'CameraDock.Extension.cat'
$taskManifest = Join-Path $taskPackage 'wdk-validation.json'
Copy-Item -LiteralPath (Join-Path $taskRoot 'driver\CameraDock.Extension.inf') -Destination $taskInf -Force
Copy-Item -LiteralPath $taskNativeDll -Destination $taskDll -Force
# A failed or interrupted run must never leave an earlier successful report.
[IO.File]::WriteAllText($taskManifest, '{"PackageChecksPassed":false,"Status":"running"}')
& $taskTools.InfVerif /w /v $taskInf | Tee-Object -FilePath (Join-Path $taskRoot 'artifacts\infverif-windows.log')
$taskWindowsExit = $LASTEXITCODE
& $taskTools.InfVerif /h /v $taskInf | Tee-Object -FilePath (Join-Path $taskRoot 'artifacts\infverif-signing.log')
$taskSigningExit = $LASTEXITCODE
& $taskTools.Inf2Cat ('/driver:' + $taskPackage) /os:10_GE_X64,10_25H2_X64 /verbose | Tee-Object -FilePath (Join-Path $taskRoot 'artifacts\inf2cat.log')
$taskCatalogExit = $LASTEXITCODE
$taskPassed = $taskWindowsExit -eq 0 -and $taskSigningExit -eq 0 -and $taskCatalogExit -eq 0 -and (Test-Path -LiteralPath $taskCatalog)
$taskFiles = foreach ($taskPath in @($taskInf,$taskDll,$taskCatalog)) {
    if (Test-Path -LiteralPath $taskPath) { [pscustomobject]@{ Name=[IO.Path]::GetFileName($taskPath); Sha256=(Get-FileHash -LiteralPath $taskPath -Algorithm SHA256).Hash } }
}
$taskReport = [pscustomobject]@{
    SchemaVersion=1; Timestamp=[DateTimeOffset]::UtcNow.ToString('O'); WdkPackageVersion=$taskTools.PackageVersion
    Targets=@('10_GE_X64','10_25H2_X64'); InfVerifWindowsExitCode=$taskWindowsExit; InfVerifSigningExitCode=$taskSigningExit; Inf2CatExitCode=$taskCatalogExit
    PackageChecksPassed=$taskPassed; Files=@($taskFiles)
    CatalogSignatureStatus=$(if (Test-Path -LiteralPath $taskCatalog) { [string](Get-AuthenticodeSignature -LiteralPath $taskCatalog).Status } else { 'Missing' })
    LiveDriverInstalled=$false; LiveCrossApplicationValidated=$false; RollbackValidated=$false
}
$taskReport | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $taskManifest -Encoding UTF8
if (-not $taskPassed) { throw 'WDK package validation failed. See artifacts\wdk logs and artifacts\driver\wdk-validation.json.' }
Write-Output 'PASS Windows Driver INF rules, signature-requirements INF rules, and Windows 11 24H2/25H2 catalog generation.'
Write-Output 'Catalog is unsigned. No driver was installed; original-camera zoom and rollback remain untested.'
