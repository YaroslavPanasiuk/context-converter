using System.Runtime.InteropServices;
using ContextConverter.Core.Images;
using ContextConverter.Core.Video;
using ImageMagick;

namespace ContextConverter.Core.Presentations;

/// <summary>Makes one presentation from many images and videos, one to a slide.</summary>
public sealed class MediaCombiner(VideoConverter videos, FFmpegTools tools, Action<string>? log = null) : IConverter
{
    private const double EmuPerInch = 914400, NormalWidth = 13.333 * EmuPerInch, LargestWidth = 56 * EmuPerInch;
    private const double WritingShare = 0.05;

    public int MaxParallel => 1;

    public bool Handles(ActionId id) => id == ActionId.Combine;

    public Task<ConversionResult> ConvertAsync(string input, ActionId id, IProgress<double> progress, CancellationToken ct) =>
        ConvertAllAsync([input], id, progress, ct);

    public async Task<ConversionResult> ConvertAllAsync(IReadOnlyList<string> inputs, ActionId id, IProgress<double> progress, CancellationToken ct)
    {
        // Explorer hands files over in no particular order, so use the order its windows show names in.
        var files = inputs.Order(Comparer<string>.Create(StrCmpLogicalW)).ToList();
        var work = Directory.CreateTempSubdirectory("ContextConverter-").FullName;
        List<string> unusable = [], notes = [];
        var converted = 0;
        try
        {
            var output = await OutputWriter.WriteAsync(files[0], "Presentation.pptx", async temp =>
            {
                var slides = new List<DeckSlide>();
                for (var i = 0; i < files.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var file = files[i];
                    var part = new Part(progress, i, files.Count);
                    try
                    {
                        if (!File.Exists(file)) throw new ConversionException("This file no longer exists.");
                        if (ConversionActions.IsImageFile(file)) slides.Add(await Task.Run(() => ImageSlide(file, work, i), ct));
                        else if (ConversionActions.IsVideoFile(file)) slides.Add(await VideoSlideAsync(file, i, part));
                        else throw new ConversionException("This is not an image or video.");
                    }
                    catch (Exception e) when (e is ConversionException or UnauthorizedAccessException || e is IOException && !File.Exists(file))
                    {
                        log?.Invoke($"Combine left out {file}: {e.Message} {e.InnerException}");
                        unusable.Add(Path.GetFileName(file));
                    }
                    part.Report(1);
                }
                if (slides.Count == 0) throw new ConversionException("None of these files could be used.");
                var width = SlideWidth(slides);
                await Task.Run(() => PictureDeck.WritePptx(slides, width, width * 9 / 16, "000000", temp), ct);
            }, ct);

            if (converted > 0)
                notes.Insert(0, converted == 1 ? "1 video was converted to H.264, because PowerPoint can't be relied on to play it as it was."
                    : $"{converted} videos were converted to H.264, because PowerPoint can't be relied on to play them as they were.");
            if (unusable.Count > 0)
                notes.Add($"{(unusable.Count == 1 ? "1 file" : $"{unusable.Count} files")} couldn't be used and {(unusable.Count == 1 ? "was" : "were")} left out: {string.Join(", ", unusable)}.");
            return new ConversionResult(output, notes);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        async Task<DeckSlide> VideoSlideAsync(string file, int index, IProgress<double> part)
        {
            var info = await MediaInfo.ReadAsync(tools, file, ct);
            var extension = Path.GetExtension(file).ToLowerInvariant();
            var made = Path.Combine(work, $"video{index}.mp4");
            var turn = 0;
            if (extension == ".wmv" && info.Codec is "wmv2" or "wmv3" or "vc1") made = file;
            else if (info is not { Codec: "h264", PixelFormat: "yuv420p" or "yuvj420p", IsInterlaced: false })
            {
                var more = await videos.EncodeAsync(info, file, ActionId.ToH264, made, part, ct);
                notes.AddRange(more.Select(n => $"{Path.GetFileName(file)}: {n}"));
                converted++;
            }
            else if (extension is ".mp4" or ".m4v" && info.Turn == 0 && info.Audio.All(a => a.Codec == "aac"))
            {
                if (extension == ".mp4") made = file;
                else File.Copy(file, made);
            }
            else
            {
                await FFmpegAsync(VideoCommand.Repackage(info, file, made));
                turn = info.Turn;
            }

            // Pixels aren't always square, so the picture is stretched to the shape players show.
            var still = Path.Combine(work, $"still{index}.jpg");
            await FFmpegAsync(["-hide_banner", "-nostdin", "-y", "-v", "error", "-i", "file:" + made, "-map", "0:V:0",
                "-vf", "scale=iw*if(sar\\,sar\\,1):ih,setsar=1", "-frames:v", "1", "-q:v", "2", "-f", "image2", "-update", "1", "file:" + still]);
            return await Task.Run(() =>
            {
                using var frame = new MagickImage(still);
                var (width, height) = (frame.Width, frame.Height);
                frame.Rotate(turn);
                return new DeckSlide(still, Path.GetFileName(file), width, height, turn,
                    Video: new(made, info.Duration ?? TimeSpan.FromSeconds(1)), Backdrop: Backdrop(frame, work, index));
            }, ct);
        }

        async Task FFmpegAsync(IReadOnlyList<string> arguments)
        {
            var (exitCode, error) = await FFmpegTools.RunAsync(tools.FFmpeg, arguments, null, ct);
            if (exitCode == 0) return;
            throw error.Contains("No space left on device", StringComparison.OrdinalIgnoreCase)
                ? new IOException(error, OutputWriter.DiskFull)
                : new ConversionException("This video couldn't be read.", new InvalidOperationException(error));
        }
    }

    /// <summary>JPG, PNG and GIF go in untouched. Anything else becomes a PNG, which loses nothing.</summary>
    private static DeckSlide ImageSlide(string file, string work, int index)
    {
        var name = Path.GetFileName(file);
        try
        {
            using var stream = File.OpenRead(file);
            using var image = new MagickImage(stream);
            var extension = image.Format switch
            {
                MagickFormat.Jpeg or MagickFormat.Jpg => ".jpg",
                MagickFormat.Png or MagickFormat.Png8 or MagickFormat.Png24 or MagickFormat.Png32 or MagickFormat.Png48 or MagickFormat.Png64 => ".png",
                MagickFormat.Gif or MagickFormat.Gif87 => ".gif",
                _ => null,
            };
            if (extension is not null && image.ColorSpace != ColorSpace.CMYK)
            {
                // PowerPoint ignores a photo's rotation tag, so the slide does the turning.
                var (turn, mirrored) = image.Orientation switch
                {
                    Orientation.TopRight => (0, true),
                    Orientation.BottomRight => (180, false),
                    Orientation.BottomLeft => (180, true),
                    Orientation.LeftTop => (270, true),
                    Orientation.RightTop => (90, false),
                    Orientation.RightBottom => (90, true),
                    Orientation.LeftBottom => (270, false),
                    _ => (0, false),
                };
                var source = file;
                if (!Path.GetExtension(file).Equals(extension, StringComparison.OrdinalIgnoreCase))
                    File.Copy(file, source = Path.Combine(work, $"image{index}{extension}")); // named after what it really is
                var (width, height) = (image.Width, image.Height);
                image.AutoOrient();
                return new DeckSlide(source, name, width, height, turn, mirrored, Backdrop: Backdrop(image, work, index));
            }
        }
        catch (MagickException e) { throw new ConversionException("This file is damaged or isn't really an image.", e); }

        using var frames = ImageFile.Read(file);
        ImageFile.Prepare(frames[0], MagickFormat.Png);
        var png = Path.Combine(work, $"image{index}.png");
        using (var target = File.Create(png)) frames[0].Write(target);
        return new DeckSlide(png, name, frames[0].Width, frames[0].Height, Backdrop: Backdrop(frames[0], work, index));
    }

    /// <summary>A blurred copy to fill the space around an upright picture, or null if it fills the slide itself.</summary>
    private static string? Backdrop(IMagickImage<ushort> picture, string work, int index)
    {
        picture.ResetPage();
        if (WidescreenFitter.IsWidescreen((int)picture.Width, (int)picture.Height)) return null;
        using var blurred = WidescreenFitter.BlurredBackground(picture, 1920, 1080);
        ImageFile.Prepare(blurred, MagickFormat.Jpeg);
        blurred.RemoveProfile("exif"); // its rotation tag no longer applies
        var path = Path.Combine(work, $"backdrop{index}.jpg");
        using var target = File.Create(path);
        blurred.Write(target);
        return path;
    }

    /// <summary>Wide enough that PowerPoint won't shrink the largest image when the presentation is saved again.</summary>
    private static double SlideWidth(IEnumerable<DeckSlide> slides)
    {
        var pixels = slides.Where(s => s.Video is null).Select(s => s.Turn % 180 == 0 ? (s.Width, s.Height) : (s.Height, s.Width))
            .Select(s => Math.Max(s.Item1, s.Item2 * 16 / 9)).DefaultIfEmpty(0).Max();
        return Math.Clamp(pixels / PictureDeck.PixelsPerInch * EmuPerInch, NormalWidth, LargestWidth);
    }

    /// <summary>One file's share of the whole job's progress.</summary>
    private sealed class Part(IProgress<double> whole, int index, int count) : IProgress<double>
    {
        public void Report(double value) => whole.Report((index + value) / count * (1 - WritingShare));
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string? a, string? b);
}
