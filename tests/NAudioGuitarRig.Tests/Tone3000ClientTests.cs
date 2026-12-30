using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NAudioGuitarRig.Tone3000;
using NUnit.Framework;

namespace NAudioGuitarRig.Tests;

/// <summary>Runs the real client, including its callback server, against stand-ins for TONE3000 and the browser.</summary>
[TestFixture]
public class Tone3000ClientTests
{
    private string folder = "";

    [SetUp]
    public void MakeFolder() => folder = Directory.CreateTempSubdirectory("GuitarRigTones").FullName;

    [TearDown]
    public void DeleteFolder() => Directory.Delete(folder, true);

    [Test]
    public async Task ChoosesAndDownloadsATone()
    {
        var site = new FakeSite();
        var library = new ToneLibrary(folder);
        var client = MakeClient(site, library, q => $"code=abc&state={q["state"]}&tone_id=42");

        var pack = (await client.ChooseAsync(ToneKind.Amp, Limit()))!;
        Assert.That(pack.Tone.Title, Is.EqualTo("Loud ../ Amp"));
        Assert.That(pack.Tone.User!.Username, Is.EqualTo("someone"));
        Assert.That(pack.Models.Select(m => m.Name), Is.EqualTo(new[] { "Clean", "Dirty" }));
        Assert.That(site.Authorize["gears"], Is.EqualTo("amp_amp-cab"));

        var path = await client.DownloadAsync(pack, pack.Models[1], Limit());
        Assert.That(File.ReadAllText(path), Is.EqualTo("model 8"));
        Assert.That(Path.GetFullPath(path), Does.StartWith(Path.GetFullPath(folder)).And.EndWith("8.nam"));
        await client.DownloadPicturesAsync(pack.Tone, Limit());
        Assert.That(File.ReadAllText(library.ImagePathOf(pack.Tone)), Is.EqualTo("picture"));
        Assert.That(site.TokenSentElsewhere, Is.False);

        // As after a restart
        var found = new ToneLibrary(folder).Load().Single();
        Assert.That(found.Tone.Title, Is.EqualTo(pack.Tone.Title));
        Assert.That(library.Has(found.Tone, found.Models[1]) && !library.Has(found.Tone, found.Models[0]));
        var requests = site.Requests;
        await MakeClient(site, library, _ => throw new AssertionException("no need for the browser")).DownloadAsync(found, found.Models[1], Limit());
        Assert.That(site.Requests, Is.EqualTo(requests), "already downloaded");
    }

    [Test]
    public async Task DeletesAToneButNothingElse()
    {
        var library = new ToneLibrary(folder);
        var client = MakeClient(new FakeSite(), library, q => $"code=abc&state={q["state"]}&tone_id=42");
        var pack = (await client.ChooseAsync(ToneKind.Amp, Limit()))!;
        await client.DownloadPicturesAsync(pack.Tone, Limit());
        await client.DownloadAsync(pack, pack.Models[0], Limit());
        var path = await client.DownloadAsync(pack, pack.Models[1], Limit());
        var other = pack with { Tone = pack.Tone with { Id = 43 } };
        library.SaveDetails(other);
        ToneLibrary.SaveFile(library.PathOf(other.Tone, other.Models[0]), [1]);
        Assert.That(library.CountModels(pack), Is.EqualTo(2));

        library.Delete(pack);
        Assert.That(Directory.Exists(Path.GetDirectoryName(path)), Is.False);
        Assert.That(library.Load().Single().Tone.Id, Is.EqualTo(43));
        Assert.DoesNotThrow(() => library.Delete(pack), "already gone");

        var notes = Path.Combine(Path.GetDirectoryName(library.PathOf(other.Tone, other.Models[0]))!, "my notes.txt");
        File.WriteAllText(notes, "mine");
        library.Delete(other);
        Assert.That(library.Load(), Is.Empty);
        Assert.That(File.Exists(notes), "the user's own file");
    }

    [Test]
    public async Task SignsInAgainForAnotherModelAfterARestart()
    {
        var site = new FakeSite();
        var pack = (await MakeClient(site, new ToneLibrary(folder), q => $"code=abc&state={q["state"]}&tone_id=42").ChooseAsync(ToneKind.Amp, Limit()))!;
        var later = MakeClient(site, new ToneLibrary(folder), q => $"code=abc&state={q["state"]}&tone_id={q["tone_id"]}");
        Assert.That(File.ReadAllText(await later.DownloadAsync(pack, pack.Models[0], Limit())), Is.EqualTo("model 7"));
        Assert.That(site.Authorize["prompt"], Is.EqualTo("load_tone"));
    }

    [Test]
    public async Task RenewsAnExpiredToken()
    {
        var site = new FakeSite();
        var client = MakeClient(site, new ToneLibrary(folder), q => $"code=abc&state={q["state"]}&tone_id=42");
        var pack = (await client.ChooseAsync(ToneKind.Amp, Limit()))!;
        site.Token = "second";
        await client.DownloadAsync(pack, pack.Models[0], Limit());
        site.Token = "third";
        site.RefuseRefresh = true;
        Assert.ThrowsAsync<Tone3000Exception>(() => client.DownloadAsync(pack, pack.Models[1], Limit()));
        Assert.That(client.IsSignedIn, Is.False);
    }

    [Test]
    public async Task ClosingThePageChoosesNothing()
    {
        var client = MakeClient(new FakeSite(), new ToneLibrary(folder), q => $"canceled=true&state={q["state"]}");
        Assert.That(await client.ChooseAsync(ToneKind.Cabinet, Limit()), Is.Null);
    }

    [Test]
    public void IgnoresCallbacksItDidNotAskFor()
    {
        var site = new FakeSite();
        var client = MakeClient(site, new ToneLibrary(folder), _ => "code=evil&state=wrong&tone_id=42");
        using var soon = new CancellationTokenSource(700);
        Assert.CatchAsync<OperationCanceledException>(() => client.ChooseAsync(ToneKind.Amp, soon.Token));
        Assert.That(site.Landing, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(client.IsSignedIn, Is.False);
    }

    [Test]
    public void ReportsProblemsInWords()
    {
        var site = new FakeSite { Failure = HttpStatusCode.TooManyRequests };
        var client = MakeClient(site, new ToneLibrary(folder), q => $"code=abc&state={q["state"]}&tone_id=42");
        Assert.That(Assert.ThrowsAsync<Tone3000Exception>(() => client.ChooseAsync(ToneKind.Amp, Limit()))!.Message, Does.Contain("busy"));
        var refused = MakeClient(new FakeSite(), new ToneLibrary(folder), q => $"error=server_error&state={q["state"]}");
        Assert.ThrowsAsync<Tone3000Exception>(() => refused.ChooseAsync(ToneKind.Amp, Limit()));
    }

    [Test]
    public void DamagedDetailsAreSkipped()
    {
        foreach (var (name, text) in new[] { ("1", "{ half"), ("2", "{}"), ("3", "null") })
        {
            Directory.CreateDirectory(Path.Combine(folder, name));
            File.WriteAllText(Path.Combine(folder, name, "tone.json"), text);
        }
        Assert.That(new ToneLibrary(folder).Load(), Is.Empty);
        Assert.That(new ToneLibrary(Path.Combine(folder, "missing")).Load(), Is.Empty);
    }

    private static CancellationToken Limit() => new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token;

    private static Tone3000Client MakeClient(FakeSite site, ToneLibrary library, Func<Dictionary<string, string>, string> answer) => new(new HttpClient(site), library, address =>
        {
            Assert.That(address.Host, Is.EqualTo("www.tone3000.com"));
            site.Authorize = Parse(address.Query.TrimStart('?'));
            var redirect = $"{site.Authorize["redirect_uri"]}?{answer(site.Authorize)}";
            _ = Task.Run(async () =>
            {
                using var browser = new HttpClient();
                site.Landing = (await browser.GetAsync(redirect)).StatusCode;
            });
        });

    private static Dictionary<string, string> Parse(string form) =>
        form.Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => WebUtility.UrlDecode(p[1]));

    private sealed class FakeSite : HttpMessageHandler
    {
        public Dictionary<string, string> Authorize { get; set; } = [];
        public HttpStatusCode Landing { get; set; }
        public HttpStatusCode? Failure { get; init; }
        public string Token { get; set; } = "first";
        public bool RefuseRefresh { get; set; }
        public bool TokenSentElsewhere { get; private set; }
        public int Requests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            Requests++;
            var address = request.RequestUri!;
            if (address.Host != "www.tone3000.com")
            {
                TokenSentElsewhere |= request.Headers.Authorization != null;
                return Text("picture");
            }
            if (address.AbsolutePath == "/api/v1/oauth/token")
            {
                var form = Parse(await request.Content!.ReadAsStringAsync(cancellation));
                if (form["grant_type"] == "authorization_code")
                {
                    var hash = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"])));
                    if (form["code"] != "abc" || form["redirect_uri"] != Authorize["redirect_uri"]
                        || hash.TrimEnd('=').Replace('+', '-').Replace('/', '_') != Authorize["code_challenge"])
                        return new HttpResponseMessage(HttpStatusCode.BadRequest);
                }
                else if (RefuseRefresh || form["refresh_token"] != "again")
                {
                    return new HttpResponseMessage(HttpStatusCode.BadRequest);
                }
                return Text($$"""{"access_token":"{{Token}}","refresh_token":"again","token_type":"bearer","expires_in":3600}""");
            }
            if (request.Headers.Authorization?.ToString() != "Bearer " + Token)
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            if (Failure is { } failure)
                return new HttpResponseMessage(failure);
            return address.AbsolutePath switch
            {
                "/api/v1/tones/42" => Text("""
                    {"id":42,"title":"Loud ../ Amp","description":null,"gear":"amp-cab","format":"nam","license":"cc-by","url":"https://www.tone3000.com/tones/42",
                    "images":["https://pictures.example/1"],"user":{"id":1,"username":"someone","avatar_url":null},"extra":[1]}
                    """),
                // The second address is on another site, which must not be given the token.
                "/api/v1/models" => Text("""
                    {"data":[{"id":7,"tone_id":42,"name":"Clean","model_url":"https://www.tone3000.com/files/7.nam"},
                    {"id":8,"name":"Dirty","model_url":"https://elsewhere.example/files/8.nam"}],"page":1}
                    """),
                "/files/7.nam" => Text("model 7"),
                "/files/8.nam" => Text("model 8"),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }

        private static HttpResponseMessage Text(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text) };
    }
}
