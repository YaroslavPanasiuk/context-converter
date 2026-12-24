# Microsoft Store version: plan

**Goal:** the same app, also packaged for the Microsoft Store, with "Convert" in the main Windows 11 menu.

**Spec:** [2026-12-24-microsoft-store-design.md](../specs/2026-12-24-microsoft-store-design.md). Work test-first where there is behaviour to test, and commit after each task.

**Limits that apply to every task**

- One list of actions: `ConversionActions`. Nothing else may hold a copy written by hand.
- The installer version behaves exactly as before.
- Package version is the app version plus `.0`, x64 only, Windows 10.0.19045 or later.
- Only the `runFullTrust` permission. If a task seems to need `unvirtualizedResources`, stop and ask the user.
- Nothing is uploaded, tagged or submitted without the user's yes.

## Tasks

- [x] **0. Risk test** (throwaway, outside the repository). A rough package around the published 0.5.0 app. Answers: menu in the main Windows 11 menu, submenu inside it, mixed selection, PowerPoint reading working files, LibreOffice running. `Invoke-CommandInDesktopPackage` runs the existing PowerPoint and LibreOffice tests as if they were the Store app. Tasks 2 and 5 depend on the answers.
  - Answered 2026-12-24: all 7 PowerPoint and 5 LibreOffice tests pass with the package's identity. Files in `%TEMP%` are visible to other programs; new folders directly under `%LOCALAPPDATA%` are not; the package's `LocalState` is.
  - Answered by the user on Windows 11: the menu appears in the main right-click menu, also for a mixed selection. A submenu inside it doesn't open, so the three 16:9 sizes are listed directly.
- [x] **1. Whole selections.**
  - `JobQueue.Add(IReadOnlyList<string> inputs, ActionId action)`: for `Combine`, one job that starts without the settling wait; otherwise one job per file, in order.
  - `InstanceChannel.Send(string name, ActionId action, IReadOnlyList<string> paths, TimeSpan timeout)`: a count, then the paths.
  - `Program`: `--action <ActionId> --files-from-input` reads UTF-8 paths, each ended by a zero byte, from standard input. The old form stays.
  - Tests: 1,000 paths of 250 characters with Ukrainian letters arrive complete and in order; a combined job gets all its files at once; input that ends early or is empty converts nothing and doesn't crash.
- [x] **2. Real locations.** `AppFolders` in Core: `IsPackaged` and `Data`. For a packaged app, `Data` is `LocalState` in its folder under `%LOCALAPPDATA%\Packages`; otherwise as today. `Log`, `Settings` and the LibreOffice profile use it. Temporary folders stay as they are. The queue's name gets `-Store` when packaged, and `OtherCopiesAreStarting` counts only copies running from the same folder.
- [x] **3. LibreOffice message.** When packaged, `LibreOfficeOffer` says that LibreOffice is needed and offers to open `https://www.libreoffice.org/download/` in the browser. The file then fails with "Install LibreOffice, then convert this file again."
- [x] **4. Start window.** Replaces `ShowHelp`: how to use the app (wording differs between the two versions and Windows 10 and 11), the file types, the version, and links to the project page, licences and privacy statement. Closes with Escape. Check it in light and dark, and at 200% scaling. (200% is still to do, in task 10.)
- [x] **5. Menu component.** `src/ContextConverter.Menu`, C++, one class implementing `IExplorerCommand`, built with the static runtime. `tools/MenuTable`, a small .NET program, writes its table and the manifest's file types from `ConversionActions`. `Invoke` starts the app and writes the selection to its standard input.
  - Tests load the built library through COM and compare its entries, order and separators with `ConversionActions` for every file type. Also: an unsupported type hides the menu, an empty selection doesn't crash, and building the menu takes under 20 ms.
- [x] **6. Package.** `store/AppxManifest.xml` as a template, icons drawn from `app.ico`'s artwork, and `build.ps1 -Store`, which makes `artifacts/ContextConverter-<version>.msix` from the same published files as the installer. Identity comes from `store/identity.json`, with placeholders until the user has an account.
  - Checked 2026-12-24 with the package installed on this PC: the menu through Windows' own process, and image, 16:9, video, combine, PDF to PPTX and PPTX to PDF conversions. The log goes to the package's folder, and nothing is left after removal. The user then tried the real menu in Explorer on Windows 11, and it works.
  - Found on the way: a file could be sent to a PowerPoint that was still closing, and wait five minutes. Fixed for both versions.
- [x] **7. GitHub build.** Make the package, install it on the clean PC, convert a photo and a video and combine them, remove it, and check that nothing is left. The package is attached to the build but not to the public release, because it can't be installed without Microsoft's signature.
  - Passed on GitHub 2026-12-24, with Microsoft's certification kit: overall PASS. Its optional "Blocked executables" check lists the parts that can start other programs, which the app needs for FFmpeg and LibreOffice.
- [x] **8. Licence duties.** `tools/get-sources.ps1` fetches the FFmpeg, x264 and x265 sources in the versions the bundled build names, checked by hash, and the release job attaches them.
  - The bundled x265 comes from the fork `jpsdr/x265`, not the original. The app now also carries FFmpeg's README, which lists the exact version of every other library.
- [x] **9. Project page and listing.** Correct the signing section. Write `store/listing.md`: description that starts with the PowerPoint/LibreOffice requirement, licence terms, privacy link, the reason for full trust, and screenshots of at least 1366 x 768.
  - Screenshots taken on Windows 11 with drawn sample pictures. They showed that the progress window could open behind Explorer; it now comes to the front once when it opens and when files are added.
- [ ] **10. Full check** on this PC: everything under "How we know it works" in the spec, including the App Certification Kit. Then version 1.0.0, and hand over to the user.
  - Done for 1.0.0: all 189 tests, the package installed and removed, 45 mixed files and 1,000 files through the menu, and both versions converting at the same time.
  - Left: the certification kit on the 1.0.0 build on GitHub, then the final package with the identity values from Partner Center.

## Most likely to go wrong for real people

1. Both versions installed: each must convert its own files (task 2).
2. Selecting hundreds of files (tasks 1 and 5).
3. Files on network drives, OneDrive or a phone: `Invoke` gets items without a normal path. Skip them, and say so (task 5).
4. An update from the Store while files are converting (task 10).
5. PowerPoint already open with the user's own deck (task 0, then task 10).
