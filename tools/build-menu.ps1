# Builds the Store version's right-click menu component, and the stand-in app its tests start, into artifacts\menu.
# Needs the .NET 10 SDK, and the C++ tools and Windows SDK from Visual Studio 2022 or its Build Tools.
param([string]$Dotnet = 'dotnet')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = "$root\artifacts\menu"
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory "$out\obj", "$out\test" | Out-Null

& $Dotnet run --project "$root\tools\MenuTable" -c Release -- "$out\obj\MenuTable.h" "$root\store\AppxManifest.xml" "$out\AppxManifest.xml"
if ($LASTEXITCODE -ne 0) { throw 'Writing the menu table failed.' }

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$studio = if (Test-Path $vswhere) { & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath }
if (-not $studio) { throw 'The Visual Studio C++ tools were not found.' }

$options = '/nologo /std:c++20 /utf-8 /EHsc /O2 /MT /W4 /WX /external:anglebrackets /external:W0 /guard:cf'
@"
@echo off
set "PATH=%PATH%;$(Split-Path $vswhere)"
call "$studio\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
cd /d "$out\obj"
cl $options /LD /I. "$root\src\ContextConverter.Menu\menu.cpp" /Fe:..\ContextConverter.Menu.dll /link /DEF:"$root\src\ContextConverter.Menu\menu.def" /IMPLIB:menu.lib || exit /b 1
cl $options "$root\tests\MenuStandIn\main.cpp" /Fe:..\test\ContextConverter.exe /link /SUBSYSTEM:WINDOWS kernel32.lib || exit /b 1
"@ | Set-Content "$out\obj\build.cmd" -Encoding ascii
cmd /c "$out\obj\build.cmd"
if ($LASTEXITCODE -ne 0) { throw 'Building the menu component failed.' }
Copy-Item "$out\ContextConverter.Menu.dll" "$out\test"
