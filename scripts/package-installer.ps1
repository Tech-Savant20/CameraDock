param([string]$CompilerPath)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
if (-not (Test-Path -LiteralPath (Join-Path $taskRoot 'artifacts\CameraDock\CameraDock.exe'))) { throw 'Publish the application before building the installer.' }
if (-not $CompilerPath) { $CompilerPath = & (Join-Path $PSScriptRoot 'setup-inno.ps1') }
$taskProject = [xml](Get-Content -LiteralPath (Join-Path $taskRoot 'src\CameraDock\CameraDock.csproj') -Raw)
$taskVersion = [string]$taskProject.Project.PropertyGroup.Version
$taskFileVersion = ($taskVersion -split '-', 2)[0] + '.0'
& $CompilerPath '/Qp' ('/DAppVersion=' + $taskVersion) ('/DAppFileVersion=' + $taskFileVersion) (Join-Path $taskRoot 'installer\CameraDock.iss')
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
$taskReleaseFiles = @((Join-Path $taskRoot "artifacts\CameraDock-Setup-$taskVersion-win-x64.exe"), (Join-Path $taskRoot 'artifacts\CameraDock-win-x64.zip'))
$taskChecksums = foreach ($taskFile in $taskReleaseFiles) {
    $taskHash = (Get-FileHash -LiteralPath $taskFile -Algorithm SHA256).Hash.ToLowerInvariant()
    $taskHash + '  ' + [IO.Path]::GetFileName($taskFile)
}
[IO.File]::WriteAllLines((Join-Path $taskRoot 'artifacts\SHA256SUMS.txt'), [string[]]$taskChecksums)
