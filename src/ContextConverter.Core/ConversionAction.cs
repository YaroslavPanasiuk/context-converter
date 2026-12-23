namespace ContextConverter.Core;

public enum ActionId { ToJpg, ToPng, ToWebp, ToAvif, ToTiff, ToBmp, FitOriginal, Fit1080, Fit4K, ToH264, ToH265, ToAv1, ToVp9 }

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

    public static IReadOnlyList<string> ImageExtensions { get; } = [.. OwnFormat.Keys];

    public static IReadOnlyList<string> VideoExtensions { get; } =
        [".mp4", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".m4v", ".mpg", ".ts"];

    public static IReadOnlyList<string> AllExtensions { get; } = [.. ImageExtensions, .. VideoExtensions];

    /// <summary>What to offer for a file type. A video's codec can't be known from its name, so all are offered.</summary>
    public static IReadOnlyList<ActionId> For(string extension)
    {
        if (OwnFormat.TryGetValue(extension, out var own))
            return [.. Enum.GetValues<ActionId>().Where(a => !IsVideo(a) && a != own)];
        return VideoExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)
            ? [.. Enum.GetValues<ActionId>().Where(IsVideo)]
            : [];
    }

    public static bool IsOwnFormat(string extension, ActionId id) =>
        OwnFormat.TryGetValue(extension, out var own) && own == id;

    public static bool IsVideo(ActionId id) => id is ActionId.ToH264 or ActionId.ToH265 or ActionId.ToAv1 or ActionId.ToVp9;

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
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };
}
