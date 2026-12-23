using ImageMagick;

namespace ContextConverter.Core.Images;

/// <summary>Converts between image formats.</summary>
public sealed class ImageConverter : IConverter
{
    public bool Handles(ActionId id) => Target(id) is not null;

    public Task<ConversionResult> ConvertAsync(string input, ActionId id, IProgress<double> progress, CancellationToken ct) =>
        Task.Run(async () =>
        {
            var (format, extension) = Target(id) ?? throw new ArgumentOutOfRangeException(nameof(id));
            using var frames = ImageFile.Read(input);
            progress.Report(0.5);
            ct.ThrowIfCancellationRequested();

            var name = Path.GetFileNameWithoutExtension(input) + extension;
            var animate = format == MagickFormat.WebP && frames.Count > 1
                && Path.GetExtension(input).Equals(".gif", StringComparison.OrdinalIgnoreCase);
            if (animate) frames.Coalesce();
            foreach (var frame in animate ? frames : frames.Take(1)) ImageFile.Prepare(frame, format);

            var output = await ImageFile.SaveAsync(input, name, stream =>
            {
                if (animate) frames.Write(stream, format);
                else frames[0].Write(stream);
            }, ct);
            progress.Report(1);
            return new ConversionResult(output, animate ? [] : ImageFile.FirstOnlyNote(frames, input));
        }, ct);

    private static (MagickFormat Format, string Extension)? Target(ActionId id) => id switch
    {
        ActionId.ToJpg => (MagickFormat.Jpeg, ".jpg"),
        ActionId.ToPng => (MagickFormat.Png, ".png"),
        ActionId.ToWebp => (MagickFormat.WebP, ".webp"),
        ActionId.ToAvif => (MagickFormat.Avif, ".avif"),
        ActionId.ToTiff => (MagickFormat.Tiff, ".tiff"),
        ActionId.ToBmp => (MagickFormat.Bmp, ".bmp"),
        _ => null,
    };
}
