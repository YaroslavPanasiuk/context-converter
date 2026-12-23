using ContextConverter.Core;

namespace ContextConverter.Tests;

public class ConversionActionsTests
{
    [Theory]
    [InlineData(".jpg", ActionId.ToJpg)]
    [InlineData(".JPEG", ActionId.ToJpg)]
    [InlineData(".tif", ActionId.ToTiff)]
    [InlineData(".tiff", ActionId.ToTiff)]
    [InlineData(".avif", ActionId.ToAvif)]
    public void Omits_the_files_own_format(string extension, ActionId own)
    {
        var actions = ConversionActions.For(extension);
        Assert.DoesNotContain(own, actions);
        Assert.Equal(8, actions.Count);
    }

    [Theory]
    [InlineData(".heic")]
    [InlineData(".gif")]
    public void Input_only_types_offer_every_format(string extension) =>
        Assert.Equal(9, ConversionActions.For(extension).Count);

    [Theory]
    [InlineData(".mp4")]
    [InlineData(".MOV")]
    [InlineData(".ts")]
    public void Videos_always_offer_all_four_codecs(string extension) =>
        Assert.Equal([ActionId.ToH264, ActionId.ToH265, ActionId.ToAv1, ActionId.ToVp9], ConversionActions.For(extension));

    [Theory]
    [InlineData(".TXT")]
    [InlineData("")]
    public void Unsupported_types_offer_nothing(string extension) =>
        Assert.Empty(ConversionActions.For(extension));
}
