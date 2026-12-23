using ImageMagick;

namespace ContextConverter.Core.Images;

/// <summary>Places the whole image over an enlarged, blurred copy of itself in a 16:9 frame.</summary>
public sealed class WidescreenFitter : IConverter
{
    private const double Ratio = 16.0 / 9.0;
    private const double BlurShareOfWidth = 0.025;
    private const int BlurWorkingWidth = 480;

    public bool Handles(ActionId id) => ConversionActions.IsWidescreen(id);

    /// <summary>The smallest even-sized 16:9 frame that holds the image unscaled.</summary>
    public static (int W, int H) OriginalFrame(int w, int h)
    {
        if (IsWidescreen(w, h)) return (w, h);
        return (Even(Math.Max(w, (int)Math.Ceiling(h * 16 / 9.0))), Even(Math.Max(h, (int)Math.Ceiling(w * 9 / 16.0))));

        static int Even(int n) => n + n % 2;
    }

    public Task<ConversionResult> ConvertAsync(string input, ActionId id, IProgress<double> progress, CancellationToken ct) =>
        Task.Run(async () =>
        {
            using var frames = ImageFile.Read(input);
            var image = frames[0];
            image.ResetPage();
            var (w, h) = ((int)image.Width, (int)image.Height);
            if (id == ActionId.FitOriginal && IsWidescreen(w, h))
                return new ConversionResult(null, ["This image is already 16:9."], Skipped: true);

            var (frameW, frameH) = id switch
            {
                ActionId.FitOriginal => OriginalFrame(w, h),
                ActionId.Fit1080 => (1920, 1080),
                ActionId.Fit4K => (3840, 2160),
                _ => throw new ArgumentOutOfRangeException(nameof(id)),
            };
            progress.Report(0.2);
            ct.ThrowIfCancellationRequested();

            using var result = BlurredBackground(image, frameW, frameH);
            progress.Report(0.5);
            ct.ThrowIfCancellationRequested();

            if (id != ActionId.FitOriginal)
            {
                var scale = Math.Min((double)frameW / w, (double)frameH / h);
                image.Resize(Exactly(Math.Max(1, (int)Math.Round(w * scale)), Math.Max(1, (int)Math.Round(h * scale))));
            }
            result.Composite(image, (frameW - (int)image.Width) / 2, (frameH - (int)image.Height) / 2, CompositeOperator.Over);
            progress.Report(0.7);

            var (format, extension) = Target(input);
            ImageFile.Prepare(result, format);
            var name = $"{Path.GetFileNameWithoutExtension(input)} (16x9){extension}";
            var output = await ImageFile.SaveAsync(input, name, result.Write, ct);
            progress.Report(1);
            return new ConversionResult(output, ImageFile.FirstOnlyNote(frames, input));
        }, ct);

    internal static bool IsWidescreen(int w, int h) => Math.Abs((double)w / h / Ratio - 1) < 0.005;

    private static MagickGeometry Exactly(int w, int h) => new((uint)w, (uint)h) { IgnoreAspectRatio = true };

    internal static IMagickImage<ushort> BlurredBackground(IMagickImage<ushort> image, int frameW, int frameH)
    {
        // A blur hides fine detail anyway, so it is done small and enlarged. That keeps 4K fast.
        var w = Math.Min(BlurWorkingWidth, frameW);
        var h = Math.Max(1, (int)Math.Round(w / Ratio));
        var background = image.Clone();
        if (background.HasAlpha)
        {
            background.BackgroundColor = MagickColors.White;
            background.Alpha(AlphaAction.Remove);
            background.Alpha(AlphaAction.Off);
        }
        background.Resize(new MagickGeometry((uint)w, (uint)h) { FillArea = true });
        background.Crop((uint)w, (uint)h, Gravity.Center);
        background.ResetPage();
        background.VirtualPixelMethod = VirtualPixelMethod.Edge;
        background.Blur(0, w * BlurShareOfWidth);
        background.FilterType = FilterType.Triangle;
        background.Resize(Exactly(frameW, frameH));
        return background;
    }

    private static (MagickFormat Format, string Extension) Target(string input)
    {
        var extension = Path.GetExtension(input);
        return extension.ToLowerInvariant() switch
        {
            ".png" => (MagickFormat.Png, extension),
            ".webp" => (MagickFormat.WebP, extension),
            ".avif" => (MagickFormat.Avif, extension),
            ".tif" or ".tiff" => (MagickFormat.Tiff, extension),
            ".bmp" => (MagickFormat.Bmp, extension),
            ".gif" => (MagickFormat.Png, ".png"),
            ".heic" or ".heif" => (MagickFormat.Jpeg, ".jpg"),
            _ => (MagickFormat.Jpeg, extension),
        };
    }
}
