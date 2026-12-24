# Tests, publishes and packages the app. The installer ends up in artifacts\.
# Needs the .NET 10 SDK and Inno Setup 6. The first run downloads FFmpeg (about 105 MB).
# -Store also makes the Microsoft Store package, which needs the Visual Studio 2022 C++ tools and the Windows SDK.
param([switch]$SkipTests, [switch]$Store)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

function Find-Tool($name, $places) {
    $found = $places | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $found) { throw "$name was not found." }
    $found
}
function Assert-Ok($step) { if ($LASTEXITCODE -ne 0) { throw "$step failed." } }

$onPath = Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
$dotnet = Find-Tool 'The .NET SDK' (@("$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe", $onPath) |
    Where-Object { $_ -and (Test-Path $_) -and (& $_ --list-sdks) -match '^10\.' })
$iscc = Find-Tool 'Inno Setup 6' @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe")
$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version

& (Join-Path $PSScriptRoot 'tools\get-ffmpeg.ps1')
if ($Store) { & (Join-Path $PSScriptRoot 'tools\build-menu.ps1') -Dotnet $dotnet } # the tests check it

# The tests are built first, then run while the app is being published.
if (-not $SkipTests) {
    & $dotnet build tests\ContextConverter.Tests --nologo -v q; Assert-Ok 'Building the tests'
    $tests = Start-Process $dotnet 'test tests\ContextConverter.Tests --no-build --nologo' -NoNewWindow -PassThru
    $null = $tests.Handle # keeps the exit code readable
}

$publish = Join-Path $PSScriptRoot 'artifacts\publish'
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
& $dotnet publish src\ContextConverter.App -c Release -r win-x64 --self-contained -p:DebugType=none -o $publish --nologo
Assert-Ok 'Publish'
if ($tests) { $tests.WaitForExit(); if ($tests.ExitCode -ne 0) { throw 'Tests failed.' } }

# Both only read the published files, so they are made at the same time.
$setup = Start-Process $iscc "/Q /DAppVersion=$version `"/DSourceDir=$publish`" installer\ContextConverter.iss" -NoNewWindow -PassThru
$null = $setup.Handle
if ($Store) { & (Join-Path $PSScriptRoot 'tools\build-package.ps1') -Publish $publish -Version $version }
$setup.WaitForExit()
if ($setup.ExitCode -ne 0) { throw 'Installer failed.' }
Get-Item "artifacts\ContextConverter-$version-setup.exe" | ForEach-Object { "{0}  {1:N1} MB" -f $_.FullName, ($_.Length / 1MB) }
