using PDFtoImage;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Writer;

namespace ContextConverter.Core.Presentations;

/// <summary>Draws PDF pages, and improves the photos in PDFs that PowerPoint makes.</summary>
public static class PdfPages
{
    public const int LongSide = 3840;

    /// <summary>Images smaller than this share of the page are logos and icons, not photos.</summary>
    private const double PhotoShare = 0.05;

    /// <summary>Draws every page as a lossless picture. Returns the pictures' paths in page order.</summary>
    public static Task<IReadOnlyList<string>> RenderAsync(string pdf, string folder, IProgress<double> progress, CancellationToken ct) =>
        Task.Run<IReadOnlyList<string>>(() => Reading(() =>
        {
            var bytes = File.ReadAllBytes(pdf);
            var sizes = Conversion.GetPageSizes(bytes);
            var pictures = new List<string>();
            for (var i = 0; i < sizes.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var scale = LongSide / Math.Max(sizes[i].Width, sizes[i].Height);
                var options = new RenderOptions
                {
                    Width = Math.Max(1, (int)Math.Round(sizes[i].Width * scale)),
                    Height = Math.Max(1, (int)Math.Round(sizes[i].Height * scale)),
                    WithAnnotations = true,
                    WithFormFill = true,
                };
                var picture = Path.Combine(folder, $"page{i + 1:0000}.png");
                using (var stream = File.Create(picture)) Conversion.SavePng(stream, bytes, i, options: options);
                pictures.Add(picture);
                progress.Report((i + 1.0) / sizes.Count);
            }
            return pictures;
        }), ct);

    /// <summary>
    /// Lays a better picture over each page that has a photo. The page's own text stays underneath, so it can still
    /// be searched and copied. Pages without photos are untouched.
    /// </summary>
    /// <param name="pictureFor">Gives the path of a PNG of the whole page, by page number from 1.</param>
    public static async Task CoverPhotoPagesAsync(string pdf, string output, Func<int, CancellationToken, Task<string>> pictureFor,
        IProgress<double> progress, CancellationToken ct)
    {
        var photoPages = PhotoPages(pdf);
        if (photoPages.Count == 0)
        {
            File.Copy(pdf, output, overwrite: true);
            return;
        }

        using var document = PdfDocument.Open(pdf);
        using var builder = new PdfDocumentBuilder();
        for (var number = 1; number <= document.NumberOfPages; number++)
        {
            ct.ThrowIfCancellationRequested();
            var page = builder.AddPage(document, number);
            if (photoPages.Contains(number))
            {
                var picture = await File.ReadAllBytesAsync(await pictureFor(number, ct), ct);
                var size = document.GetPage(number);
                page.NewContentStreamAfter();
                page.AddPng(picture, new PdfRectangle(0, 0, size.Width, size.Height));
            }
            progress.Report((double)number / document.NumberOfPages);
        }
        await File.WriteAllBytesAsync(output, builder.Build(), ct);
    }

    /// <summary>The numbers, from 1, of pages with an image large enough to be a photo.</summary>
    public static IReadOnlySet<int> PhotoPages(string pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return document.GetPages().Where(HasPhoto).Select(p => p.Number).ToHashSet();
    }

    private static bool HasPhoto(UglyToad.PdfPig.Content.Page page) =>
        page.GetImages().Any(i => Math.Abs(i.BoundingBox.Width * i.BoundingBox.Height) >= page.Width * page.Height * PhotoShare);

    /// <summary>Turns the libraries' errors into ones a person can use.</summary>
    internal static T Reading<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception e) when (e is not (ConversionException or OperationCanceledException or IOException or UnauthorizedAccessException or OutOfMemoryException))
        {
            throw e.GetType().Name.Contains("Password") || e.GetType().Name.Contains("Encrypted")
                ? new ConversionException("This PDF is protected with a password.", e)
                : new ConversionException("This file is damaged or isn't really a PDF.", e);
        }
    }
}
