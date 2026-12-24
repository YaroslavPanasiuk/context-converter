# Packs the published app and the menu component for the Microsoft Store. The package ends up in artifacts\.
# It isn't signed: Microsoft signs it. Run through build.ps1 -Store, which makes the parts first.
param([Parameter(Mandatory)][string]$Publish, [Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$layout = "$root\artifacts\package"
$priConfig = "$root\artifacts\priconfig.xml"
$package = "$root\artifacts\ContextConverter-$Version.msix"

$sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty DirectoryName
if (-not $sdk) { throw 'The Windows SDK was not found.' }
function Invoke-Sdk($tool, [string[]]$options) {
    $output = & "$sdk\$tool" $options
    if ($LASTEXITCODE -ne 0) { $output | Select-Object -Last 15 | Write-Host; throw "$tool failed." }
}

if (Test-Path $layout) { Remove-Item -Recurse -Force $layout }
New-Item -ItemType Directory $layout | Out-Null
Copy-Item "$root\store\Assets" $layout -Recurse

$identity = Get-Content "$root\store\identity.json" -Raw | ConvertFrom-Json
$manifest = [IO.File]::ReadAllText("$root\artifacts\menu\AppxManifest.xml").Replace('{Version}', $Version)
foreach ($field in 'Name', 'Publisher', 'PublisherDisplayName') {
    $manifest = $manifest.Replace("{$field}", [Security.SecurityElement]::Escape($identity.$field))
}
if ($manifest -match '\{\w+\}') { throw "The manifest still has the placeholder $($Matches[0])." }
[IO.File]::WriteAllText("$layout\AppxManifest.xml", $manifest)

# The index that lets Windows pick an icon by size. Made before the app is copied in, so it lists only the icons,
# and without the <packaging> part, which would split it into several files.
Invoke-Sdk makepri.exe createconfig, /cf, $priConfig, /dq, en-US, /o
[IO.File]::WriteAllText($priConfig, ([IO.File]::ReadAllText($priConfig) -replace '(?s)<packaging>.*?</packaging>'))
Invoke-Sdk makepri.exe new, /pr, $layout, /cf, $priConfig, /of, "$layout\resources.pri", /o

Copy-Item "$Publish\*" $layout -Recurse
Copy-Item "$root\artifacts\menu\ContextConverter.Menu.dll", "$root\THIRD-PARTY-NOTICES.txt" $layout
Copy-Item "$root\LICENSE" "$layout\LICENSE.txt"
Invoke-Sdk makeappx.exe pack, /o, /d, $layout, /p, $package
Get-Item $package | ForEach-Object { '{0}  {1:N1} MB' -f $_.FullName, ($_.Length / 1MB) }
