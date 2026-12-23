using System.Runtime.InteropServices;
using BlueDrive.Infrastructure.Media;
using BlueDrive.Worker;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using SkiaSharp;

namespace BlueDrive.UnitTests.Search;

/// <summary>OD-142, OD-152: from a picture's vector to its labels, and from labels to the words it is found by.</summary>
public class PictureLabelTests
{
    private readonly PictureLabels _labels = new();

    private static float[] VectorOf(PictureLabels labels, string code)
    {
        using var s = typeof(PictureLabels).Assembly.GetManifestResourceStream("BlueDrive.Infrastructure.Media.PictureLabels.bin")!;
        using var m = new MemoryStream();
        s.CopyTo(m);
        var i = labels.Codes.ToList().IndexOf(code);
        return [.. MemoryMarshal.Cast<byte, Half>(m.ToArray()).Slice(i * PictureLabels.Dimensions, PictureLabels.Dimensions).ToArray().Select(h => (float)h)];
    }

    [Fact]
    public void The_best_label_comes_first_and_nothing_is_guessed()
    {
        // The size of the vector does not matter, only its direction.
        _labels.For(VectorOf(_labels, "beach").Select(x => x * 7).ToArray()).Should().StartWith("beach").And.HaveCountLessThanOrEqualTo(PictureLabels.MaxLabels);
        _labels.For(VectorOf(_labels, "beach").Select(x => -x).ToArray()).Should().BeEmpty();
        _labels.For(new float[PictureLabels.Dimensions]).Should().BeEmpty();
    }

    [Fact]
    public void Every_label_has_a_code_and_names_in_both_languages()
    {
        _labels.Codes.Should().OnlyHaveUniqueItems().And.HaveCountGreaterThan(200).And.OnlyContain(c => c.Length > 0 && c.All(ch => char.IsAsciiLetterLower(ch) || ch == '-'));
        foreach (var code in _labels.Codes)
        {
            var name = _labels.Name(code)!;
            name.En.Should().NotBeNullOrWhiteSpace();
            name.Vi.Should().NotBeNullOrWhiteSpace();
        }
        _labels.Words(["beach", "cat", "no-such-label"]).Should().Be("beach bãi biển cat mèo kitten mèo con");
        _labels.Name("no-such-label").Should().BeNull();
    }

    /// <summary>Needs the model of the worker image: set BLUEDRIVE_PICTURE_MODEL to the file named in src/BlueDrive.Worker/Dockerfile.</summary>
    private sealed class ModelFactAttribute : FactAttribute
    {
        public ModelFactAttribute()
        {
            if (!File.Exists(Model)) Skip = "BLUEDRIVE_PICTURE_MODEL is not set.";
        }
    }

    private static string? Model => Environment.GetEnvironmentVariable("BLUEDRIVE_PICTURE_MODEL");

    [ModelFact]
    public void The_model_recognises_a_page_of_text_and_refuses_what_is_no_picture()
    {
        using var vectors = new SiglipVectors(new ConfigurationBuilder().AddInMemoryCollection([new("PictureLabels:Model", Model)]).Build());
        vectors.Available.Should().BeTrue();
        using var page = new SKBitmap(600, 800);
        using (var canvas = new SKCanvas(page))
        // The product's own font: a container may have none.
        using (var face = SKTypeface.FromStream(typeof(PictureLabels).Assembly.GetManifestResourceStream("BlueDrive.Infrastructure.Fonts.BeVietnamPro-Regular.ttf")))
        using (var font = new SKFont(face, 18))
        using (var ink = new SKPaint { Color = SKColors.Black })
        {
            canvas.Clear(SKColors.White);
            for (var y = 60; y < 760; y += 26) canvas.DrawText("The quarterly report of the finance department", 60, y, font, ink);
        }
        using var png = page.Encode(SKEncodedImageFormat.Png, 100);
        _labels.For(vectors.Read(png.AsStream())!).Should().Contain("document");
        vectors.Read(new MemoryStream("not a picture"u8.ToArray())).Should().BeNull();
    }
}
