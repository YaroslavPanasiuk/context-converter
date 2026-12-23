using System.IO.Compression;
using System.Text;

namespace ContextConverter.Core.Presentations;

/// <summary>Chooses how to convert a deck. How slides look comes before being able to edit them.</summary>
/// <param name="offerLibreOffice">Asks to install LibreOffice, and does it. True if it is there afterwards.</param>
public sealed class PresentationConverter(
    ISlideEngine? powerPoint, Func<ISlideEngine?> libreOffice,
    Func<IProgress<double>, CancellationToken, Task<bool>> offerLibreOffice) : IConverter
{
    private const string PicturesNote = "Slides are pictures now: they look the same, but text can't be edited, and animations, links, sound and notes are gone.";

    public int MaxParallel => 1;

    public bool Handles(ActionId id) => ConversionActions.IsPresentation(id);

    public async Task<ConversionResult> ConvertAsync(string input, ActionId id, IProgress<double> progress, CancellationToken ct)
    {
        if (id == ActionId.ExtractImages) return await ExtractAsync(input, ct);

        var source = Path.GetExtension(input).ToLowerInvariant();
        if (source != ".pdf") OldPowerPointFile.CheckGenuine(input);
        var target = id switch
        {
            ActionId.ToPdf => ".pdf",
            ActionId.ToPptx => ".pptx",
            ActionId.ToPpt => ".ppt",
            ActionId.ToOdp => ".odp",
            _ => throw new ArgumentOutOfRangeException(nameof(id)),
        };

        var work = Directory.CreateTempSubdirectory("ContextConverter-").FullName;
        try
        {
            // A copy with a simple name: nothing appears next to the original, and no program locks it.
            var copy = Path.Combine(work, "deck" + source);
            await Task.Run(() => File.Copy(input, copy), ct);
            File.SetAttributes(copy, FileAttributes.Normal);

            var notes = new List<string>();
            var name = Path.GetFileNameWithoutExtension(input) + target;
            var output = await OutputWriter.WriteAsync(input, name, async temp =>
            {
                var made = await MakeAsync(copy, source, target, work, notes, progress, ct);
                File.Copy(made, temp, overwrite: true);
            }, ct);
            return new ConversionResult(output, notes);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task<string> MakeAsync(string input, string source, string target, string work, List<string> notes, IProgress<double> progress, CancellationToken ct)
    {
        var result = Path.Combine(work, "result" + target);

        // Slide shows are ordinary decks with a different label, so nothing needs redrawing.
        if ((source, target) is (".pps", ".ppt")) return input;
        if ((source, target) is (".ppsx", ".pptx"))
        {
            using (new PptxPackage(input)) { } // checks that it is one
            RelabelSlideShow(input);
            return input;
        }

        IReadOnlyList<string> pictures;
        ISlideEngine? engine = null;
        if (source == ".pdf")
        {
            pictures = await PdfPages.RenderAsync(input, work, progress, ct);
        }
        else
        {
            engine = await EngineAsync(source, progress, ct);
            if (Fonts.Missing(input) is { Count: > 0 } missing)
                notes.Add($"This PC doesn't have these fonts, so text may look different: {string.Join(", ", missing)}.");
            if (!engine.IsPowerPoint && source != ".odp") notes.Add("LibreOffice drew the slides, so small details may differ from PowerPoint.");

            if (target == ".pdf")
            {
                var pdf = await engine.ToPdfAsync(input, work, progress, ct);
                NoteHidden(pdf);
                return pdf.Files[0];
            }
            if (engine.IsPowerPoint && StaysEditable(input, source, target))
            {
                await engine.SaveAsAsync(input, result, ct);
                if (target == ".pptx" && await Task.Run(() => Photos.Restore(result, OldPowerPointFile.Images(input)), ct) > 0)
                    notes.Add("PowerPoint reduced the quality of some photos.");
                return result;
            }
            var drawn = await engine.ToPicturesAsync(input, work, progress, ct);
            NoteHidden(drawn);
            pictures = drawn.Files;
        }

        notes.Add(PicturesNote);
        if (target == ".odp")
        {
            await Task.Run(() => PictureDeck.WriteOdp(pictures, result), ct);
            return result;
        }
        var deck = target == ".pptx" ? result : Path.Combine(work, "pictures.pptx");
        await Task.Run(() => PictureDeck.WritePptx(pictures, deck), ct);
        if (target == ".ppt") await (engine ?? await EngineAsync(".pptx", progress, ct)).SaveAsAsync(deck, result, ct);
        return result;

        void NoteHidden(DeckOutput made)
        {
            if (made.HiddenSlides > 0) notes.Add(made.HiddenSlides == 1 ? "1 hidden slide was left out." : $"{made.HiddenSlides} hidden slides were left out.");
        }
    }

    /// <summary>PowerPoint redraws its own formats exactly. Only its habit of reducing photos on save can spoil that.</summary>
    private static bool StaysEditable(string input, string source, string target) => (source, target) switch
    {
        (".ppt" or ".pps", ".pptx") => true, // the original photos are put back afterwards
        (".pptx" or ".ppsx", ".ppt") => !Photos.WouldShrink(input),
        _ => false,
    };

    /// <summary>Each program is most accurate with its own format, so prefer it and fall back to the other.</summary>
    private async Task<ISlideEngine> EngineAsync(string source, IProgress<double> progress, CancellationToken ct)
    {
        var engine = source == ".odp" ? libreOffice() ?? powerPoint : powerPoint ?? libreOffice();
        if (engine is null && await offerLibreOffice(progress, ct)) engine = libreOffice();
        return engine ?? throw new ConversionException("This needs PowerPoint or LibreOffice, and neither is installed.");
    }

    private static async Task<ConversionResult> ExtractAsync(string input, CancellationToken ct)
    {
        ExtractedImages? found = null;
        var output = await OutputWriter.WriteFolderAsync(input, Path.GetFileNameWithoutExtension(input) + "_images",
            async folder => found = await DeckImages.ExtractAsync(input, folder, ct), ct);
        List<string> notes = [];
        if (found!.Unreadable > 0) notes.Add($"{found.Unreadable} images are stored in an unusual way and were left out.");
        if (output is null) return new(null, ["There are no images in this file.", .. notes], Skipped: true);
        return new(output, notes);
    }

    private static void RelabelSlideShow(string ppsx)
    {
        const string types = "[Content_Types].xml";
        using var zip = ZipFile.Open(ppsx, ZipArchiveMode.Update);
        var entry = zip.GetEntry(types)!;
        string text;
        using (var reader = new StreamReader(entry.Open())) text = reader.ReadToEnd();
        entry.Delete();
        using var writer = new StreamWriter(zip.CreateEntry(types).Open(), new UTF8Encoding(false));
        writer.Write(text.Replace("presentationml.slideshow.main+xml", "presentationml.presentation.main+xml", StringComparison.Ordinal));
    }
}
