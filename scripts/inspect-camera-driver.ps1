param([string]$OutputPath)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
if (-not $OutputPath) { $OutputPath = Join-Path $taskRoot 'artifacts\camera-driver-inspection.json' }
$taskDevices = @(Get-PnpDevice -PresentOnly -Class Camera)
$taskResults = foreach ($taskDevice in $taskDevices) {
    $taskProperties = @{}
    Get-PnpDeviceProperty -InstanceId $taskDevice.InstanceId | ForEach-Object { $taskProperties[$_.KeyName] = $_.Data }
    $taskInterfaces = foreach ($taskCategory in @('{E5323777-F976-4F5B-9B55-B94699C46E44}','{6994AD05-93EF-11D0-A3CC-00A0C9223196}','{65E8773D-8F56-11D0-A3B9-00A0C9223196}')) {
        $taskRegistryRoot = 'HKLM:\SYSTEM\CurrentControlSet\Control\DeviceClasses\' + $taskCategory
        $taskInstancePattern = '##?#' + $taskDevice.InstanceId.Replace('\','#') + '#'
        Get-ChildItem -LiteralPath $taskRegistryRoot -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName.StartsWith($taskInstancePattern, [StringComparison]::OrdinalIgnoreCase) } | ForEach-Object {
            $taskValues = Get-ItemProperty -LiteralPath (Join-Path $_.PSPath '#GLOBAL\Device Parameters') -ErrorAction SilentlyContinue
            [pscustomobject]@{ Category=$taskCategory; Chain=@($taskValues.CameraDeviceMftCLSIDChain); Legacy=$taskValues.CameraDeviceMftCLSID; PlatformEnabled=$taskValues.EnablePlatformDmft }
        }
    }
    [pscustomobject]@{
        Name=$taskDevice.FriendlyName
        HardwareIds=$taskProperties['DEVPKEY_Device_HardwareIds']
        DriverInf=$taskProperties['DEVPKEY_Device_DriverInfPath']
        DriverVersion=$taskProperties['DEVPKEY_Device_DriverVersion']
        Provider=$taskProperties['DEVPKEY_Device_DriverProvider']
        Interfaces=@($taskInterfaces)
    }
}
$taskReport = [pscustomobject]@{
    Timestamp=[DateTimeOffset]::Now.ToString('O')
    Cameras=@($taskResults)
    CodeSigningIdentitiesAvailable=@(Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object { $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date) }).Count
    LiveDriverModified=$false
}
New-Item -ItemType Directory -Force -Path (Split-Path ([IO.Path]::GetFullPath($OutputPath)) -Parent) | Out-Null
$taskReport | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $OutputPath -Encoding UTF8
Write-Output "Read-only driver inventory written to $OutputPath"
