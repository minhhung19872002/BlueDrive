using System.Net;
using System.Security.Cryptography;
using System.Text;
using BlueDrive.Api.Wopi;

namespace BlueDrive.IntegrationTests.Infrastructure;

/// <summary>
/// BlueOffice as BlueDrive's WOPI client (BlueOffice docs/wopi-bluedrive.md): serves its discovery (actions per extension, proof keys
/// with an old one after a rotation) and signs the calls it makes to the files endpoint (contract 6).
/// </summary>
public sealed class FakeBlueOffice
{
    public const string DiscoveryUrl = "https://office.blue.test/hosting/discovery";
    public const string FilesBaseUrl = "http://localhost/api/v1/wopi/files";

    public RSA Proof { get; private set; } = RSA.Create(2048);
    public RSA? OldProof { get; private set; }
    public int DiscoveryReads;

    /// <summary>A new proof key; the one in use becomes the old one (contract 6, "Xoay khoá").</summary>
    public void Rotate()
    {
        OldProof = Proof;
        Proof = RSA.Create(2048);
    }

    public HttpMessageHandler CreateHandler() => new Handler(this);

    public string Discovery()
    {
        static string Attrs(RSA? k, string prefix)
        {
            if (k is null) return "";
            var p = k.ExportParameters(false);
            return $" {prefix}modulus=\"{Convert.ToBase64String(p.Modulus!)}\" {prefix}exponent=\"{Convert.ToBase64String(p.Exponent!)}\"";
        }
        var action = (string app, string name, string ext) =>
            $"<action name=\"{name}\" ext=\"{ext}\" urlsrc=\"https://office.blue.test/edit?action={name}&amp;&lt;ui=UI_LLCC&amp;&gt;\" />";
        return "<wopi-discovery><net-zone name=\"external-https\">"
            + "<app name=\"BlueDoc\">" + action("BlueDoc", "view", "docx") + action("BlueDoc", "edit", "docx") + action("BlueDoc", "editnew", "docx")
            + action("BlueDoc", "view", "odt") + "</app>"
            + "<app name=\"BlueSheet\">" + action("BlueSheet", "view", "xlsx") + action("BlueSheet", "edit", "xlsx") + "</app>"
            + "</net-zone><proof-key" + Attrs(Proof, "") + Attrs(OldProof, "old") + " /></wopi-discovery>";
    }

    /// <summary>A call to the files endpoint as BlueOffice makes it: the token in the query, the proof headers.</summary>
    public HttpRequestMessage Request(HttpMethod method, string pathAfterFiles, string token, RSA? signWith = null, DateTime? at = null)
    {
        var url = $"{FilesBaseUrl}/{pathAfterFiles}?access_token={Uri.EscapeDataString(token)}";
        var ticks = (at ?? DateTime.UtcNow).Ticks;
        var data = WopiDiscovery.ProofData(token, url, ticks);
        var proof = Convert.ToBase64String((signWith ?? Proof).SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        var r = new HttpRequestMessage(method, url);
        r.Headers.Add("X-WOPI-TimeStamp", ticks.ToString());
        r.Headers.Add("X-WOPI-Proof", proof);
        r.Headers.Add("X-WOPI-ProofOld", proof);
        return r;
    }

    private sealed class Handler(FakeBlueOffice office) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsoluteUri != DiscoveryUrl) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            Interlocked.Increment(ref office.DiscoveryReads);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(office.Discovery(), Encoding.UTF8, "application/xml") });
        }
    }
}
