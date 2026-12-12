using BlueDrive.Infrastructure.Media;
using FluentAssertions;
using SkiaSharp;

namespace BlueDrive.UnitTests.Operations;

/// <summary>Review B4: thumbnails decode images scaled down where the format allows it, within a pixel budget.</summary>
public class ThumbnailDecodeTests
{
    private static SKCodec Codec(SKEncodedImageFormat format, int w, int h)
    {
        using var bmp = new SKBitmap(w, h);
        bmp.Erase(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bmp);
        var data = image.Encode(format, 80);
        return SKCodec.Create(new MemoryStream(data.ToArray()))!;
    }

    [Fact]
    public void A_large_jpeg_decodes_scaled_down_but_not_below_the_preview()
    {
        using var codec = Codec(SKEncodedImageFormat.Jpeg, 6400, 4800);
        var size = ThumbnailStep.ScaledSize(codec, 1600);
        size.Width.Should().BeGreaterThanOrEqualTo(1600).And.BeLessThan(6400);
        using var bmp = ThumbnailStep.Decode(codec, size);
        bmp!.Width.Should().Be(size.Width);
    }

    [Fact]
    public void A_png_decodes_at_full_size_and_counts_against_the_budget()
    {
        using var codec = Codec(SKEncodedImageFormat.Png, 2000, 1000);
        var size = ThumbnailStep.ScaledSize(codec, 1600);
        size.Should().Be(new SKSizeI(2000, 1000));
        ((long)size.Width * size.Height).Should().BeLessThan(ThumbnailStep.MaxDecodedPixels);
    }

    [Fact]
    public void A_small_image_is_decoded_as_it_is()
    {
        using var codec = Codec(SKEncodedImageFormat.Jpeg, 800, 600);
        ThumbnailStep.ScaledSize(codec, 1600).Should().Be(new SKSizeI(800, 600));
    }
}
