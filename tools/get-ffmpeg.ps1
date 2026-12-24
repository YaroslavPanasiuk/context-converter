# Downloads the pinned FFmpeg build into artifacts\ffmpeg, checking it against a known hash.
# To update: change the version, and take the hash from the winget manifest for Gyan.FFmpeg.Shared.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # the progress bar makes downloads many times slower
$version = '9.1'
$sha256 = 'd010a19b78d5eae62dca8d4c7f195acd56dae8ed6fb85f72821edd9437da2898'
$url = "https://github.com/GyanD/codexffmpeg/releases/download/$version/ffmpeg-$version-full_build-shared.zip"

$artifacts = Join-Path (Split-Path $PSScriptRoot) 'artifacts'
$target = Join-Path $artifacts 'ffmpeg'
$stamp = Join-Path $target 'version.txt'
if ((Test-Path $stamp) -and (Get-Content $stamp) -eq $sha256 -and (Test-Path "$target\README.txt")) { "FFmpeg $version is already here."; return }

New-Item -ItemType Directory -Force $artifacts | Out-Null
$zip = Join-Path $artifacts "ffmpeg-$version.zip"
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
Invoke-WebRequest -UseBasicParsing $url -OutFile $zip
$actual = (Get-FileHash $zip -Algorithm SHA256).Hash
if ($actual -ne $sha256) { throw "The FFmpeg download does not match its known hash. Got $actual." }

$unpacked = Join-Path $artifacts "ffmpeg-$version-unpacked"
Expand-Archive $zip $unpacked -Force
$root = Get-ChildItem $unpacked -Directory | Select-Object -First 1
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item "$($root.FullName)\bin\*" $target -Include ffmpeg.exe, ffprobe.exe, *.dll
Copy-Item "$($root.FullName)\LICENSE*" (Join-Path $target 'LICENSE.txt')
Copy-Item "$($root.FullName)\README.txt" $target # lists the exact version of every library in this build
Set-Content $stamp $sha256
"FFmpeg $version is ready in $target."
