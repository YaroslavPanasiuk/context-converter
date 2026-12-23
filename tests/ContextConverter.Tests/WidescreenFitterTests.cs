using ContextConverter.Core;
using ContextConverter.Core.Images;
using ImageMagick;

namespace ContextConverter.Tests;

public sealed class WidescreenFitterTests : IDisposable
{
    private readonly TempFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private static Task<ConversionResult> Fit(string input, ActionId action) =>
        new WidescreenFitter().ConvertAsync(input, action, new Progress<double>(), default);

    private string Picture(string name, uint width, uint height, string source = "gradient:#a04020-#2060a0")
    {
        using var image = new MagickImage(source, new MagickReadSettings { Width = width, Height = height });
        image.Depth = 8;
        image.Write(_folder.File(name));
        return _folder.File(name);
    }

    [Theory]
    [InlineData(1000, 1000, 1778, 1000)]
    [InlineData(1080, 1920, 3414, 1920)]
    [InlineData(3000, 1000, 3000, 1688)]
    [InlineData(1920, 1080, 1920, 1080)]
    [InlineData(1001, 1001, 1780, 1002)]
    public void Original_frame_holds_the_image(int w, int h, int frameW, int frameH) =>
        Assert.Equal((frameW, frameH), WidescreenFitter.OriginalFrame(w, h));

    [Fact]
    public async Task An_ordinary_8_bit_picture_stays_8_bit()
    {
        using var output = new MagickImage((await Fit(Picture("in.png", 400, 600), ActionId.FitOriginal)).OutputPath!);
        Assert.Equal(8u, output.Depth);
    }

    [Fact]
    public async Task Original_size_keeps_the_image_untouched_in_the_centre()
    {
        var input = Picture("in.png", 400, 600);
        using var output = new MagickImage((await Fit(input, ActionId.FitOriginal)).OutputPath!);
        using var source = new MagickImage(input);
        Assert.Equal((1068u, 600u), (output.Width, output.Height));
        output.Crop(new MagickGeometry(334, 0, 400, 600));
        output.ResetPage();
        Assert.Equal(0, source.Compare(output, ErrorMetric.Absolute));
    }

    [Fact]
    public async Task Sides_are_a_smooth_version_of_the_picture()
    {
        var input = Picture("noise.png", 400, 600, "plasma:#804020-#208040");
        using var output = new MagickImage((await Fit(input, ActionId.FitOriginal)).OutputPath!);
        using var source = new MagickImage(input);
        using var side = output.CloneArea(new MagickGeometry(0, 0, 300, 600));
        var sideMean = side.Statistics().Composite().Mean / Quantum.Max;
        var sourceMean = source.Statistics().Composite().Mean / Quantum.Max;
        Assert.InRange(sideMean, sourceMean - 0.1, sourceMean + 0.1);
        Assert.True(Roughness(side) < Roughness(source) / 4, $"{Roughness(side)} vs {Roughness(source)}");

        static double Roughness(IMagickImage<ushort> image)
        {
            using var edges = image.Clone();
            edges.Edge(1);
            return edges.Statistics().Composite().Mean;
        }
    }

    [Fact]
    public async Task Already_widescreen_is_skipped_at_original_size()
    {
        var result = await Fit(Picture("wide.png", 1280, 720), ActionId.FitOriginal);
        Assert.True(result.Skipped);
        Assert.Null(result.OutputPath);
        Assert.Equal(["This image is already 16:9."], result.Notes);
        Assert.Equal(["wide.png"], _folder.Names());
    }

    [Fact]
    public async Task A_sideways_phone_photo_is_treated_as_portrait()
    {
        var input = _folder.File("phone.jpg");
        using (var photo = new MagickImage(MagickColors.Teal, 1600, 900))
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)6);
            photo.SetProfile(exif);
            photo.Orientation = Orientation.RightTop;
            photo.Write(input);
        }
        var result = await Fit(input, ActionId.FitOriginal);
        Assert.Equal(_folder.File("phone (16x9).jpg"), result.OutputPath);
        using var output = new MagickImage(result.OutputPath!);
        Assert.Equal((2846u, 1600u), (output.Width, output.Height));
    }

    [Fact]
    public async Task Transparent_images_come_out_opaque()
    {
        using (var image = new MagickImage(MagickColors.Transparent, 50, 50)) image.Write(_folder.File("clear.png"));
        using var output = new MagickImage((await Fit(_folder.File("clear.png"), ActionId.Fit1080)).OutputPath!);
        Assert.True(output.IsOpaque);
    }

    [Theory]
    [InlineData("a.jpeg", "a (16x9).jpeg")]
    [InlineData("a.gif", "a (16x9).png")]
    [InlineData("a.webp", "a (16x9).webp")]
    public async Task Output_keeps_the_type_where_it_can(string input, string expected) =>
        Assert.Equal(_folder.File(expected), (await Fit(Picture(input, 50, 50), ActionId.Fit1080)).OutputPath);

    [Fact]
    public async Task Heic_becomes_jpg()
    {
        // The image library cannot write HEIC, so this uses AVIF data, which has the same container.
        File.Move(Picture("a.avif", 64, 64), _folder.File("a.heic"));
        Assert.Equal(_folder.File("a (16x9).jpg"), (await Fit(_folder.File("a.heic"), ActionId.Fit1080)).OutputPath);
    }
}
