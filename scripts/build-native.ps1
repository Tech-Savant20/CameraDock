param([switch]$ProbeInterfaces)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskVswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$taskVs = & $taskVswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $taskVs) { throw 'Install Visual Studio C++ Build Tools and the Windows SDK first.' }
$taskVc = Get-ChildItem (Join-Path $taskVs 'VC\Tools\MSVC') -Directory | Sort-Object Name -Descending | Select-Object -First 1
$taskSdkRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10'
$taskSdk = Get-ChildItem (Join-Path $taskSdkRoot 'Include') -Directory | Where-Object { $_.Name -match '^10\.' } | Sort-Object Name -Descending | Select-Object -First 1
$taskCompiler = Join-Path $taskVc.FullName 'bin\Hostx64\x64\cl.exe'
$taskOutput = Join-Path $taskRoot 'artifacts\native'
New-Item -ItemType Directory -Force -Path $taskOutput | Out-Null
$taskOldInclude = $env:INCLUDE
$taskOldLib = $env:LIB
try {
    $env:INCLUDE = @((Join-Path $taskVc.FullName 'include'), (Join-Path $taskSdk.FullName 'ucrt'), (Join-Path $taskSdk.FullName 'shared'), (Join-Path $taskSdk.FullName 'um'), (Join-Path $taskSdk.FullName 'winrt')) -join ';'
    $env:LIB = @((Join-Path $taskVc.FullName 'lib\x64'), (Join-Path $taskSdkRoot ('Lib\' + $taskSdk.Name + '\um\x64')), (Join-Path $taskSdkRoot ('Lib\' + $taskSdk.Name + '\ucrt\x64'))) -join ';'
    Push-Location $taskOutput
    try {
        $taskSources = @('Crop.cpp','Transform.cpp','Dll.cpp') | ForEach-Object { Join-Path $taskRoot ('native\' + $_) }
        & $taskCompiler /nologo /std:c++20 /EHsc /W4 /WX /O2 /MT /DWIN32_LEAN_AND_MEAN /DNOMINMAX /LD @taskSources /Fe:CameraDock.Transform.dll /link ('/DEF:' + (Join-Path $taskRoot 'native\Transform.def')) mfplat.lib mf.lib mfuuid.lib ole32.lib ksuser.lib
        if ($LASTEXITCODE -ne 0) { throw 'Native transform build failed.' }
        & $taskCompiler /nologo /std:c++20 /EHsc /W4 /WX /O2 /MT /DWIN32_LEAN_AND_MEAN /DNOMINMAX (Join-Path $taskRoot 'native\Tests.cpp') (Join-Path $taskRoot 'native\Crop.cpp') /Fe:CameraDock.NativeChecks.exe /link mfplat.lib mf.lib mfuuid.lib ole32.lib ksuser.lib
        if ($LASTEXITCODE -ne 0) { throw 'Native checks build failed.' }
        & .\CameraDock.NativeChecks.exe | Tee-Object -FilePath (Join-Path $taskOutput 'checks.txt')
        if ($LASTEXITCODE -ne 0) { throw 'Native checks failed.' }
        if ($ProbeInterfaces) {
            & $taskCompiler /nologo /std:c++20 /EHsc /W4 /WX /O2 /MT /DWIN32_LEAN_AND_MEAN /DNOMINMAX (Join-Path $taskRoot 'native\InterfaceProbe.cpp') /Fe:CameraDock.InterfaceProbe.exe /link mfplat.lib mf.lib mfuuid.lib ole32.lib ksuser.lib
            if ($LASTEXITCODE -ne 0) { throw 'Interface probe build failed.' }
            & .\CameraDock.InterfaceProbe.exe | Tee-Object -FilePath (Join-Path $taskOutput 'oem-interfaces.txt')
        }
    } finally { Pop-Location }
} finally { $env:INCLUDE=$taskOldInclude; $env:LIB=$taskOldLib }
