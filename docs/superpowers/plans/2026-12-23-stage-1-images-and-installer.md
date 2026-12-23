# Stage 1: Images, Menu, Queue and Installer Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** An installable app that converts images and fits them to 16:9 from the Explorer right-click menu.

**Architecture:** A Core library holds converters, naming, the queue and menu registration, with no UI. A thin WPF app starts from Explorer, hands its file to the first running instance over a named pipe, and shows the queue. Inno Setup installs it per user and calls the app to add and remove menu entries.

**Tech Stack:** C# / .NET 10, WPF, Magick.NET Q16 x64, xUnit, Inno Setup 6.

**Spec:** docs/superpowers/specs/2026-12-23-context-converter-design.md

**Later plans:** stage 2 video, stage 3 presentations, stage 4 public release, stage 5 SignPath.

## Global Constraints

- Windows 10 22H2 and Windows 11, x64 only. Self-contained; users never install .NET.
- Never overwrite or modify an input file. Name clashes add ` (2)`, ` (3)`.
- Write to a temporary file in the destination folder, then move into place. Cancel or failure leaves nothing.
- Quality: JPG 92, WebP 90, AVIF 80.
- Inputs: jpg, jpeg, png, webp, heic, heif, avif, tif, tiff, bmp, gif. HEIC is input only.
- Errors shown to users are one plain sentence.
- No network access and no administrator prompt in this stage.
- Every binary carries product name "Context Converter" and one shared version, 0.1.0.

## Review Focus

- Two inputs with one target name (`a.png` and `a.webp` to JPG, in parallel): both results exist. (Task 1)
- A corrupt file, or a text file renamed `.jpg`: plain error, nothing left behind. (Task 2)
- Cyrillic, spaces, `&` and `%` in paths: converts normally. (Tasks 2 and 5)
- A phone photo stored sideways with a rotation tag: 16:9 fit uses the upright shape. (Task 3)
- A read-only destination: plain error, no file saved elsewhere. (Task 1)

## Files

```
Directory.Build.props                  version, product name, nullable, warnings as errors
ContextConverter.slnx
src/ContextConverter.Core/
  ConversionAction.cs                  action ids, labels, which extensions each fits
  OutputWriter.cs                      naming, temp file, move into place
  IConverter.cs                        converter interface, result and error types
  Images/ImageConverter.cs             format conversion
  Images/WidescreenFitter.cs           16:9 over blur
  JobQueue.cs                          jobs, parallelism, cancel
  Shell/MenuRegistration.cs            registry entries
  Shell/InstanceChannel.cs             first-instance check and named pipe
src/ContextConverter.App/              Program.cs, QueueWindow.xaml(.cs), QueueViewModel.cs, icon
tests/ContextConverter.Tests/
installer/ContextConverter.iss
build.ps1                              test, publish, compile installer
```

---

### Task 1: Solution, actions and safe output

**Interfaces produced:**

```csharp
enum ActionId { ToJpg, ToPng, ToWebp, ToAvif, ToTiff, ToBmp, FitOriginal, Fit1080, Fit4K }
static class ConversionActions {
    static IReadOnlyList<string> ImageExtensions { get; }          // ".jpg", ...
    static IReadOnlyList<ActionId> For(string extension);          // omits own format; empty if unsupported
    static string Label(ActionId id);                              // "To JPG", "Original size", ...
}
class ConversionException(string userMessage, Exception? inner = null) : Exception
record ConversionResult(string? OutputPath, IReadOnlyList<string> Notes, bool Skipped = false);
interface IConverter {
    bool Handles(ActionId id);
    Task<ConversionResult> ConvertAsync(string input, ActionId id, IProgress<double> progress, CancellationToken ct);
}
static class OutputWriter {
    // write receives the temp path; returns the final path
    static Task<string> WriteAsync(string input, string newName, Func<string, Task> write, CancellationToken ct);
}
```

- [ ] Write failing tests: `For(".jpeg")` has no `ToJpg`; `For(".tif")` has no `ToTiff`; `For(".heic")` has all six formats; `For(".TXT")` is empty; a taken `a.jpg` yields `a (2).jpg`; 20 parallel writes to one name yield 20 distinct files; a throwing or cancelled `write` leaves the folder as it was; a denied folder throws `ConversionException` with "Can't save to this folder. It may be read-only."
- [ ] Run `dotnet test`; expect failures. Implement. `WriteAsync` claims the final name with `File.Move(temp, final, overwrite: false)`, retrying with the next number on a clash. Run again; expect PASS.

### Task 2: Image conversion

**Produces:** `class ImageConverter : IConverter`, handling `ToJpg`..`ToBmp`.

- [ ] Write failing tests using images generated with Magick.NET: each target opens with the right format and dimensions; the input's bytes are unchanged; a transparent PNG to JPG has white where it was transparent; an orientation-6 200x100 JPG becomes an upright 100x200 PNG; an EXIF camera model survives JPG to WebP; a 3-frame GIF to WebP has 3 frames and to PNG has 1 frame and a note; a text file named `.jpg` throws `ConversionException` "This file is damaged or isn't really an image."; `Фото & 100% тест.png` converts.
- [ ] Run, see failures, implement, run; expect PASS.

### Task 3: 16:9 with blurred background

**Produces:** `class WidescreenFitter : IConverter`, handling `FitOriginal`, `Fit1080`, `Fit4K`, and `static (int W, int H) OriginalFrame(int w, int h)`.

- [ ] Write failing tests. `OriginalFrame`: 1000x1000 to 1778x1000; 1080x1920 to 3414x1920; 3000x1000 to 3000x1688; 1920x1080 unchanged. The frame is even-sized and never smaller than the image. Fits: 1080p and 4K give exactly 1920x1080 and 3840x2160 for portrait, square, panorama and 10x10 inputs; at original size the centre pixels equal the input's; the side area is neither black nor white for a mid-tone image, and is smoother than the source; an already-16:9 image at original size is `Skipped` with a note; a rotated phone photo is treated as portrait; a transparent PNG gives an opaque result; HEIC naming gives `.jpg` and GIF gives `.png`; output is named `photo (16x9).jpg`.
- [ ] Run, see failures, implement, run; expect PASS. Background: resize to cover the frame, crop centred, then blur with sigma 2.5% of frame width. Blur on a copy reduced to at most 480 px wide and scale it back up, so 4K stays fast.

### Task 4: Queue and window

**Produces:**

```csharp
enum JobState { Waiting, Running, Done, Skipped, Failed, Cancelled }
class Job { string Input; ActionId Action; JobState State; double Progress; string? Message; string? OutputPath; event Action? Changed; }
class JobQueue(IEnumerable<IConverter> converters, int parallelism) {
    Job Add(string input, ActionId action);
    void CancelAll();
    Task WhenIdleAsync();
    event Action<Job>? Added;
}
```

- [ ] Write failing tests: one failing job does not stop others; parallelism is never exceeded; `CancelAll` marks waiting and running jobs `Cancelled`; a file that does not fit the action is `Skipped` with "This file type doesn't work with this action."; an unexpected exception gives "Something went wrong with this file." and is logged; jobs can be added after the queue went idle.
- [ ] Implement, run; expect PASS. Parallelism is half the processor count, from 1 to 4. The log is `%LOCALAPPDATA%\ContextConverter\log.txt`.
- [ ] Build the window from the spec's sketch: a list with state and progress, "Open folder", "Cancel", and "Details" on failures. It closes 1.5 s after everything is `Done` with no notes. Video's checkbox arrives in stage 2.

### Task 5: Start-up and right-click menu

**Produces:**

```csharp
static class MenuRegistration {
    static void Register(RegistryKey classesRoot, string exePath);
    static void Unregister(RegistryKey classesRoot);
}
class InstanceChannel : IDisposable {
    static InstanceChannel? TryBecomeOwner(string name);            // null if another instance owns it
    static bool Send(string name, ActionId action, string path, TimeSpan timeout);
    event Action<ActionId, string>? Received;
}
```

Command line: `ContextConverter.exe --register`, `--unregister`, or `--action <ActionId> "<file>"`.

- [ ] Write failing tests against a throwaway key under `HKCU\Software\ContextConverterTests`: `.jpg` has a "Convert" submenu without "To JPG"; commands are `"<exe>" --action ToPng "%1"`; every verb has `MultiSelectModel=Player`; the 16:9 submenu has three entries; `Unregister` removes everything of ours and leaves another program's verb alone; registering twice changes nothing. Channel: 50 parallel sends all arrive, with Cyrillic paths intact.
- [ ] Implement, run; expect PASS. Entries live at `Software\Classes\SystemFileAssociations\<ext>\shell\ContextConverter`. `Program.Main` sends to a running owner before any WPF loads, and notifies Explorer after registry changes.
- [ ] Check for real: register, start 20 copies at once on 20 files, and confirm one window and 20 results. Then open the actual Explorer menu and confirm the entries.

### Task 6: Installer

- [ ] Write `installer/ContextConverter.iss`: `PrivilegesRequired=lowest`, installs to `{localappdata}\Programs\Context Converter`, states on the welcome page that it adds right-click entries, runs `--register` after install and `--unregister` before uninstall. Include the MIT licence and third-party notices.
- [ ] Write `build.ps1`: run tests, publish self-contained win-x64, compile the installer to `artifacts/`. Stop at the first failure.
- [ ] Verify: silent install, check the menu keys and convert one image using the installed copy, silent uninstall, then confirm no keys or program files remain.
