# Context Converter: design

Date: 2026-12-23. Status: approved. "Context Converter" is a working name taken from the project folder.

Items marked **(my call)** were filled in by Claude and not discussed. Correct any of them.

## Intent

A Windows app that adds file conversions to the Explorer right-click menu, so common conversions take two clicks and no separate program. It is for the author and for other people, who install it with a normal installer.

### Goals

1. Convert presentations between PDF, PPTX, PPT and ODP.
2. Extract the images from a presentation into a separate folder.
3. Convert images between formats.
4. Re-encode videos between popular codecs.
5. Fit images of any resolution into 16:9 over a blurred background.
6. Install and uninstall cleanly on other people's PCs, eventually with a SignPath Foundation signature.

### The rule for presentations (decided by the user)

How slides look matters more than being able to edit them. If a conversion may change how text looks, slides become pictures.

### Non-goals for version 1 (my call)

- An entry in the main Windows 11 menu. It appears under "Show more options" for now.
- Rebuilding editable slides from a PDF.
- Automatic updates, accounts, telemetry, cloud conversion.
- Trimming, cropping or resizing video. Converting slides to loose image files.
- ARM64 and 32-bit builds.

### Anti-goals: these make it a failure even if it "works"

- Overwriting or damaging an original file.
- Closing or disturbing a PowerPoint window the user has open.
- Silently producing a worse-looking result.
- Leaving half-written files after a cancel or an error.

## Constraints

- Windows 10 22H2 and Windows 11, x64.
- PowerPoint may or may not be installed. LibreOffice is an optional download of about 376 MB (version 26.8.4).
- Everything shipped must be open source, as SignPath requires. FFmpeg must not be a "nonfree" build.

## Approaches considered

| Approach | Trade-off |
|---|---|
| **A. Small installer (picked by the user)** | Uses PowerPoint if present, otherwise offers LibreOffice on first need. That first use needs internet. |
| B. All-in-one installer | Works offline at once, but adds about 376 MB for everyone and makes this project responsible for shipping LibreOffice updates. |
| C. Main Windows 11 menu from day one | One click fewer, but needs a C++ component and a trusted signature before anyone else can install it. SignPath only signs projects that are already released, so this order cannot work with it. |

A was picked because the effort goes into conversion quality, and C's menu can be added once signing works.

## What the user sees

### Menu

One "Convert" submenu, showing only what fits the file type:

```
image         Convert > To JPG | To PNG | To WebP | To AVIF | To TIFF | To BMP
                        Fit to 16:9 (blurred): original size | 1080p | 4K
presentation  Convert > To PDF | To PPTX | To PPT | To ODP | Extract images
video         Convert > To H.264 (MP4) | To H.265 (MP4) | To AV1 (MP4) | To VP9 (WebM)
```

The menu omits a file's own format for images and presentations. All four codecs always appear for video, because the menu cannot know a file's codec.

Input types (my call):

- Images: JPG, PNG, WebP, HEIC/HEIF, AVIF, TIFF, BMP, GIF. HEIC is input only.
- Presentations: PPTX, PPT, PPSX, PPS, ODP, PDF.
- Video: MP4, MOV, MKV, WebM, AVI, WMV, M4V, MPG, TS.

### Progress window

```
+- Context Converter ------------------------------+
|  clip1.mov -> H.265     [########----]  64%      |
|  clip2.mov -> H.265     waiting                  |
|  deck.pdf  -> PPTX      done                     |
|                                                  |
|  [x] Use graphics card for video                 |
|                [Open folder]  [Cancel]           |
+--------------------------------------------------+
```

- Selecting many files opens one window with one queue. New jobs join a queue that is already running.
- The window closes itself after success, unless there is a warning or error to read. (my call)
- In a mixed selection, files that do not fit the chosen action are skipped and listed.
- Errors are one plain sentence per file, with a "Details" link to a log. One failure does not stop the queue.
- The app is in English. (my call)

### Output rules

- Results go next to the original. If the name is taken, add ` (2)`, ` (3)` and so on.
- Video names include the codec: `clip (H.265).mp4`. 16:9 images are named `photo (16x9).jpg`.
- Extracted images go in `deck_images`.
- Work is written to a temporary file and moved into place only when complete.
- If the folder is read-only, the job fails with a clear message. It does not save somewhere unexpected.

## Conversion rules

### Images

- Apply the photo's rotation, and keep its metadata and colour profile where the format allows.
- Quality (my call): JPG 92, WebP 90, AVIF 80. PNG, TIFF and BMP are lossless.
- Transparency becomes white in formats without it (JPG, BMP).
- Animated GIF to WebP keeps the animation. Other targets use the first frame, with a warning.

### Fit to 16:9 with blurred background

- The whole image stays visible, centred and never cropped or stretched. The background is the same image enlarged to fill the frame, then blurred.
- "Original size" does not scale the image; it extends the canvas to the smallest even-sized 16:9 frame that holds it.
- 1080p and 4K scale the image up or down to fit 1920x1080 or 3840x2160.
- An image already in 16:9 is skipped at original size with a note, and only scaled at 1080p or 4K.
- Blur strength scales with frame size (about 2.5% of its width), so results look alike at any resolution. (my call)
- Output keeps the source format. HEIC becomes JPG, and GIF becomes PNG.

### Video

| Target | Container | Quality on CPU (my call) | Audio |
|---|---|---|---|
| H.264 | MP4 | x264, CRF 18 | copy if AAC, else AAC 192k |
| H.265 | MP4 (`hvc1` tag) | x265, CRF 20 | copy if AAC, else AAC 192k |
| AV1 | MP4 | SVT-AV1, CRF 28, preset 6 | copy if AAC, else AAC 192k |
| VP9 | WebM | libvpx, CRF 30 | copy if Opus, else Opus 160k |

- Resolution, frame rate and rotation are unchanged.
- With "Use graphics card" on (the default), test each hardware encoder with a tiny encode at first use and use it if it works. If it fails during a job, retry that file on the CPU. Hardware quality settings are chosen to look comparable to the CPU ones.
- 10-bit and HDR are kept for H.265, AV1 and VP9. For H.264, HDR is converted to normal colour, because few players handle 10-bit H.264.
- Text subtitles are kept where the container allows. Anything dropped is named in a warning.

### Presentations

"Pictures" means every slide becomes one full-slide, lossless picture, 3840 pixels on its long side, in a deck with the source's slide proportions.

| Conversion | With PowerPoint | Without PowerPoint (LibreOffice) |
|---|---|---|
| PPTX/PPT to PDF | Text stays text | Text stays text |
| PPT to PPTX | Stays editable, original photos restored | Pictures |
| PPTX to PPT | Stays editable, or pictures if photos would shrink | Pictures |
| PPTX/PPT to ODP | Pictures | Pictures |
| ODP to PDF | Text stays text | Text stays text |
| ODP to PPTX/PPT | Pictures | Pictures |
| PDF to PPTX/ODP | Pictures; pages drawn by the PDF library | Same; LibreOffice not needed either |
| PDF to PPT | Pictures; PowerPoint saves the old format | Pictures; LibreOffice saves the old format |

PPSX and PPS follow the PPTX and PPT rows. If both programs are installed, PowerPoint draws PPTX and PPT, and LibreOffice draws ODP, since each is most accurate with its own format. (my call)

- **Text in PDFs stays text** because a PDF can carry its fonts. Turning it into pictures would not improve accuracy: the same program draws the slide either way.
- **Photo quality in PDFs (measured 2026-12-24):** PowerPoint 2013 reduces photos to 200 pixels per inch and recompresses them, even at its print setting. A 4000-pixel photo came out at 2000 pixels. So on pages with photos, a lossless slide picture is laid over PowerPoint's page. The text underneath stays searchable. LibreOffice keeps photos unchanged, so its PDFs are used as they are.
- **Photo quality in PPT and PPTX (measured):** PowerPoint also reduces photos above 220 pixels per inch when it saves. PPT to PPTX puts the original photos back afterwards. PPTX to PPT cannot be repaired, so decks whose photos would shrink become pictures, following the user's rule. Picture decks use a physically larger slide, which stops PowerPoint from shrinking them.
- **Hidden slides** are left out, with a note. (my call)
- **Missing fonts:** pictures cannot fix these, since the picture shows the substitute font too. Before converting, list the deck's fonts that are neither installed nor embedded. Convert anyway, and show a warning that names them.
- **LibreOffice accuracy:** without PowerPoint, PPTX and PPT files may be drawn slightly differently. Say so once in the result.
- **File size:** lossless 4K pictures of photo-heavy slides can make a deck hundreds of megabytes. This is accepted, because quality comes first. (my call)
- **What pictures lose:** animations, links, embedded audio and video, speaker notes and searchable text. The progress window says so whenever this path is used.
- Password-protected files fail with a clear message.

### Combining images and videos (asked for by the user 2026-12-23)

"Combine into presentation" is offered for images and videos. It makes `Presentation.pptx` from the whole selection. The rest are my calls:

- One file per 16:9 slide, in the order Explorer sorts names, whole and centred. The user chose a blurred copy to fill the space around it, made like the 16:9 images; for videos it is the first frame.
- JPG, PNG and GIF go in unchanged; other images become PNG. The slide does the turning for rotated photos, because PowerPoint ignores their rotation tag.
- H.264 videos keep their picture unchanged. MP4s with AAC sound are copied as they are, others are repackaged. Rotation marks are removed and the slide turns the video, because PowerPoint 2013 ignores them. WMV stays. Everything else becomes H.264.
- Videos start when their slide appears.
- Slides are made physically larger for large images, so PowerPoint does not shrink them on a later save.
- Files that can't be read are left out and named. A selection is complete when no file has arrived for 1.5 seconds and no other copy of the app is starting.

### Extracting images

- PPTX, PPSX and ODP are zip files: copy the original image files out unchanged.
- PPT and PPS: read the original files straight from the document, because converting it would shrink them. The old format does not say plainly which slide uses which image, so these are named `image_01.jpg`.
- PDF: save embedded JPEGs unchanged, and other images as PNG.
- Name files by first use: `slide03_1.jpg`. Images used only by the theme are named `layout_1.png`. An image used several times is saved once.
- Vector pictures (EMF, WMF, SVG) are copied as they are. (my call)
- If there are no images, say so and do not create a folder.

## How it is built

C# on .NET 10 (the long-term support version), with a WPF window. Shipped self-contained, so users do not install .NET.

| Part | Job | Depends on |
|---|---|---|
| Menu registration | Add and remove Explorer entries for the current user | Registry |
| Launcher and queue | Gather files into one running instance; run, cancel and report jobs | Converters |
| Image converter | Formats, 16:9 blur | Magick.NET Q16 (Apache-2.0) |
| Video converter | Build FFmpeg commands, read progress, detect hardware | FFmpeg, run as a separate program |
| Slide engines | Export to PDF or pictures, save as PPTX/PPT: one PowerPoint, one LibreOffice, same interface | PowerPoint, LibreOffice |
| Picture-deck writer | Build PPTX and ODP from slide pictures | None |
| PDF reader | Draw pages, pull out images, lay pictures over pages | PDFtoImage/PDFium (MIT), PdfPig (Apache-2.0) |
| PPT reader | Read original images and encryption state | OpenMcdf (MPL-2.0) |
| Image extractor | Read images from decks | PDF reader, slide engines |
| Progress window | Show the queue | Launcher and queue |

Each converter takes an input path, options, a progress callback and a cancel signal, and knows nothing about the menu or window. This lets each be tested alone.

Details that matter:

- Explorer starts one process per selected file. The first becomes the owner, and the others pass their file to it and exit. Register the menu so that it still works with more than 15 files selected.
- PowerPoint shares one process with the user's own session. Open files read-only, without a window and with macros disabled. Close only what the app opened, and quit PowerPoint only if the app started it.
- Presentation jobs run one at a time, with a timeout. Video runs one at a time. Images run in parallel.
- LibreOffice runs hidden with its own profile, so it does not clash with an open copy. The profile is kept, because creating it takes about 20 seconds.
- LibreOffice offer: ask first, stating the size. Download the official installer, check it against a known hash, then run it with the normal Windows prompt. An existing LibreOffice is used as is.

### Installer

Inno Setup, installed for the current user with no administrator prompt. It states that it adds right-click entries. Uninstalling removes every menu entry and app file, and leaves LibreOffice alone. FFmpeg is bundled as a pinned, hash-checked GPL build, with its licence and a link to its source. Target size: under 200 MB.

## Open source and SignPath

SignPath Foundation's terms (https://signpath.org/terms, read 2026-12-23) shape the order of work:

- The project must **already be released**, maintained, documented and under an approved open-source licence. SignPath also wants some verifiable reputation, and may refuse. So the first release is unsigned, and Windows will probably warn people who install it.
- The publisher shown to users will be "SignPath Foundation".
- Only our own files get signed. Bundled FFmpeg may stay unsigned.
- Builds must come verifiably from the public source, so releases are built by GitHub Actions and never on the author's PC.

Licence: MIT for our code (my call). FFmpeg stays a separate program under its GPL licence.

| Prepared in the project | Done by the user |
|---|---|
| MIT licence, README describing every feature, third-party licence list | Have a GitHub account with two-factor sign-in |
| "Code signing policy" section with SignPath's required wording, team roles and privacy statement | Approve making the repository public |
| Build and release workflow, with consistent product name and version on our files | Approve publishing the first release, 0.5.0 (unsigned) |
| Signing step, switched off until approved | Apply at https://signpath.org/apply and accept its terms |
| Draft answers for the application | Add the SignPath key to GitHub's secrets, then approve each signing |

Privacy statement: the app sends nothing anywhere. Its only network use is downloading LibreOffice when the user asks for it.

If SignPath refuses, the app still ships unsigned, and nothing else in this design changes.

## Order of work

1. App skeleton, menu, queue, image conversion, 16:9 blur, and a working installer.
2. Video.
3. Presentations and image extraction, starting with the PowerPoint PDF photo-quality test.
4. Public repository, automated builds, unsigned release 0.5.0.
5. SignPath application, then the first signed release.

Each stage ends with something installable.

## How we know it works

- Automated tests for each converter on small generated files: correct format, dimensions, codec, and slide count and proportions; originals unchanged; names never collide; cancelling leaves nothing behind.
- 16:9: portrait, landscape, square, panorama, tiny, transparent and already-16:9 images.
- Presentation accuracy: draw each slide before and after conversion and compare them.
- PowerPoint: convert while the user has another deck open and unsaved, and confirm it is untouched.
- Presentations tested with PowerPoint, and with LibreOffice alone.
- Install, use and uninstall in Windows Sandbox, to prove it works on a PC with no developer tools.

## Left to the builder

Exact registry layout, how instances pass files to each other, hardware encoder settings, FFmpeg build choice (it must include x264, x265, SVT-AV1, libvpx and libopus), window styling and icon, test framework, and pinned versions.
