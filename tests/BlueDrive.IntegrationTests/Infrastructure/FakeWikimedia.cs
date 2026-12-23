using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Web;

namespace BlueDrive.IntegrationTests.Infrastructure;

/// <summary>Wikimedia Commons as the image picker uses it: search, one picture, the picture files.</summary>
public sealed class FakeWikimedia
{
    public static readonly byte[] Picture = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    public List<Uri> Asked { get; } = [];

    /// <summary>How many of the next searches answer "too busy".</summary>
    public int Busy { get; set; }

    public HttpMessageHandler CreateHandler() => new Handler(this);

    private static object Page(int index, long id, string title, string license, string restrictions = "", string mime = "image/jpeg", string attribution = "false") => new
    {
        pageid = id, ns = 6, title, index,
        imageinfo = new[]
        {
            new
            {
                width = 4000, height = 3000, mime,
                thumburl = $"https://thumb.wikimedia.org/commons/thumb/{id}.jpg", url = $"https://upload.wikimedia.org/commons/{id}.jpg",
                descriptionurl = $"https://commons.wikimedia.org/wiki/{id}",
                extmetadata = new
                {
                    LicenseShortName = new { value = license }, AttributionRequired = new { value = attribution }, Restrictions = new { value = restrictions },
                    Artist = new { value = "<a href=\"//x\">Lan &amp; Minh</a>" },
                },
            },
        },
    };

    private static readonly object[] All =
    [
        Page(2, 102, "File:Mountain lake.jpg", "CC0"),
        Page(1, 101, "File:Sunrise.over the hills.jpg", "Public domain"),
        Page(3, 103, "File:A famous person.jpg", "Public domain", restrictions: "personality"),
        Page(4, 104, "File:Named author.jpg", "CC BY-SA 4.0", attribution: "true"),
        Page(5, 105, "File:Scan.tiff", "CC0", mime: "image/tiff"),
    ];

    private sealed class Handler(FakeWikimedia owner) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            lock (owner.Asked) owner.Asked.Add(uri);
            if (uri.Host != "commons.wikimedia.org")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Picture) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } } });
            var query = HttpUtility.ParseQueryString(uri.Query);
            object answer;
            if (query["pageids"] is { } id)
                answer = new { query = new { pages = All.Where(p => JsonSerializer.Serialize(p).Contains($"\"pageid\":{id},")) } };
            else if (owner.Busy > 0)
            {
                owner.Busy--;
                answer = new { error = new { code = "cirrussearch-too-busy-error" } };
            }
            else answer = new { @continue = new { gsroffset = 24 }, query = new { pages = All } };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(answer), Encoding.UTF8, "application/json") });
        }
    }
}
