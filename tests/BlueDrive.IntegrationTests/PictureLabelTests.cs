using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Domain.Enums;
using BlueDrive.Infrastructure.Jobs;
using BlueDrive.Infrastructure.Media;
using BlueDrive.Infrastructure.Persistence;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using QuestPDF.Fluent;

namespace BlueDrive.IntegrationTests;

/// <summary>OD-142, OD-152: pictures are labelled by what they show and found by it, in both languages, by those who may see them.</summary>
[Collection(ApiCollection.Name)]
public class PictureLabelTests(ApiFactory factory)
{
    /// <summary>Stands for the model of the worker image: every picture shows what the test says.</summary>
    private sealed class Shows(string code) : IPictureVectors
    {
        public int Read_;
        public bool Available => true;

        public float[]? Read(Stream picture)
        {
            Read_++;
            using var s = typeof(PictureLabels).Assembly.GetManifestResourceStream("BlueDrive.Infrastructure.Media.PictureLabels.bin")!;
            using var m = new MemoryStream();
            s.CopyTo(m);
            var i = new PictureLabels().Codes.ToList().IndexOf(code);
            return [.. MemoryMarshal.Cast<byte, Half>(m.ToArray()).Slice(i * PictureLabels.Dimensions, PictureLabels.Dimensions).ToArray().Select(h => (float)h)];
        }
    }

    private static async Task<List<Guid>> FindAsync(HttpClient client, string text)
    {
        var r = await client.PostAsJsonAsync("/api/v1/search", new { q = text, pageSize = 100 });
        var body = await r.Content.ReadAsStringAsync();
        r.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return [.. JsonDocument.Parse(body).RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("item").GetProperty("id").GetGuid())];
    }

    private async Task<Shows> LabelAsync(string code)
    {
        using var scope = factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var shows = new Shows(code);
        var job = new PictureLabelJob(sp.GetRequiredService<IAppDbContext>(), sp.GetRequiredService<IFileContentService>(), shows, sp.GetRequiredService<PictureLabels>(),
            TimeProvider.System, NullLogger<PictureLabelJob>.Instance);
        await job.RunAsync(CancellationToken.None);
        return shows;
    }

    private async Task<Guid> UploadAsync(HttpClient owner, Guid ws, string name, string text)
    {
        BlueDrive.Infrastructure.Reporting.PdfFonts.EnsureRegistered();
        var picture = Document.Create(d => d.Page(p => { p.Size(300, 200); p.Content().Text(text); })).GenerateImages().Single();
        var up = await StorageTests.UploadAsync(owner, ws, null, name, picture);
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IFileProcessor>().ProcessAsync(up.GetProperty("fileId").GetGuid(), up.GetProperty("versionId").GetGuid(), CancellationToken.None);
        return up.GetProperty("fileId").GetGuid();
    }

    [Fact]
    public async Task A_picture_is_found_by_what_it_shows_and_a_wrong_label_can_be_taken_off()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (stranger, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var id = await UploadAsync(owner, ws, "IMG_0001.png", Guid.NewGuid().ToString());
        (await FindAsync(owner, "bai bien")).Should().NotContain(id);

        (await LabelAsync("beach")).Read_.Should().BePositive();
        (await LabelAsync("beach")).Read_.Should().Be(0, "a version is looked at once");
        foreach (var words in new[] { "beach", "bãi biển", "bai bien" }) (await FindAsync(owner, words)).Should().Contain(id, words);
        (await FindAsync(stranger, "beach")).Should().NotContain(id);

        var detail = await (await owner.GetAsync($"/api/v1/files/{id}")).Content.ReadFromJsonAsync<JsonElement>();
        var first = detail.GetProperty("pictureLabels")[0];
        (first.GetProperty("code").GetString(), first.GetProperty("en").GetString(), first.GetProperty("vi").GetString()).Should().Be(("beach", "beach", "bãi biển"));

        (await stranger.DeleteAsync($"/api/v1/files/{id}/picture-labels/beach")).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await owner.DeleteAsync($"/api/v1/files/{id}/picture-labels/beach")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.DeleteAsync($"/api/v1/files/{id}/picture-labels/beach")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await FindAsync(owner, "beach")).Should().NotContain(id);

        // Looked at again (as after a new version): what a person took off stays off.
        using (var scope = factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().PictureLabels.Where(l => l.FileId == id)
                .ExecuteUpdateAsync(u => u.SetProperty(l => l.VersionId, Guid.Empty));
        await LabelAsync("beach");
        (await FindAsync(owner, "beach")).Should().NotContain(id);
    }

    [Fact]
    public async Task Without_the_model_pictures_wait()
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IPictureVectors>().Available.Should().BeFalse("only the Worker has it");
        (await scope.ServiceProvider.GetRequiredService<PictureLabelJob>().RunAsync(CancellationToken.None)).Should().Be(0);
    }
}
