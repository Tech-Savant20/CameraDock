$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskVersion = '10.0.26100.6584'
$taskArchive = Join-Path $taskRoot ".tools\wdk-$taskVersion.nupkg"
$taskDestination = Join-Path $taskRoot '.tools\wdk'
$taskExpectedHash = 'C393D03DFB640B5C92F546B32F6770EF68CD3AAF691956E7D66D8E2C28A1B55E'
New-Item -ItemType Directory -Force -Path (Split-Path $taskArchive -Parent) | Out-Null
if (-not (Test-Path -LiteralPath $taskArchive)) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/microsoft.windows.wdk.x64/$taskVersion/microsoft.windows.wdk.x64.$taskVersion.nupkg" -OutFile $taskArchive
}
if ((Get-FileHash -LiteralPath $taskArchive -Algorithm SHA256).Hash -ne $taskExpectedHash) { throw 'WDK archive checksum mismatch.' }
# The pinned archive was also verified with `dotnet nuget verify --all` as a
# Microsoft-authored, NuGet-repository-signed package. Extract only validator tools.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$taskZip = [IO.Compression.ZipFile]::OpenRead($taskArchive)
try {
    $taskPrefixes = @('c/bin/10.0.26100.0/x86/','c/tools/10.0.26100.0/x64/','c/build/10.0.26100.0/bin/x64/','c/build/10.0.26100.0/1033/')
    $taskResolvedRoot = [IO.Path]::GetFullPath($taskDestination).TrimEnd('\') + '\'
    foreach ($taskEntry in $taskZip.Entries) {
        $taskName = $taskEntry.FullName.Replace('//','/')
        if (-not ($taskPrefixes | Where-Object { $taskName.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) })) { continue }
        $taskPath = [IO.Path]::GetFullPath((Join-Path $taskDestination $taskName))
        if (-not $taskPath.StartsWith($taskResolvedRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'WDK archive entry escapes the tool directory.' }
        if (-not $taskEntry.Name) { New-Item -ItemType Directory -Force -Path $taskPath | Out-Null; continue }
        New-Item -ItemType Directory -Force -Path (Split-Path $taskPath -Parent) | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($taskEntry, $taskPath, $true)
    }
} finally { $taskZip.Dispose() }
[pscustomobject]@{
    PackageVersion=$taskVersion
    InfVerif=(Join-Path $taskDestination 'c\tools\10.0.26100.0\x64\infverif.exe')
    Inf2Cat=(Join-Path $taskDestination 'c\bin\10.0.26100.0\x86\Inf2Cat.exe')
}
