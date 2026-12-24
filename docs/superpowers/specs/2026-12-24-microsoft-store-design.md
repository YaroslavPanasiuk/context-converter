# Microsoft Store version: design

Date: 2026-12-24. Status: approved. Adds to [the original design](2026-12-23-context-converter-design.md), which still applies unless this document says otherwise.

Items marked **(my call)** were filled in by Claude and not discussed. Correct any of them.

## Intent

SignPath Foundation declined the project on 2026-12-24 because it isn't well known yet, so the installer stays unsigned and Windows warns people about it. Microsoft signs Store apps for free and never shows that warning for them. A Store version gives people a way to install the app without being told it may be dangerous.

### Goals

1. Context Converter can be installed from the Microsoft Store with no warning.
2. On Windows 11, "Convert" is in the main right-click menu, not under "Show more options".
3. Every conversion gives the same result as in the installer version.
4. The installer version stays available and keeps working as it does now.

### Non-goals (my call)

- Changing the installer version's menu. The new menu needs a signed package.
- Sending new versions to the Store automatically. The user uploads them.
- ARM64 builds, translations, paid features.

### Anti-goals

- Two programs that slowly grow apart. There is one app, packaged twice.
- A menu that slows down or crashes Explorer.
- Any breach of FFmpeg's GPL licence.

## Approaches considered

| Approach | Trade-off |
|---|---|
| **1. Store version plus installer (picked by the user)** | Free, no warning in the Store, better menu, nobody loses access. Two versions to test for each release. |
| 2. Store only | One version to test, but people who can't use the Store lose the app. |
| 3. Signed installer, also listed in the Store | Least work, but EUR 49 about once a year, the old menu, and a warning on direct downloads until reputation builds. Not confirmed that the Store accepts this certificate. |

## What the user sees

### Menu

```
Windows 11, right-click photo.jpg
  Open
  Open with            >
  Convert              >  To PNG
  ...                     To WebP
  Show more options       ...
                          -----
                          Fit to 16:9, original size
                          Fit to 16:9, 1080p
                          Fit to 16:9, 4K
                          -----
                          Combine into presentation
```

- Same entries, names and order as now, chosen by file type.
- With mixed file types, the menu follows the file that was clicked, if Windows allows it. Files that don't fit the chosen action are skipped and listed, as now.
- The three 16:9 sizes are listed directly, because Windows 11 doesn't open a submenu inside this menu (tried on 2026-12-24).
- On Windows 10 the entry is in the normal right-click menu.

### Opening the app from the Start menu

Store apps appear in the Start menu, and Microsoft's reviewers will open it there. Today that shows only a message box. Both versions get a small window that says how to use the app and names the file types, with links to the project page, licences and privacy statement. (my call)

### Presentations without PowerPoint or LibreOffice

Microsoft doesn't accept apps that need administrator permission for any feature, and installing LibreOffice needs it. So the Store version says that LibreOffice is needed and offers to open its download page in the browser. After installing it, the user converts again. The installer version keeps its built-in download.

### Both versions on one PC

Both work, and "Show more options" then shows "Convert" twice. The project page advises installing only one. (my call)

### Updating and removing

The Store updates the app. Uninstalling removes the menu, settings and log. LibreOffice stays.

## Rules from Microsoft that shape this

Read on 2026-12-24.

- **Version numbers:** a Store package's version can't start with 0. So the first release with a Store version is **1.0.0**, for both versions. (my call)
- **Licence:** the App Developer Agreement (8.11, section on FOSS licences) allows open-source parts and makes the publisher responsible for their terms. If the publisher gives no licence terms, Microsoft's standard ones apply, and those conflict with the GPL. So the Store listing carries our own terms: MIT for our code, and GPL 3 for FFmpeg with a link to its source. The listing says plainly that these replace the Store's usual limits on copying and use.
- **GPL source code:** each release also carries the source archives of FFmpeg, x264 and x265 in the versions used, so it doesn't depend on other sites staying up. (my call)
- **Dependencies:** the listing's first lines must say that PPTX, PPT and ODP files need PowerPoint or LibreOffice.
- **Listing:** at least one screenshot of 1366 x 768 pixels or more, a privacy link, an age rating and a reason for the "full trust" permission that desktop apps need.

Microsoft reviews each submission, so approval isn't guaranteed.

## How it is built

| Part | Job |
|---|---|
| Menu component (new) | A small C++ library that Windows loads to build the menu. It only lists entries and starts the app; it never converts or opens files. C++ because Microsoft documents this route and it starts fastest. (my call) |
| Package (new) | Manifest, icons and the published app in one MSIX file, for x64 and Windows 10 22H2 or later |
| App (changed) | Accepts a whole selection at once, knows whether it runs from the Store, and has the new Start window |
| Build (changed) | Makes the installer and the Store package from the same published files |

Rules for the builder:

- **One list of actions.** The menu component must not keep its own copy of file types and entry names. Generate its table from `ConversionActions` during the build, and fail the build if the manifest's file types differ from it.
- **Whole selections.** Explorer gives the new menu every selected file at once. The app gets them in a way that works for 1,000 files with long names, so not on the command line. The installer version keeps its current one-process-per-file route.
- **Explorer's safety.** The component runs in a separate Windows process, not inside Explorer. Building the menu reads no files, network or settings.
- **Private folder.** Windows can redirect a Store app's files under AppData to a private place that other programs don't see. PowerPoint, LibreOffice and Notepad (for "Details") must be given the real location. Prefer the package's own data folder. Avoid the special permission that switches redirection off, because it needs Microsoft's approval.
- **Separate queues.** If both versions run, neither hands its files to the other.
- **Store identity.** The package name and publisher ID come from the user's developer account. They aren't secret and go in the repository. Until then, use placeholders.

## What only the user can do

| Step | When |
|---|---|
| Allow Developer Mode in Windows on this PC, needed to try the package before Microsoft signs it. It lets Windows install unsigned test apps, and can be switched off afterwards | Before the first test |
| Open a free Microsoft developer account: Microsoft account, government ID, selfie | Before the final package |
| Reserve the name "Context Converter", or choose another if it's taken | Same time |
| Check the publisher name that the Store will show publicly | Same time |
| Accept Microsoft's terms, answer the age rating questions, upload and submit | At the end |

## Order of work

1. **Risk test.** A rough package with a one-entry menu, to answer five questions: does the menu appear on Windows 11, does a submenu inside it work, what does it show for a mixed selection, can PowerPoint read the app's working files, and does LibreOffice run? If PowerPoint can't be made to work, stop and return to the user.
2. App changes: whole selections, real file locations, LibreOffice message, Start window.
3. Menu component and package.
4. GitHub build: make the package, install it on the clean PC, convert files, remove it.
5. Correct the project page, which still says the plan is to apply to SignPath, and add the Store version.
6. Listing text, screenshots and licence terms, ready to paste.
7. The user submits. After approval, publish 1.0.0 with a Store link.

## How we know it works

- All current tests still pass, and the installer check on GitHub still passes.
- Every menu entry on every supported file type matches the installer version's menu, checked by a test.
- From the real Windows 11 menu: one file, 45 mixed files, 1,000 files, and names with spaces, `&`, `%` and Ukrainian letters.
- Presentations: PPTX, PPT, ODP and PDF, through PowerPoint and through LibreOffice, with "Details" opening the log.
- With both versions installed, each converts its own files.
- Removing the app leaves no menu entry, settings or log.
- Microsoft's own Windows App Certification Kit passes before anything is submitted.

Not covered: Windows 10. This PC has PowerPoint, so the LibreOffice route is tested here by telling the app to ignore PowerPoint. GitHub's clean PC has neither program, so it checks images, video, combining and the LibreOffice message.

## Open risks

- PowerPoint and private files (tested first).
- Microsoft may refuse the app or ask for changes.
- The licence reading above is Claude's, not a lawyer's.
