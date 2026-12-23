using ImageMagick;

namespace ContextConverter.Core.Images;

/// <summary>Reading and writing shared by the image converters.</summary>
internal static class ImageFile
{
    /// <summary>Reads every frame or page, upright and in RGB.</summary>
    public static MagickImageCollection Read(string path)
    {
        var frames = new MagickImageCollection();
        try
        {
            // Opened here because the library gives %, [ and ^ in a path special meanings.
            using (var stream = File.OpenRead(path)) frames.Read(stream);
            if (frames.Count == 0) throw new ConversionException("This file is damaged or isn't really an image.");
            foreach (var frame in frames)
            {
                frame.AutoOrient();
                if (frame.ColorSpace == ColorSpace.CMYK && !frame.TransformColorSpace(ColorProfiles.SRGB))
                    frame.ColorSpace = ColorSpace.sRGB;
                DropStaleExif(frame);
            }
            return frames;
        }
        catch (MagickException e)
        {
            frames.Dispose();
            throw new ConversionException("This file is damaged or isn't really an image.", e);
        }
        catch
        {
            frames.Dispose();
            throw;
        }
    }

    /// <summary>The note to show when only the first of several frames is used.</summary>
    public static IReadOnlyList<string> FirstOnlyNote(MagickImageCollection frames, string path)
    {
        // Photos in HEIC and AVIF can carry extra internal images that nobody thinks of as frames.
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (frames.Count < 2 || extension is ".heic" or ".heif" or ".avif") return [];
        return [extension is ".tif" or ".tiff" ? "Only the first page was kept." : "Only the first frame was kept."];
    }

    public static void Prepare(IMagickImage<ushort> image, MagickFormat format)
    {
        image.Format = format;
        switch (format)
        {
            case MagickFormat.Jpeg: image.Quality = 92; break;
            case MagickFormat.WebP: image.Quality = 90; break;
            case MagickFormat.Avif: image.Quality = 80; break;
            case MagickFormat.Tiff: image.Settings.Compression = CompressionMethod.Zip; break;
        }
        if (format is MagickFormat.Jpeg or MagickFormat.Bmp && image.HasAlpha)
        {
            image.BackgroundColor = MagickColors.White;
            image.Alpha(AlphaAction.Remove);
            image.Alpha(AlphaAction.Off);
        }
    }

    public static Task<string> SaveAsync(string input, string newName, Action<Stream> write, CancellationToken ct) =>
        OutputWriter.WriteAsync(input, newName, temp =>
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var stream = File.Create(temp);
                write(stream);
            }
            catch (MagickException e)
            {
                throw new ConversionException("Couldn't save this image in that format. It may be too large for it.", e);
            }
            return Task.CompletedTask;
        }, ct);

    private static void DropStaleExif(IMagickImage<ushort> image)
    {
        // The pixels are upright now, so an old rotation tag or thumbnail would be wrong.
        if (image.GetExifProfile() is not { } exif) return;
        exif.RemoveValue(ExifTag.Orientation);
        exif.RemoveThumbnail();
        image.SetProfile(exif);
    }
}
