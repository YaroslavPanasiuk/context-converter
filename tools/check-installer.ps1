# Installs the app, converts real files with it, uninstalls it and checks that nothing is left.
# Meant for a clean PC. It stops if the app is already installed, because it would remove that copy.
# -Exe checks only the conversions, with an app that is already there.
param([string]$Setup, [string]$Exe)
$ErrorActionPreference = 'Stop'
$app = "$env:LOCALAPPDATA\Programs\Context Converter"
$types = 'HKCU:\Software\Classes\SystemFileAssociations'
$menu = "$types\.jpg\shell\ContextConverter"

function Assert($condition, $what) { if (-not $condition) { throw "FAILED: $what" }; "ok: $what" }

if ($Setup) {
    if (Test-Path $app) { throw 'Context Converter is already installed on this PC, so this check will not run.' }
    $run = Start-Process $Setup '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
    Assert ($run.ExitCode -eq 0) 'the installer succeeds'
    Assert (Test-Path $menu) 'the right-click menu is there'
    $Exe = "$app\ContextConverter.exe"
}

$folder = Join-Path ([IO.Path]::GetTempPath()) "Context Converter check $([Guid]::NewGuid().ToString('N')) & 100%"
New-Item -ItemType Directory $folder | Out-Null
try {
    Add-Type -AssemblyName System.Drawing
    $picture = New-Object Drawing.Bitmap 800, 600
    $picture.Save("$folder\photo.jpg", [Drawing.Imaging.ImageFormat]::Jpeg)
    $picture.Dispose()
    Push-Location $folder # percent signs in a path mean something to FFmpeg
    & (Join-Path (Split-Path $Exe) 'ffmpeg\ffmpeg.exe') -v error -f lavfi -i testsrc=d=1:s=640x360 -c:v libx264 -pix_fmt yuv420p clip.mp4
    Pop-Location

    function Convert($action, $names, $expected) {
        $copies = foreach ($name in $names) { Start-Process $Exe "--action $action `"$folder\$name`"" -PassThru }
        $limit = (Get-Date).AddSeconds(90)
        foreach ($copy in $copies) {
            if (-not $copy.WaitForExit([Math]::Max(1, ($limit - (Get-Date)).TotalMilliseconds))) {
                $copy.Kill()
                Get-Content "$env:LOCALAPPDATA\ContextConverter\log.txt" -Tail 20 -ErrorAction SilentlyContinue
                throw "FAILED: $action did not finish, or its window stayed open to show a problem."
            }
        }
        Assert ((Test-Path -LiteralPath "$folder\$expected") -and (Get-Item -LiteralPath "$folder\$expected").Length -gt 500) "$action makes $expected"
    }
    Convert ToWebp 'photo.jpg' 'photo.webp'
    Convert Fit1080 'photo.jpg' 'photo (16x9).jpg'
    Convert ToH265 'clip.mp4' 'clip (H.265).mp4'
    Convert Combine 'photo.jpg', 'clip.mp4' 'Presentation.pptx'
    Assert (@(Get-ChildItem -LiteralPath $folder -Force).Count -eq 6) 'no temporary files are left'
}
finally { Remove-Item -LiteralPath $folder -Recurse -Force }

if ($Setup) {
    $run = Start-Process "$app\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
    Assert ($run.ExitCode -eq 0) 'the uninstaller succeeds'
    for ($i = 0; $i -lt 40 -and (Test-Path $app); $i++) { Start-Sleep -Milliseconds 250 } # it removes itself last
    Assert (-not (Test-Path $app)) 'the app folder is gone'
    Assert (-not (Test-Path "$env:LOCALAPPDATA\ContextConverter")) 'the settings and log are gone'
    Assert (@(Get-ChildItem $types -Recurse -ErrorAction SilentlyContinue | Where-Object PSChildName -eq 'ContextConverter').Count -eq 0) 'the right-click menu is gone'
}
