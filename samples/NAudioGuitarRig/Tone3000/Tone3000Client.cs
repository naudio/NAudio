using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NAudioGuitarRig.Tone3000;

/// <summary>
/// Lets the user choose a tone from tone3000.com and downloads it. Signing in, browsing and
/// choosing all happen on their site, in the user's own browser. See https://www.tone3000.com/api.
/// </summary>
/// <remarks>
/// The access token is only kept in memory. The browser remembers the user, so signing in
/// again after a restart takes a moment, and there is no secret on disk to protect.
/// </remarks>
public sealed class Tone3000Client
{
    /// <summary>
    /// Says which app is asking. It isn't a secret, but it belongs to this sample: get your
    /// own from the settings page at tone3000.com if you build on this code.
    /// </summary>
    private const string PublishableKey = "t3k_pub_LXLR6e26apDCUamWzPUfmjJcoP9tL45v";

    private const string Architecture = "2"; // the current generation of NAM captures
    private const int MostBytes = 64 * 1024 * 1024;

    private static readonly Uri Origin = new("https://www.tone3000.com");
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly HttpClient http;
    private readonly ToneLibrary library;
    private readonly Action<Uri> openBrowser;
    private Tokens? tokens;
    private DateTime tokensExpire;

    public Tone3000Client(HttpClient http, ToneLibrary library, Action<Uri> openBrowser)
    {
        this.http = http;
        this.library = library;
        this.openBrowser = openBrowser;
        http.MaxResponseContentBufferSize = MostBytes;
    }

    public bool IsSignedIn => tokens != null;

    /// <summary>Opens TONE3000 in the browser and waits for a choice. Returns null if the user closes it without one.</summary>
    public async Task<TonePack?> ChooseAsync(ToneKind kind, CancellationToken cancellation)
    {
        var id = await AuthorizeAsync(kind, null, cancellation);
        if (id == null)
            return null;
        var tone = await GetAsync<Tone>($"/api/v1/tones/{id}?architecture={Architecture}", cancellation);
        var models = await GetAsync<ModelPage>($"/api/v1/models?tone_id={id}&architecture={Architecture}&page_size=100", cancellation);
        if (tone.Format is not ("nam" or "ir"))
            throw new Tone3000Exception($"The rig can't play this kind of tone ({tone.FormatLabel}).");
        if (models.Data is not { Count: > 0 } list)
            throw new Tone3000Exception("This tone has no files that the rig can play.");
        return new TonePack(tone, list);
    }

    /// <summary>Downloads a model, unless it is already here, and returns its path.</summary>
    public async Task<string> DownloadAsync(TonePack pack, ToneModel model, CancellationToken cancellation)
    {
        var path = library.PathOf(pack.Tone, model);
        if (!File.Exists(path))
        {
            if (!IsSignedIn)
            {
                // Chosen before the last restart. This page goes straight back to the rig if the tone is still there.
                var id = await AuthorizeAsync(pack.Tone.IsImpulseResponse ? ToneKind.Cabinet : ToneKind.Amp, pack.Tone.Id, cancellation);
                if (id != pack.Tone.Id)
                    throw new Tone3000Exception("That tone wasn't available. Browse TONE3000 to choose another.");
            }
            // The token must only ever go to TONE3000, whatever address the model gives.
            if (!Uri.TryCreate(Origin, model.ModelUrl, out var address) || model.ModelUrl == null)
                throw new Tone3000Exception("TONE3000 gave no address for this file.");
            using var response = await SendAsync(address.PathAndQuery, cancellation);
            ToneLibrary.SaveFile(path, await response.Content.ReadAsByteArrayAsync(cancellation));
        }
        library.SaveDetails(pack);
        return path;
    }

    /// <summary>Downloads the pictures that go with a tone. They are only decoration, so failing to get one is fine.</summary>
    public async Task DownloadPicturesAsync(Tone tone, CancellationToken cancellation)
    {
        await Task.WhenAll(
            SavePicture(tone.Images is { Count: > 0 } images ? images[0] : null, library.ImagePathOf(tone)),
            SavePicture(tone.User?.AvatarUrl, library.AvatarPathOf(tone)));

        async Task SavePicture(string? url, string path)
        {
            if (File.Exists(path) || !Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps)
                return;
            try
            {
                ToneLibrary.SaveFile(path, await http.GetByteArrayAsync(address, cancellation));
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException
                || (ex is OperationCanceledException && !cancellation.IsCancellationRequested))
            {
            }
        }
    }

    /// <summary>Signs in through the browser, and returns the tone the user chose, or null if they closed the page.</summary>
    private async Task<long?> AuthorizeAsync(ToneKind kind, long? toneId, CancellationToken cancellation)
    {
        // PKCE: only the hash goes through the browser, so nobody else can use the code it brings back.
        var verifier = RandomText();
        var state = RandomText();
        using var callback = new BrowserCallback();
        var query = new Dictionary<string, string>
        {
            ["client_id"] = PublishableKey,
            ["redirect_uri"] = callback.RedirectUri,
            ["response_type"] = "code",
            ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256",
            ["state"] = state,
            ["prompt"] = toneId == null ? "select_tone" : "load_tone",
            ["gears"] = kind == ToneKind.Amp ? "amp_amp-cab" : "cab",
            ["format"] = kind == ToneKind.Amp ? "nam" : "ir",
            ["menubar"] = "true",
            ["preview"] = "true",
        };
        if (kind == ToneKind.Amp)
            query["architecture"] = Architecture;
        if (toneId is { } wanted)
            query["tone_id"] = wanted.ToString(CultureInfo.InvariantCulture);
        openBrowser(new Uri(Origin, "/api/v1/oauth/authorize?" + string.Join('&', query.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"))));

        var result = await callback.WaitAsync(state, cancellation);
        if (result.TryGetValue("code", out var code))
        {
            var renewed = await RequestTokensAsync(new()
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["code_verifier"] = verifier,
                ["redirect_uri"] = callback.RedirectUri,
            }, cancellation);
            if (!renewed)
                throw new Tone3000Exception("TONE3000 didn't accept the sign-in. Please try again.");
        }
        if (result.GetValueOrDefault("canceled") == "true" || result.GetValueOrDefault("error") == "access_denied")
            return null;
        if (result.TryGetValue("error", out var error))
            throw new Tone3000Exception("TONE3000 reported a problem: " + error);
        return long.TryParse(result.GetValueOrDefault("tone_id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    /// <summary>Returns false, and forgets the old tokens, if TONE3000 refuses.</summary>
    private async Task<bool> RequestTokensAsync(Dictionary<string, string> fields, CancellationToken cancellation)
    {
        fields["client_id"] = PublishableKey;
        using var content = new FormUrlEncodedContent(fields);
        using var response = await ReachAsync(() => http.PostAsync(new Uri(Origin, "/api/v1/oauth/token"), content, cancellation), cancellation);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
        {
            tokens = null;
            return false;
        }
        Check(response);
        tokens = await ReadAsync<Tokens>(response, cancellation);
        tokensExpire = DateTime.UtcNow.AddSeconds(tokens.ExpiresIn - 60);
        return true;
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken cancellation)
    {
        using var response = await SendAsync(path, cancellation);
        return await ReadAsync<T>(response, cancellation);
    }

    private async Task<HttpResponseMessage> SendAsync(string path, CancellationToken cancellation)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (tokens != null && (attempt > 0 || DateTime.UtcNow > tokensExpire))
                await RequestTokensAsync(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = tokens.RefreshToken ?? "" }, cancellation);
            if (tokens == null)
                throw new Tone3000Exception("Your TONE3000 sign-in has ended. Please browse again.");
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Origin, path));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            var response = await ReachAsync(() => http.SendAsync(request, cancellation), cancellation);
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                response.Dispose();
                continue;
            }
            try
            {
                Check(response);
                return response;
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }
    }

    private static async Task<HttpResponseMessage> ReachAsync(Func<Task<HttpResponseMessage>> send, CancellationToken cancellation)
    {
        try
        {
            return await send();
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellation.IsCancellationRequested))
        {
            throw new Tone3000Exception("Could not reach TONE3000. Check your internet connection.");
        }
    }

    private static void Check(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
            return;
        throw new Tone3000Exception(response.StatusCode switch
        {
            HttpStatusCode.TooManyRequests => "TONE3000 is busy. Wait a minute and try again.",
            HttpStatusCode.NotFound => "That tone is no longer on TONE3000.",
            _ => $"TONE3000 reported a problem (HTTP {(int)response.StatusCode}).",
        });
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellation)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(await response.Content.ReadAsByteArrayAsync(cancellation), Json) ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new Tone3000Exception("TONE3000 sent an answer that the rig doesn't understand.");
        }
    }

    private static string RandomText() => Base64Url(RandomNumberGenerator.GetBytes(32));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record Tokens(string AccessToken, string? RefreshToken, double ExpiresIn);

    private sealed record ModelPage(IReadOnlyList<ToneModel>? Data);
}
