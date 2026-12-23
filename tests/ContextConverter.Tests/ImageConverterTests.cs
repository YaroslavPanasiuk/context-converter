using ContextConverter.Core;
using ContextConverter.Core.Images;
using ImageMagick;

namespace ContextConverter.Tests;

public sealed class ImageConverterTests : IDisposable
{
    private readonly TempFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private static Task<ConversionResult> Convert(string input, ActionId action) =>
        new ImageConverter().ConvertAsync(input, action, new Progress<double>(), default);

    private string Save(IMagickImage<ushort> image, string name)
    {
        image.Write(_folder.File(name));
        image.Dispose();
        return _folder.File(name);
    }

    [Theory]
    [InlineData(ActionId.ToJpg, ".jpg", MagickFormat.Jpeg)]
    [InlineData(ActionId.ToPng, ".png", MagickFormat.Png)]
    [InlineData(ActionId.ToWebp, ".webp", MagickFormat.WebP)]
    [InlineData(ActionId.ToAvif, ".avif", MagickFormat.Avif)]
    [InlineData(ActionId.ToTiff, ".tiff", MagickFormat.Tiff)]
    [InlineData(ActionId.ToBmp, ".bmp", MagickFormat.Bmp)]
    public async Task Converts_to_each_format(ActionId action, string extension, MagickFormat format)
    {
        // GIF is an input for every target.
        var input = Save(new MagickImage(MagickColors.SteelBlue, 64, 48), "Фото & 100% тест.gif");
        var before = File.ReadAllBytes(input);

        var result = await Convert(input, action);

        Assert.Equal(_folder.File("Фото & 100% тест" + extension), result.OutputPath);
        using var output = new MagickImage(result.OutputPath!);
        Assert.Equal((64u, 48u), (output.Width, output.Height));
        Assert.StartsWith(format.ToString(), output.Format.ToString());
        Assert.Equal(before, File.ReadAllBytes(input));
        Assert.Empty(result.Notes);
    }

    [Theory]
    [InlineData(ActionId.ToJpg)]
    [InlineData(ActionId.ToBmp)]
    public async Task Transparency_becomes_white(ActionId action)
    {
        var result = await Convert(Save(new MagickImage(MagickColors.Transparent, 20, 20), "clear.png"), action);
        using var output = new MagickImage(result.OutputPath!);
        var colour = output.GetPixels().GetPixel(10, 10).ToColor()!;
        Assert.True(colour.R > 65000 && colour.G > 65000 && colour.B > 65000, colour.ToString());
    }

    [Fact]
    public async Task Transparency_survives_where_the_format_allows_it()
    {
        var result = await Convert(Save(new MagickImage(MagickColors.Transparent, 20, 20), "clear.png"), ActionId.ToWebp);
        using var output = new MagickImage(result.OutputPath!);
        Assert.Equal(0, output.GetPixels().GetPixel(10, 10).ToColor()!.A);
    }

    [Theory]
    [InlineData(ActionId.ToPng)]
    [InlineData(ActionId.ToWebp)]
    public async Task Applies_photo_rotation_once_and_keeps_metadata(ActionId action)
    {
        var photo = new MagickImage(MagickColors.Olive, 200, 100);
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Model, "Test Camera");
        exif.SetValue(ExifTag.Orientation, (ushort)6);
        photo.SetProfile(exif);
        photo.Orientation = Orientation.RightTop;

        var result = await Convert(Save(photo, "phone.jpg"), action);

        using var output = new MagickImage(result.OutputPath!);
        Assert.Equal((100u, 200u), (output.Width, output.Height));
        Assert.Equal("Test Camera", output.GetExifProfile()!.GetValue(ExifTag.Model)!.Value);
        var orientation = output.GetExifProfile()!.GetValue(ExifTag.Orientation);
        Assert.True(orientation is null || orientation.Value == 1, $"still tagged {orientation?.Value}");
    }

    [Fact]
    public async Task Animated_gif_stays_animated_in_webp_only()
    {
        var input = _folder.File("anim.gif");
        using (var frames = new MagickImageCollection())
        {
            foreach (var colour in new[] { MagickColors.Red, MagickColors.Green, MagickColors.Blue })
                frames.Add(new MagickImage(colour, 30, 30) { AnimationDelay = 20 });
            using var stream = File.Create(input);
            frames.Write(stream, MagickFormat.Gif);
        }

        var webp = await Convert(input, ActionId.ToWebp);
        using (var output = new MagickImageCollection(webp.OutputPath!)) Assert.Equal(3, output.Count);
        Assert.Empty(webp.Notes);

        var png = await Convert(input, ActionId.ToPng);
        using (var output = new MagickImageCollection(png.OutputPath!)) Assert.Single(output);
        Assert.Equal(["Only the first frame was kept."], png.Notes);
    }

    [Theory]
    [InlineData("photo[1].gif")]
    [InlineData("shot %03d.gif")]
    [InlineData("png^a.gif")]
    public async Task Names_the_image_library_treats_as_special_are_just_names(string name)
    {
        using (var image = new MagickImage(MagickColors.Navy, 16, 16))
        using (var stream = File.Create(_folder.File(name)))
            image.Write(stream, MagickFormat.Gif);

        var result = await Convert(_folder.File(name), ActionId.ToPng);

        Assert.Equal(_folder.File(Path.ChangeExtension(name, ".png")), result.OutputPath);
        Assert.Equal(2, _folder.Names().Length);
    }

    [Fact]
    public async Task A_fake_image_gives_a_plain_error_and_leaves_nothing()
    {
        File.WriteAllText(_folder.File("fake.jpg"), "this is not a picture");
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(_folder.File("fake.jpg"), ActionId.ToPng));
        Assert.Equal("This file is damaged or isn't really an image.", error.Message);
        Assert.Equal(["fake.jpg"], _folder.Names());
    }

    [Fact]
    public async Task An_image_too_large_for_the_format_says_so()
    {
        var input = Save(new MagickImage(MagickColors.Gray, 17000, 4), "wide.png");
        var error = await Assert.ThrowsAsync<ConversionException>(() => Convert(input, ActionId.ToWebp));
        Assert.Equal("Couldn't save this image in that format. It may be too large for it.", error.Message);
        Assert.Equal(["wide.png"], _folder.Names());
    }
}
