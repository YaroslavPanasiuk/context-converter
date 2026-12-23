using System.Xml.Linq;
using Microsoft.Win32;

namespace ContextConverter.Core.Presentations;

/// <summary>Uses LibreOffice without a window, with a profile of our own so it doesn't meet the user's open copy.</summary>
public sealed class LibreOfficeEngine(string program, string profileFolder) : ISlideEngine
{
    private const string PdfOptions = """:{"UseLosslessCompression":{"type":"boolean","value":"true"},"ReduceImageResolution":{"type":"boolean","value":"false"}}""";

    /// <summary>It gives no sign of progress, so this only catches a copy that will never finish.</summary>
    private static readonly TimeSpan StuckLimit = TimeSpan.FromMinutes(20);

    public bool IsPowerPoint => false;

    /// <summary>The installed LibreOffice, or null.</summary>
    public static string? FindProgram()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\LibreOffice\UNO\InstallPath");
        string?[] folders = [key?.GetValue(null) as string,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LibreOffice", "program")];
        return folders.OfType<string>().Select(f => Path.Combine(f, "soffice.exe")).FirstOrDefault(File.Exists);
    }

    public async Task<DeckOutput> ToPdfAsync(string input, string workFolder, IProgress<double> progress, CancellationToken ct)
    {
        var output = await ConvertAsync(input, workFolder, "pdf", "pdf:impress_pdf_Export" + PdfOptions, ct);
        return new([output], HiddenSlides(input));
    }

    public async Task<DeckOutput> ToPicturesAsync(string input, string workFolder, IProgress<double> progress, CancellationToken ct)
    {
        var pdf = await ToPdfAsync(input, workFolder, progress, ct);
        return pdf with { Files = await PdfPages.RenderAsync(pdf.Files[0], workFolder, progress, ct) };
    }

    public async Task SaveAsAsync(string input, string output, CancellationToken ct)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(output)!, "lo-" + Guid.NewGuid().ToString("N"))).FullName;
        var extension = Path.GetExtension(output).TrimStart('.');
        var made = await ConvertAsync(input, folder, extension, extension == "ppt" ? "ppt:MS PowerPoint 97" : "pptx:Impress MS PowerPoint 2007 XML", ct);
        File.Move(made, output, overwrite: true);
    }

    private async Task<string> ConvertAsync(string input, string folder, string extension, string filter, CancellationToken ct)
    {
        using var turn = await TurnAsync(ct);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(StuckLimit);
        string error;
        try
        {
            (_, error) = await Programs.RunAsync(program,
                ["-env:UserInstallation=" + new Uri(profileFolder).AbsoluteUri, "--headless", "--norestore", "--convert-to", filter, "--outdir", folder, input],
                null, limit.Token, "LibreOffice could not be started.");
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new ConversionException("LibreOffice stopped responding while converting this file.", e);
        }
        var output = Path.Combine(folder, Path.GetFileNameWithoutExtension(input) + "." + extension);
        // It reports success even when it could not read the file.
        return File.Exists(output) ? output
            : throw new ConversionException("LibreOffice couldn't open or convert this file.", new InvalidOperationException(error));
    }

    /// <summary>LibreOffice fails if a second copy uses the same profile, so copies of this app take turns.</summary>
    private async Task<FileStream> TurnAsync(CancellationToken ct)
    {
        const int inUse = unchecked((int)0x80070020);
        Directory.CreateDirectory(profileFolder);
        while (true)
        {
            try { return new FileStream(Path.Combine(profileFolder, "in-use.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None); }
            catch (IOException e) when (e.HResult == inUse) { await Task.Delay(250, ct); }
        }
    }

    private static int HiddenSlides(string input)
    {
        var extension = Path.GetExtension(input).ToLowerInvariant();
        if (extension == ".odp") return HiddenInOdp(input);
        if (extension is not (".pptx" or ".ppsx")) return 0; // PPT files would need much more reading for this one note
        using var deck = new PptxPackage(input);
        return deck.Slides.Count(s => (string?)deck.Xml(s)?.Root?.Attribute("show") is "0" or "false");
    }

    private static int HiddenInOdp(string input)
    {
        using var zip = OldPowerPointFile.OpenZip(input, "presentation");
        if (zip.GetEntry("content.xml") is not { } entry) return 0;
        using var stream = entry.Open();
        var content = XDocument.Load(stream);
        string? Value(XElement? e, string name) => e?.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value;
        var hidden = content.Descendants().Where(e => e.Name.LocalName == "drawing-page-properties" && Value(e, "visibility") == "hidden")
            .Select(e => Value(e.Parent, "name")).ToHashSet();
        return content.Descendants().Count(e => e.Name.LocalName == "page" && Value(e, "style-name") is { } style && hidden.Contains(style));
    }
}
