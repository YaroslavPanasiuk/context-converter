# Installs the Store package, converts real files through its right-click menu, removes it and checks that nothing is left.
# Only for GitHub's clean PC: it makes Windows trust a throwaway certificate, because Microsoft hasn't signed the package yet.
param([Parameter(Mandatory)][string]$Package)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
trap { "::error::$($_.Exception.Message -replace '\s+', ' ')"; break } # GitHub shows this on the build's page
if (-not $env:GITHUB_ACTIONS) { throw 'This check changes which certificates Windows trusts, so it runs only on GitHub.' }
$root = Split-Path $PSScriptRoot
$identity = Get-Content "$root\store\identity.json" -Raw | ConvertFrom-Json
[xml]$manifest = Get-Content "$root\artifacts\package\AppxManifest.xml"
$classId = $manifest.GetElementsByTagName('com:Class')[0].Id

function Assert($condition, $what) { if (-not $condition) { throw "FAILED: $what" }; "ok: $what" }

# Calls the menu component through Windows, as Explorer does.
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

[ComImport, Guid("a08ce4d0-fa25-44ab-b57c-c7b1c323e0b9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IExplorerCommand
{
    void GetTitle(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] out string title);
    void GetIcon(IntPtr items, out IntPtr icon);
    void GetToolTip(IntPtr items, out IntPtr tip);
    void GetCanonicalName(out Guid name);
    void GetState(IntPtr items, bool okToBeSlow, out uint state);
    void Invoke(IntPtr items, IntPtr context);
    void GetFlags(out uint flags);
    void EnumSubCommands(out IEnumExplorerCommand commands);
}

[ComImport, Guid("a88826f8-186f-4987-aade-ea0cef8fbfe8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IEnumExplorerCommand
{
    [PreserveSig] int Next(uint wanted, out IExplorerCommand command, out uint fetched);
}

public static class Menu
{
    [DllImport("ole32.dll", PreserveSig = false)]
    static extern void CoCreateInstance(ref Guid classId, IntPtr outer, uint context, ref Guid interfaceId, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr ILCreateFromPathW(string path);
    [DllImport("shell32.dll", PreserveSig = false)]
    static extern void SHCreateShellItemArrayFromIDLists(uint count, IntPtr[] ids, out IntPtr items);

    public static void Choose(string classId, string[] files, string entry)
    {
        const uint inAProcessOfItsOwn = 4;
        IntPtr items;
        SHCreateShellItemArrayFromIDLists((uint)files.Length, Array.ConvertAll(files, ILCreateFromPathW), out items);
        Guid id = new Guid(classId), wanted = typeof(IExplorerCommand).GUID;
        object instance;
        CoCreateInstance(ref id, IntPtr.Zero, inAProcessOfItsOwn, ref wanted, out instance);
        var menu = (IExplorerCommand)instance;
        uint state, fetched;
        menu.GetState(items, true, out state);
        if (state != 0) throw new Exception("The menu is hidden for " + files[0]);
        IEnumExplorerCommand entries;
        menu.EnumSubCommands(out entries);
        IExplorerCommand command;
        while (entries.Next(1, out command, out fetched) == 0)
        {
            string title;
            command.GetTitle(items, out title);
            if (title == entry) { command.Invoke(items, IntPtr.Zero); return; }
        }
        throw new Exception("The menu has no entry " + entry);
    }
}
'@

$certificate = New-SelfSignedCertificate -Type CodeSigningCert -Subject $identity.Publisher -CertStoreLocation Cert:\CurrentUser\My
$exported = "$root\artifacts\throwaway.cer"
Export-Certificate -Cert $certificate -FilePath $exported | Out-Null
Import-Certificate $exported -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
$signed = "$root\artifacts\signed-for-this-check.msix" # the original stays unsigned
Copy-Item $Package $signed
$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\signtool.exe" | Select-Object -Last 1
& $signtool.FullName sign /fd SHA256 /sha1 $certificate.Thumbprint $signed
if ($LASTEXITCODE -ne 0) { throw 'Signing failed.' }

Add-AppxPackage $signed
$installed = Get-AppxPackage $identity.Name
Assert ($installed.Status -eq 'Ok') "the package installs as version $($installed.Version)"
$dataFolder = "$env:LOCALAPPDATA\Packages\$($installed.PackageFamilyName)"

$folder = Join-Path ([IO.Path]::GetTempPath()) "Context Converter check $([Guid]::NewGuid().ToString('N')) & 100%"
New-Item -ItemType Directory $folder | Out-Null
try {
    Add-Type -AssemblyName System.Drawing
    $picture = New-Object Drawing.Bitmap 800, 600
    $picture.Save("$folder\photo.jpg", [Drawing.Imaging.ImageFormat]::Jpeg)
    $picture.Dispose()
    Push-Location $folder # percent signs in a path mean something to FFmpeg
    & "$root\artifacts\ffmpeg\ffmpeg.exe" -v error -f lavfi -i testsrc=d=1:s=640x360 -c:v libx264 -pix_fmt yuv420p clip.mp4
    Pop-Location

    function Convert($entry, $names, $expected) {
        [Menu]::Choose($classId, [string[]]@($names | ForEach-Object { "$folder\$_" }), $entry)
        $limit = (Get-Date).AddSeconds(90)
        $started = $false
        do {
            Start-Sleep -Milliseconds 100
            $running = @(Get-Process ContextConverter -ErrorAction SilentlyContinue).Count -gt 0
            $started = $started -or $running
        } while (($running -or -not $started) -and (Get-Date) -lt $limit)
        if ($running -or -not $started) {
            Get-Content "$dataFolder\LocalState\log.txt" -Tail 20 -ErrorAction SilentlyContinue
            throw "FAILED: $entry did not start or finish, or its window stayed open to show a problem."
        }
        Assert ((Test-Path -LiteralPath "$folder\$expected") -and (Get-Item -LiteralPath "$folder\$expected").Length -gt 500) "$entry makes $expected"
    }
    Convert 'To WebP' 'photo.jpg' 'photo.webp'
    Convert 'Fit to 16:9, 1080p' 'photo.jpg' 'photo (16x9).jpg'
    Convert 'To H.265 (MP4)' 'clip.mp4' 'clip (H.265).mp4'
    Convert 'Combine into presentation' ('photo.jpg', 'clip.mp4') 'Presentation.pptx'
    Assert (@(Get-ChildItem -LiteralPath $folder -Force).Count -eq 6) 'no temporary files are left'
}
finally { Remove-Item -LiteralPath $folder -Recurse -Force }

Remove-AppxPackage $installed.PackageFullName
for ($i = 0; $i -lt 40 -and (Test-Path $dataFolder); $i++) { Start-Sleep -Milliseconds 250 }
Assert (-not (Get-AppxPackage $identity.Name)) 'the package is removed'
Assert (-not (Test-Path $dataFolder)) 'its settings and log are gone'
Assert (-not (Test-Path "$env:LOCALAPPDATA\ContextConverter")) 'it wrote nothing outside its own folder'
Assert (-not (Test-Path "Registry::HKEY_CLASSES_ROOT\PackagedCom\ClassIndex\{$classId}")) 'the right-click menu is gone'
