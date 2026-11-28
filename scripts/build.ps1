param([switch]$Publish, [switch]$Installer)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskDotnet = Join-Path $taskRoot '.tools\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) { $taskDotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.tools\cli'
$env:DOTNET_NOLOGO = '1'
Push-Location $taskRoot
try {
    & $taskDotnet run --project tests/CameraDock.Checks -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Camera control checks failed.' }
    & $taskDotnet run --project tests/CameraDock.UiChecks -c Release -p:Platform=x64
    if ($LASTEXITCODE -ne 0) { throw 'UI checks failed.' }
    & $taskDotnet build src/CameraDock/CameraDock.csproj -c Release -p:Platform=x64
    if ($LASTEXITCODE -ne 0) { throw 'App build failed.' }
    if ($Publish -or $Installer) {
        & $taskDotnet publish src/CameraDock/CameraDock.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o artifacts/CameraDock
        if ($LASTEXITCODE -ne 0) { throw 'App publish failed.' }
        Copy-Item -LiteralPath (Join-Path $taskRoot 'scripts\install.ps1') -Destination (Join-Path $taskRoot 'artifacts\CameraDock\install.ps1')
        Copy-Item -LiteralPath (Join-Path $taskRoot 'README.md') -Destination (Join-Path $taskRoot 'artifacts\CameraDock\README.md')
        $taskReleaseFiles = @('CameraDock.exe','install.ps1','README.md') | ForEach-Object { Join-Path $taskRoot ('artifacts\CameraDock\' + $_) }
        Compress-Archive -LiteralPath $taskReleaseFiles -DestinationPath (Join-Path $taskRoot 'artifacts\CameraDock-win-x64.zip') -Force
    }
    if ($Installer) { & (Join-Path $PSScriptRoot 'package-installer.ps1') }
} finally { Pop-Location }
