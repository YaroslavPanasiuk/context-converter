# Context Converter

Convert files from the right-click menu in Windows File Explorer.

**Status:** early development. Images work today. Video and presentations are planned.

## What it does

Right-click one or more images and choose **Convert**. On Windows 11, it is under "Show more options" (Shift+F10).

- **Convert** to JPG, PNG, WebP, AVIF, TIFF or BMP. It reads those formats plus HEIC and GIF.
- **Fit to 16:9 (blurred)** puts the whole image over a blurred copy of itself, at its original size, 1080p or 4K.

Results are saved next to the original. Nothing is ever overwritten.

## Install

Needs Windows 10 22H2 or Windows 11, 64-bit. There is no release yet; see "Build" below.

The installer adds the right-click entries for your account only and needs no administrator rights. Uninstall from Windows Settings to remove everything.

## Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

## Build

Install the .NET 10 SDK and Inno Setup 6, then run:

```powershell
.\build.ps1
```

The installer appears in `artifacts`.

## Licence

[MIT](LICENSE). Included software is listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
