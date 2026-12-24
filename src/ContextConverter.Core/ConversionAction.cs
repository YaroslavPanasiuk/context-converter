namespace ContextConverter.Core;

public enum ActionId { ToJpg, ToPng, ToWebp, ToAvif, ToTiff, ToBmp, FitOriginal, Fit1080, Fit4K, ToH264, ToH265, ToAv1, ToVp9, ToPdf, ToPptx, ToPpt, ToOdp, ExtractImages, Combine }

/// <summary>What each menu action is called and which file types it is offered for.</summary>
public static class ConversionActions
{
    private static readonly Dictionary<string, ActionId?> OwnFormat = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = ActionId.ToJpg,
        [".jpeg"] = ActionId.ToJpg,
        [".png"] = ActionId.ToPng,
        [".webp"] = ActionId.ToWebp,
        [".heic"] = null,
        [".heif"] = null,
        [".avif"] = ActionId.ToAvif,
        [".tif"] = ActionId.ToTiff,
        [".tiff"] = ActionId.ToTiff,
        [".bmp"] = ActionId.ToBmp,
        [".gif"] = null,
    };

    private static readonly Dictionary<string, ActionId?> OwnDeckFormat = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pptx"] = ActionId.ToPptx,
        [".ppt"] = ActionId.ToPpt,
        [".ppsx"] = null,
        [".pps"] = null,
        [".odp"] = ActionId.ToOdp,
        [".pdf"] = ActionId.ToPdf,
    };

    public static IReadOnlyList<string> ImageExtensions { get; } = [.. OwnFormat.Keys];

    public static IReadOnlyList<string> VideoExtensions { get; } =
        [".mp4", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".m4v", ".mpg", ".ts"];

    public static IReadOnlyList<string> PresentationExtensions { get; } = [.. OwnDeckFormat.Keys];

    public static IReadOnlyList<string> AllExtensions { get; } = [.. ImageExtensions, .. VideoExtensions, .. PresentationExtensions];

    /// <summary>What to offer for a file type. A video's codec can't be known from its name, so all are offered.</summary>
    public static IReadOnlyList<ActionId> For(string extension)
    {
        if (OwnFormat.TryGetValue(extension, out var own))
            return [.. Enum.GetValues<ActionId>().Where(a => !IsVideo(a) && !IsPresentation(a) && a != own)];
        if (OwnDeckFormat.TryGetValue(extension, out own))
            return [.. Enum.GetValues<ActionId>().Where(a => IsPresentation(a) && a != own)];
        return VideoExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)
            ? [.. Enum.GetValues<ActionId>().Where(a => IsVideo(a) || a == ActionId.Combine)]
            : [];
    }

    public static bool IsOwnFormat(string extension, ActionId id) =>
        (OwnFormat.TryGetValue(extension, out var own) || OwnDeckFormat.TryGetValue(extension, out own)) && own == id;

    public static bool IsPresentation(ActionId id) =>
        id is ActionId.ToPdf or ActionId.ToPptx or ActionId.ToPpt or ActionId.ToOdp or ActionId.ExtractImages;

    public static bool IsVideo(ActionId id) => id is ActionId.ToH264 or ActionId.ToH265 or ActionId.ToAv1 or ActionId.ToVp9;

    public static bool IsVideoFile(string path) => VideoExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static bool IsImageFile(string path) => OwnFormat.ContainsKey(Path.GetExtension(path));

    public static bool IsWidescreen(ActionId id) => id is ActionId.FitOriginal or ActionId.Fit1080 or ActionId.Fit4K;

    public static string Label(ActionId id) => id switch
    {
        ActionId.ToJpg => "To JPG",
        ActionId.ToPng => "To PNG",
        ActionId.ToWebp => "To WebP",
        ActionId.ToAvif => "To AVIF",
        ActionId.ToTiff => "To TIFF",
        ActionId.ToBmp => "To BMP",
        ActionId.FitOriginal => "Original size",
        ActionId.Fit1080 => "1080p",
        ActionId.Fit4K => "4K",
        ActionId.ToH264 => "To H.264 (MP4)",
        ActionId.ToH265 => "To H.265 (MP4)",
        ActionId.ToAv1 => "To AV1 (MP4)",
        ActionId.ToVp9 => "To VP9 (WebM)",
        ActionId.ToPdf => "To PDF",
        ActionId.ToPptx => "To PPTX",
        ActionId.ToPpt => "To PPT",
        ActionId.ToOdp => "To ODP",
        ActionId.ExtractImages => "Extract images",
        ActionId.Combine => "Combine into presentation",
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };
}
