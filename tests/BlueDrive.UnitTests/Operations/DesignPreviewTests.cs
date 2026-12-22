using System.Buffers.Binary;
using System.Text;
using BlueDrive.Infrastructure.Media;
using FluentAssertions;
using SkiaSharp;

namespace BlueDrive.UnitTests.Operations;

/// <summary>OD-126: what the previews of Photoshop, Illustrator and InDesign files are made from.</summary>
public class DesignPreviewTests : IDisposable
{
    private readonly string _path = Path.GetTempFileName();

    public void Dispose() => File.Delete(_path);

    private static string Jpeg(int w, int h, string newLine)
    {
        using var bmp = new SKBitmap(w, h);
        bmp.Erase(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bmp);
        return string.Join(newLine, Convert.ToBase64String(image.Encode(SKEncodedImageFormat.Jpeg, 80).ToArray()).Chunk(76).Select(c => new string(c)));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("&#xA;")]
    public void The_largest_page_picture_of_the_metadata_is_taken(string newLine)
    {
        File.WriteAllText(_path, $"binary\0<xmpGImg:image>{Jpeg(64, 48, newLine)}</xmpGImg:image>\0<xmpGImg:image>{Jpeg(256, 192, newLine)}</xmpGImg:image><xmpGImg:image>not a picture</xmpGImg:image>", Encoding.Latin1);
        using var bmp = DesignPreview.XmpThumbnail(_path);
        (bmp!.Width, bmp.Height).Should().Be((256, 192));
    }

    [Fact]
    public void A_file_without_a_picture_gives_none()
    {
        File.WriteAllText(_path, "%!PS-Adobe-3.0 <xmpGImg:image>");
        DesignPreview.XmpThumbnail(_path).Should().BeNull();
        DesignPreview.IsPdf(_path).Should().BeFalse();
        DesignPreview.PsdSize(_path).Should().BeNull();
    }

    [Fact]
    public void The_kind_of_the_file_is_read_from_its_header()
    {
        var head = new byte[26];
        "8BPS"u8.CopyTo(head);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(14), 600);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(18), 800);
        File.WriteAllBytes(_path, head);
        DesignPreview.PsdSize(_path).Should().Be((800, 600));
        File.WriteAllText(_path, "%PDF-1.6");
        DesignPreview.IsPdf(_path).Should().BeTrue();
    }
}
