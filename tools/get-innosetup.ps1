# Installs the pinned Inno Setup for the current user, checking it against a known hash. Used by the GitHub build.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$version = '6.7.3'
$sha256 = '9c73c3bae7ed48d44112a0f48e66742c00090bdb5bef71d9d3c056c66e97b732'
$url = "https://github.com/jrsoftware/issrc/releases/download/is-$($version.Replace('.', '_'))/innosetup-$version.exe"

$artifacts = Join-Path (Split-Path $PSScriptRoot) 'artifacts'
New-Item -ItemType Directory -Force $artifacts | Out-Null
$setup = Join-Path $artifacts "innosetup-$version.exe"
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
Invoke-WebRequest -UseBasicParsing $url -OutFile $setup
$actual = (Get-FileHash $setup -Algorithm SHA256).Hash
if ($actual -ne $sha256) { throw "The Inno Setup download does not match its known hash. Got $actual." }

$run = Start-Process $setup '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER' -Wait -PassThru
if ($run.ExitCode -ne 0) { throw "Installing Inno Setup failed with code $($run.ExitCode)." }
"Inno Setup $version is ready."
