using System.Text;
using BlueDrive.Domain.Entities;
using BlueDrive.Infrastructure.Media;
using FluentAssertions;

namespace BlueDrive.UnitTests.Storage;

/// <summary>OD-147: date taken, camera and GPS position read from a photo's EXIF.</summary>
public class PhotoMetadataTests
{
    private sealed record Entry(ushort Tag, ushort Type, uint Count, byte[] Value);

    private static Entry Ascii(ushort tag, string s) { var b = Encoding.ASCII.GetBytes(s + "\0"); return new(tag, 2, (uint)b.Length, b); }
    private static Entry Long(ushort tag, uint v) => new(tag, 4, 1, BitConverter.GetBytes(v));
    private static Entry Rationals(ushort tag, params (uint N, uint D)[] r) =>
        new(tag, 5, (uint)r.Length, r.SelectMany(x => BitConverter.GetBytes(x.N).Concat(BitConverter.GetBytes(x.D))).ToArray());

    /// <summary>Writes one IFD at <paramref name="at"/> (little-endian TIFF); values longer than 4 bytes follow it.</summary>
    private static byte[] Ifd(uint at, IReadOnlyList<Entry> entries)
    {
        var dataAt = at + 2 + (uint)entries.Count * 12 + 4;
        var head = new List<byte>(BitConverter.GetBytes((ushort)entries.Count));
        var data = new List<byte>();
        foreach (var e in entries.OrderBy(e => e.Tag))
        {
            head.AddRange(BitConverter.GetBytes(e.Tag));
            head.AddRange(BitConverter.GetBytes(e.Type));
            head.AddRange(BitConverter.GetBytes(e.Count));
            if (e.Value.Length <= 4) head.AddRange(e.Value.Concat(new byte[4 - e.Value.Length]));
            else
            {
                head.AddRange(BitConverter.GetBytes(dataAt + (uint)data.Count));
                data.AddRange(e.Value);
                if (data.Count % 2 == 1) data.Add(0);
            }
        }
        head.AddRange(BitConverter.GetBytes(0u));
        return [.. head, .. data];
    }

    private static string Photo(bool withExif)
    {
        var path = Path.Combine(Path.GetTempPath(), $"exif-{Guid.NewGuid():N}.jpg");
        var tiff = new List<byte>();
        if (withExif)
        {
            // IFD0 at 8 with 4 entries (2 + 48 + 4 = 54 bytes) and its strings; then the Exif and GPS IFDs.
            const uint exifAt = 200, gpsAt = 300;
            var ifd0 = Ifd(8, [Ascii(0x010F, "Canon"), Ascii(0x0110, "Canon EOS R6"), Long(0x8769, exifAt), Long(0x8825, gpsAt)]);
            var exif = Ifd(exifAt, [Ascii(0x9003, "2026:07:14 09:30:05")]);
            var gps = Ifd(gpsAt, [Ascii(0x0001, "N"), Rationals(0x0002, (21, 1), (1, 1), (4200, 100)), Ascii(0x0003, "E"), Rationals(0x0004, (105, 1), (51, 1), (0, 1))]);
            tiff.AddRange("II"u8.ToArray());
            tiff.AddRange(BitConverter.GetBytes((ushort)42));
            tiff.AddRange(BitConverter.GetBytes(8u));
            tiff.AddRange(ifd0);
            while (tiff.Count < exifAt) tiff.Add(0);
            tiff.AddRange(exif);
            while (tiff.Count < gpsAt) tiff.Add(0);
            tiff.AddRange(gps);
        }
        var app1 = "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
        var len = app1.Length + 2;
        byte[] jpeg = withExif
            ? [0xFF, 0xD8, 0xFF, 0xE1, (byte)(len >> 8), (byte)len, .. app1, 0xFF, 0xD9]
            : [0xFF, 0xD8, 0xFF, 0xD9];
        File.WriteAllBytes(path, jpeg);
        return path;
    }

    [Fact]
    public void Date_camera_and_place_come_from_exif()
    {
        var path = Photo(withExif: true);
        try
        {
            var file = new StoredFile();
            PhotoMetadata.Apply(file, path);
            file.TakenAt.Should().Be(new DateTime(2026, 7, 14, 9, 30, 5));
            file.Camera.Should().Be("Canon EOS R6", "the model already names the maker");
            file.Latitude.Should().BeApproximately(21.028333, 0.000001);
            file.Longitude.Should().BeApproximately(105.85, 0.000001);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_photo_without_exif_keeps_nothing()
    {
        var path = Photo(withExif: false);
        try
        {
            var file = new StoredFile { Camera = "old", Latitude = 1, Longitude = 2 };
            PhotoMetadata.Apply(file, path);
            file.TakenAt.Should().BeNull();
            file.Camera.Should().BeNull();
            file.Latitude.Should().BeNull();
        }
        finally { File.Delete(path); }
    }
}
