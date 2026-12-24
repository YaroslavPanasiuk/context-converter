# Context Converter

Convert files from the right-click menu in Windows File Explorer.

[**Download the latest version**](https://github.com/YaroslavPanasiuk/context-converter/releases/latest) (Windows 10 22H2 or Windows 11, 64-bit)

![The Context Converter window converting images, a video and a presentation](docs/images/window.png)

## What it does

Right-click one or more files and choose **Convert**. On Windows 11, it is under "Show more options" (Shift+F10).

**Images**

- **Convert** to JPG, PNG, WebP, AVIF, TIFF or BMP. It reads those formats plus HEIC and GIF.
- **Fit to 16:9 (blurred)** puts the whole image over a blurred copy of itself, at its original size, 1080p or 4K.

**Videos**

- **Re-encode** MP4, MOV, MKV, WebM, AVI, WMV, M4V, MPG and TS files to H.264, H.265 or AV1 (MP4), or VP9 (WebM).
- Size and frame rate stay the same. HDR is kept, except in H.264, where it becomes normal colour.
- A graphics card is used when it can be. For NVIDIA, that needs driver 610 or newer. You can turn this off in the window.

**Presentations**

- **Convert** between PPTX, PPT, ODP and PDF. It also reads PPSX and PPS.
- **Extract images** into a folder next to the presentation, at their original quality.
- How slides look comes first. When a conversion might change that, each slide becomes a picture, and the window says so.
- Uses PowerPoint if you have it. If not, it offers to download LibreOffice, which is free.

**Images and videos together**

- **Combine into presentation** puts everything you selected into one PPTX, one file per slide, in name order.
- Images and videos are shown whole, with a blurred copy filling any space around them. Videos start when their slide appears.
- JPG, PNG and GIF images and H.264 videos go in without losing quality. Other videos are converted to H.264 so that PowerPoint can play them.

Results are saved next to the original. Nothing is ever overwritten.

## Install

1. Download `ContextConverter-…-setup.exe` from the [latest release](https://github.com/YaroslavPanasiuk/context-converter/releases/latest) and run it.
2. The installer isn't signed yet, so Windows may show "Windows protected your PC". Choose **More info**, then **Run anyway**. To check your download first, compare its SHA-256 with `SHA256SUMS.txt` on the release page:

   ```powershell
   Get-FileHash .\ContextConverter-*-setup.exe
   ```

The installer adds the right-click entries for your account only and needs no administrator rights.

To remove everything, uninstall Context Converter in Windows Settings. LibreOffice, if you installed it, stays.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

Your files never leave your PC. The app uses the internet only to download LibreOffice from The Document Foundation, and only after you agree. It collects nothing: no statistics, no accounts, no ads. Its settings and a log of failed conversions stay on your PC, and uninstalling removes them.

## Code signing policy

The installer isn't signed. Certificates cost money, and the free ones for open-source projects are for better-known projects than this one is so far. A version for the Microsoft Store, which Microsoft signs, is being prepared. The installer will stay available.

- Releases are built by GitHub Actions from the source code in this repository, never on a personal PC.
- Committer, reviewer and approver: [YaroslavPanasiuk](https://github.com/YaroslavPanasiuk)
- Changes proposed by other people are reviewed before they are merged. Every release is approved by hand.
- Privacy: see [Privacy](#privacy) above.

## Problems and ideas

Please [open an issue](https://github.com/YaroslavPanasiuk/context-converter/issues). If a conversion failed, the **Details** button opens a log that helps. It contains file names, so look through it before you share it.

## Build

Install the .NET 10 SDK and Inno Setup 6, then run the script below. The first run downloads FFmpeg.

```powershell
.\build.ps1
```

The installer appears in `artifacts`. `.\build.ps1 -Store` also makes the Microsoft Store package. That needs the C++ tools and Windows SDK from Visual Studio 2022 or its Build Tools.

Tests that need PowerPoint or LibreOffice are skipped if those aren't installed.

To make a release, change the version in `Directory.Build.props`, add notes in `docs/releases`, then push a tag such as `v0.5.0`. GitHub builds and tests it, and prepares a draft release to publish by hand.

## Licence

[MIT](LICENSE). The bundled FFmpeg is a separate program under the GPL 3, and releases from 1.0.0 on come with its source code. Included software is listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
