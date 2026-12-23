# Stage 2: Video Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Re-encode videos to H.264, H.265, AV1 or VP9 from the right-click menu, using the graphics card when it works.

**Architecture:** `VideoConverter` implements the existing `IConverter`. It reads the file with ffprobe, builds an argument list in a pure function, and runs FFmpeg as a separate process. The queue learns per-converter limits, so one video runs at a time while images continue.

**Tech Stack:** Stage 1's, plus Gyan's FFmpeg 9.1 shared build (GPL 3), pinned by hash in `tools/get-ffmpeg.ps1`.

**Spec:** docs/superpowers/specs/2026-12-23-context-converter-design.md, "Video" sections.

## Global Constraints

- Stage 1's constraints still hold. Version becomes 0.2.0.
- Inputs: mp4, mov, mkv, webm, avi, wmv, m4v, mpg, ts. All four actions are always offered.
- CPU quality: x264 CRF 18; x265 CRF 20 with tag `hvc1`; SVT-AV1 CRF 28 preset 6; libvpx-vp9 CRF 30.
- Audio: MP4 copies AAC, else AAC 192k. WebM copies Opus, else Opus 160k. More than two channels gets double the rate.
- Names: `clip (H.264).mp4`, `clip (H.265).mp4`, `clip (AV1).mp4`, `clip (VP9).webm`.
- A graphics encoder is used only after a tiny test encode succeeds. If it fails on a file, that file is redone on the CPU.
- VP9 always uses the CPU. AMD AV1 is left out because its quality scale can't be checked here.

## Review Focus

- A damaged video that FFmpeg "finishes" early: the user is told the result is shorter.
- Odd pixel dimensions (853x481): converts, losing at most one pixel per side.
- 5.1 "side" audio to Opus, which libopus rejects as it stands: converts.
- Interlaced camera or TV footage: comes out without comb lines, at the same frame rate.
- The app is killed during a long encode: FFmpeg must not keep running.

## Tasks

- [ ] **1. Types and queue.** `ActionId` gains `ToH264, ToH265, ToAv1, ToVp9`. `ConversionActions` gains `VideoExtensions`, `AllExtensions`, `IsVideo(ActionId)`. `IConverter` gains `int MaxParallel => int.MaxValue`. Tests: every video type offers exactly four actions; MP4 with "To PNG" says the type doesn't fit, not "already in that format"; with a one-at-a-time converter and a free one, videos never overlap and images don't wait behind them; menus for video types.
- [ ] **2. Command building.** `MediaInfo` (from ffprobe JSON) and `static IReadOnlyList<string> VideoCommand.Build(MediaInfo info, ActionId action, string encoder, string input, string output)`. Pure tests cover audio copy or encode, subtitle mapping, 10-bit formats, HDR to H.264, deinterlacing and odd sizes.
- [ ] **3. Conversion.** `VideoConverter(FFmpegTools tools, Func<bool> useGraphicsCard, Action<string>? log)`, `MaxParallel` 1. Real encodes of 1-second generated clips: codec, size, container, rotation, HDR tags kept, subtitles, notes, damaged and truncated files, cancel leaves nothing and no process.
- [ ] **4. Graphics card.** `HardwareEncoders.FindAsync(ActionId)`, trying NVIDIA, Intel, then AMD, remembered while the app runs. Test: a broken graphics encoder falls back to the CPU. The window shows the checkbox when a video is listed and remembers it in `settings.json`.
- [ ] **5. Quality.** Compare graphics and CPU output on real-looking footage using VMAF, and adjust the graphics settings to be within 1 point of the CPU.
- [ ] **6. Package.** FFmpeg goes in the app's `ffmpeg` folder with its licence and source link. Upgrade the installed 0.1.0, convert through the real menu, and confirm killing the app ends FFmpeg.
