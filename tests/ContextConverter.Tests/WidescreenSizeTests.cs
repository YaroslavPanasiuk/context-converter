using ContextConverter.Core;
using ContextConverter.Core.Images;
using ImageMagick;

namespace ContextConverter.Tests;

/// <summary>Exact output sizes. Split by target so the slow 4K cases run alongside the rest.</summary>
public abstract class WidescreenSizeTests(ActionId action, uint width, uint height) : IDisposable
{
    private readonly TempFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(300, 700)]
    [InlineData(500, 500)]
    [InlineData(2000, 300)]
    [InlineData(10, 10)]
    [InlineData(1280, 720)]
    public async Task Is_exact_for_any_shape(uint w, uint h)
    {
        var input = _folder.File("in.png");
        using (var image = new MagickImage("gradient:#a04020-#2060a0", new MagickReadSettings { Width = w, Height = h }))
        {
            image.Depth = 8;
            image.Write(input);
        }
        var result = await new WidescreenFitter().ConvertAsync(input, action, new Progress<double>(), default);
        var info = new MagickImageInfo(result.OutputPath!);
        Assert.Equal((width, height), (info.Width, info.Height));
    }
}

public sealed class Widescreen1080Tests() : WidescreenSizeTests(ActionId.Fit1080, 1920, 1080);

public sealed class Widescreen4KTests() : WidescreenSizeTests(ActionId.Fit4K, 3840, 2160);
