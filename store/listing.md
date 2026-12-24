# Microsoft Store listing

Text to paste into Partner Center. The limits and rules were read on Microsoft's pages on 2026-12-24.

## Before the package is final

1. Done 2026-12-24: the account and the name **Context Converter** exist. The product has to be the type **MSIX or PWA app**. "EXE or MSI app" takes only signed installers.
2. Done: `store/identity.json` holds the values from the product's *Product identity* page. They must match exactly, or the upload is refused.
3. The version in `Directory.Build.props` is 1.0.0. Raise it for every later upload. The Store doesn't accept versions that start with 0.
4. Let GitHub build it, and upload the `.msix` file from that build.
5. When submitting, choose to publish by hand after certification. Publish the same version's GitHub release first, because the licence terms below point there for FFmpeg's source code.

## Properties

| Field | Value |
|---|---|
| Category | Utilities + tools, subcategory File managers |
| Accesses, collects or transmits personal information | Answer the form as it applies. A privacy policy is required either way for this kind of app |
| Privacy policy | https://github.com/YaroslavPanasiuk/context-converter#privacy |
| Website | https://github.com/YaroslavPanasiuk/context-converter |
| Support contact | https://github.com/YaroslavPanasiuk/context-converter/issues |
| Can be installed to other drives | Yes |
| Data in automatic OneDrive backups | No. It holds only settings and a log |
| Tested to meet accessibility guidelines | No. This hasn't been tested |
| Price | Free |

## Description

The first paragraph has to name the other software that some features need (policy 10.2.4). Links aren't allowed here.

> Converting PPTX, PPT and ODP presentations needs Microsoft PowerPoint or the free LibreOffice, which are not included. Everything else works without them.
>
> Context Converter adds "Convert" to the right-click menu in File Explorer. Select one or more files, choose what you want, and the result is saved next to the original.
>
> IMAGES
> Convert JPG, PNG, WebP, HEIC, AVIF, TIFF, BMP and GIF files to JPG, PNG, WebP, AVIF, TIFF or BMP. Or fit any image to 16:9 over a blurred copy of itself, at its original size, 1080p or 4K.
>
> VIDEOS
> Re-encode MP4, MOV, MKV, WebM, AVI, WMV, M4V, MPG and TS files to H.264, H.265, AV1 or VP9. A graphics card is used when it can be.
>
> PRESENTATIONS
> Convert between PPTX, PPT, ODP and PDF, or extract all images from a presentation. How slides look comes first: when a conversion might change that, slides become pictures, and the app tells you.
>
> IMAGES AND VIDEOS TOGETHER
> Combine everything you selected into one PowerPoint presentation, one file per slide.
>
> Your files never leave your PC, and nothing is ever overwritten. There are no ads, accounts or statistics. The app is free and open source.

## Short description

> Convert images, videos and presentations from the right-click menu in File Explorer. Fit images to 16:9, or combine images and videos into one presentation. Free, open source, and your files stay on your PC.

## Product features

- Convert images to JPG, PNG, WebP, AVIF, TIFF or BMP
- Fit images to 16:9 over a blurred background
- Re-encode videos to H.264, H.265, AV1 or VP9
- Convert between PPTX, PPT, ODP and PDF
- Extract the images from a presentation
- Combine images and videos into one presentation
- Convert many files at once
- Works on your PC, without uploading anything

## Search terms

At most seven, and no names of other products.

1. convert image
2. video converter
3. heic to jpg
4. presentation to pdf
5. right-click menu
6. blurred background
7. extract images

## Licence terms

If this is left empty, Microsoft's standard terms apply, and those conflict with the GPL.

> These terms replace the Standard Application License Terms.
>
> Context Converter is copyright (c) 2026 Context Converter contributors and is licensed under the MIT License: https://github.com/YaroslavPanasiuk/context-converter/blob/main/LICENSE
>
> The app includes FFmpeg as a separate program, licensed under the GNU General Public License, version 3: https://www.gnu.org/licenses/gpl-3.0.html. Its source code is available at no charge at https://github.com/YaroslavPanasiuk/context-converter/releases
>
> Licences of all other included software: https://github.com/YaroslavPanasiuk/context-converter/blob/main/THIRD-PARTY-NOTICES.txt
>
> Nothing in the Store's terms limits the rights these licences give you, including the right to copy, change and share the software, and to use it on any number of devices.

## Why the app needs runFullTrust

> Context Converter is a desktop app (WPF, .NET) that converts files the user selects in File Explorer. It needs full trust to:
> 1. provide the right-click menu entry through a packaged COM class (IExplorerCommand) that runs in a surrogate process;
> 2. read the selected files and save the results next to them, in whichever folder they are;
> 3. start the included FFmpeg program for video;
> 4. use the user's installed PowerPoint (through COM automation) or LibreOffice to convert presentations.
> It doesn't ask for administrator rights, install drivers or services, or run in the background. It uses no network connection of its own.

## Notes for certification

> The app is used from File Explorer. Right-click any JPG, PNG or MP4 file and choose Convert, then for example "To WebP". A small window shows progress and closes by itself, and the result appears next to the original. Opening the app from the Start menu shows a short guide.
> No account is needed. Images, videos and "Combine into presentation" need no other software. Converting PPTX, PPT or ODP files needs PowerPoint or LibreOffice. If neither is installed, the app says so and offers to open LibreOffice's download page in the browser. It doesn't download or install anything itself.
> If Convert is missing from the menu right after installation, sign out and in again. Explorer sometimes needs that to notice a new menu.

## Images

- `store/images/tile-300.png`: app tile icon, 300 x 300.
- Screenshots, in this order, all 1366 x 768:
  1. `store/images/1-menu.png`: "Right-click your files and choose Convert"
  2. `store/images/2-progress.png`: "Convert several files at once"
  3. `store/images/3-widescreen.png`: "Fit any photo to 16:9 with a blurred background"
  4. `store/images/4-start.png`: "Images, videos and presentations"
