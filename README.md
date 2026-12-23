# Context Converter

Convert files from the right-click menu in Windows File Explorer.

**Status:** early development. Images, videos and presentations all work.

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

Needs Windows 10 22H2 or Windows 11, 64-bit. There is no release yet; see "Build" below.

The installer adds the right-click entries for your account only and needs no administrator rights. Uninstall from Windows Settings to remove everything.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

## Build

Install the .NET 10 SDK and Inno Setup 6, then run the script below. The first run downloads FFmpeg.

```powershell
.\build.ps1
```

The installer appears in `artifacts`.

## Licence

[MIT](LICENSE). The bundled FFmpeg is a separate program under the GPL 3. Included software is listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
