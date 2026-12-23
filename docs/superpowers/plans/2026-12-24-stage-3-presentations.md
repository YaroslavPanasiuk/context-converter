# Stage 3: Presentations Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Convert presentations between PDF, PPTX, PPT and ODP, and extract their images, without losing photo quality.

**Architecture:** `PresentationConverter` picks an engine (PowerPoint or LibreOffice) and a route (keep editable, or slide pictures) from the spec's table. Small units do the rest: `PdfPages`, `PictureDeck`, `DeckImages`, `OldPowerPointFile`, `PhotoCheck`, `FontCheck`. Work happens on a copy in a temporary folder.

**Tech Stack:** Stage 2's, plus PDFtoImage 6.1.0 (MIT), PdfPig 0.1.16 (Apache-2.0) and OpenMcdf (MPL-2.0). Not PDFsharp: it is AGPL now.

**Spec:** docs/superpowers/specs/2026-12-23-context-converter-design.md, "Presentations" and "Extracting images".

## Global Constraints

- Stage 1's constraints still hold. Version becomes 0.3.0.
- Inputs: pptx, ppt, ppsx, pps, odp, pdf. Slide pictures: lossless PNG, 3840 pixels on the long side.
- PowerPoint: read-only, no window, macros disabled. Close only our deck. Quit only if we started it and nothing else is open. Restore any setting changed.
- One presentation at a time.
- The only network use is the LibreOffice download, after the user agrees.

## Review Focus

- PowerPoint is open with unsaved work: it stays open and untouched.
- Password-protected decks: a plain message, never a hidden prompt that hangs.
- PDFs whose pages differ in size or are rotated: every page is whole and upright.
- Decks with a logo on every slide: text-only slides must not count as photo slides.
- The user declines LibreOffice: a clear message, asked once per run and not once per file.

## Tasks

- [x] **1. PDF pages and picture decks.** `PdfPages.Render(pdf, folder, progress, ct)`, `PdfPages.CoverPhotoPages(pdf, pictureFor, output)`, `PictureDeck.WritePptx` and `WriteOdp(pictures, output)`. Checked by drawing the results with LibreOffice and PowerPoint.
- [x] **2. Images.** `DeckImages.Extract(input, folder)` for PPTX, PPSX, ODP, PDF, PPT and PPS. `OutputWriter.WriteFolderAsync`. Original bytes, slide naming, duplicates once, nothing created when empty.
- [x] **3. Engines.** `ISlideEngine` with `PowerPointEngine` and `LibreOfficeEngine`: to PDF, to pictures, and save as PPT or PPTX.
- [x] **4. Routes.** `PresentationConverter` follows the spec's table, with notes for lost features, missing fonts and hidden slides.
- [x] **5. LibreOffice offer.** Ask, download with progress, check the pinned hash, run the installer.
- [x] **6. Package and check** through the real menu, as in stage 2.
