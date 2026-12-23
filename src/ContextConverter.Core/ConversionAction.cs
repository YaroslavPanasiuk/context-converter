namespace ContextConverter.Core;

public enum ActionId { ToJpg, ToPng, ToWebp, ToAvif, ToTiff, ToBmp, FitOriginal, Fit1080, Fit4K }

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

    public static IReadOnlyList<ActionId> For(string extension) =>
        OwnFormat.TryGetValue(extension, out var own)
            ? [.. Enum.GetValues<ActionId>().Where(a => a != own)]
            : [];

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
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };
}
