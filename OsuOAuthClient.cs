using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace OsuReplayTourney;

public class OsuOAuthSession
{
    public string AccessToken { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
    public int UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string AvatarUrl { get; set; } = string.Empty;
    public string ProxyUrlUsed { get; set; } = string.Empty;
}

/// <summary>
/// Desktop OAuth 2.0 Authorization Code client for osu! API v2.
/// Keeps zero client_secret in the binary by exchanging authorization codes & refresh tokens
/// through a lightweight Cloudflare Worker proxy (see oauth-proxy/).
/// </summary>
public static class OsuOAuthClient
{
    public const string CallbackPrefix = "http://127.0.0.1:7270/";
    public const string CallbackRedirectUri = "http://127.0.0.1:7270/";

    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly SemaphoreSlim refreshLock = new(1, 1);

    private static readonly string sessionPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "osu-replay-tourney",
        "oauth_session.json");

    private static OsuOAuthSession? currentSession;
    private static bool sessionLoaded;

    public static OsuOAuthSession? CurrentSession
    {
        get
        {
            if (!sessionLoaded)
                LoadSession();
            return currentSession;
        }
    }

    public static bool IsLoggedIn => CurrentSession != null && !string.IsNullOrEmpty(CurrentSession.AccessToken);

    private static void LoadSession()
    {
        sessionLoaded = true;
        try
        {
            if (File.Exists(sessionPath))
            {
                var s = JsonConvert.DeserializeObject<OsuOAuthSession>(File.ReadAllText(sessionPath));
                if (s != null && !string.IsNullOrEmpty(s.AccessToken))
                    currentSession = s;
            }
        }
        catch { }
    }

    private static void SaveSession(OsuOAuthSession session)
    {
        currentSession = session;
        sessionLoaded = true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(sessionPath)!);
            File.WriteAllText(sessionPath, JsonConvert.SerializeObject(session, Formatting.Indented));
        }
        catch { }
    }

    public static void Logout()
    {
        currentSession = null;
        sessionLoaded = true;
        try
        {
            if (File.Exists(sessionPath))
                File.Delete(sessionPath);
        }
        catch { }
    }

    public static string NormalizeProxyUrl(string? raw)
    {
        string url = (raw ?? string.Empty).Trim().TrimEnd('/');
        return url;
    }

    public static bool IsValidProxyUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;
        return uri.Scheme == Uri.UriSchemeHttps
               || (uri.Scheme == Uri.UriSchemeHttp && (uri.Host == "127.0.0.1" || uri.Host == "localhost"));
    }

    public static async Task<OsuOAuthSession> LoginAsync(string rawProxyUrl, Action<string>? onStatus = null, CancellationToken ct = default)
    {
        string proxyUrl = NormalizeProxyUrl(rawProxyUrl);
        if (!IsValidProxyUrl(proxyUrl))
            throw new InvalidOperationException("Enter a valid https:// OAuth proxy Worker URL first (see oauth-proxy/README.md).");

        onStatus?.Invoke("Connecting to OAuth proxy...");
        string configJson = await http.GetStringAsync($"{proxyUrl}/config", ct);
        var cfg = JObject.Parse(configJson);
        string? clientId = cfg["client_id"]?.ToString();
        if (string.IsNullOrWhiteSpace(clientId))
            throw new InvalidOperationException("OAuth proxy did not return a valid client_id.");

        string state = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        string authUrl =
            "https://osu.ppy.sh/oauth/authorize" +
            $"?client_id={Uri.EscapeDataString(clientId)}" +
            $"&redirect_uri={Uri.EscapeDataString(CallbackRedirectUri)}" +
            "&response_type=code" +
            "&scope=public%20identify" +
            $"&state={Uri.EscapeDataString(state)}";

        using var listener = new HttpListener();
        listener.Prefixes.Add(CallbackPrefix);
        listener.Start();

        try
        {
            onStatus?.Invoke("Opening browser — click Authorize on osu.ppy.sh...");
            Process.Start(new ProcessStartInfo(authUrl) { UseShellExecute = true });

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(3));

            var contextTask = listener.GetContextAsync();
            var completed = await Task.WhenAny(contextTask, Task.Delay(Timeout.Infinite, timeoutCts.Token));
            if (completed != contextTask)
                throw new TimeoutException("Authorization timed out. Please try logging in again.");

            var ctx = await contextTask;
            var query = ctx.Request.QueryString;
            string? error = query["error"];
            string? returnedState = query["state"];
            string? code = query["code"];

            if (!string.IsNullOrEmpty(error))
            {
                await WriteHtmlResponseAsync(ctx.Response, false, "Authorization cancelled", "You can close this tab and return to ReplayViewer.");
                throw new InvalidOperationException($"osu! authorization declined: {error}");
            }

            if (string.IsNullOrEmpty(code) || !string.Equals(returnedState, state, StringComparison.Ordinal))
            {
                await WriteHtmlResponseAsync(ctx.Response, false, "Invalid callback", "State mismatch or missing code. Close this tab and try again.");
                throw new InvalidOperationException("Invalid OAuth callback (state mismatch or missing authorization code).");
            }

            await WriteHtmlResponseAsync(ctx.Response, true, "Login Successful", "ReplayViewer (tourney style) is now connected to osu! API v2. You can close this tab.");

            onStatus?.Invoke("Exchanging authorization code...");
            string payload = JsonConvert.SerializeObject(new
            {
                code,
                redirect_uri = CallbackRedirectUri,
            });
            using var tokenContent = new StringContent(payload, Encoding.UTF8, "application/json");
            using var tokenResp = await http.PostAsync($"{proxyUrl}/token", tokenContent, ct);
            string tokenBody = await tokenResp.Content.ReadAsStringAsync(ct);
            if (!tokenResp.IsSuccessStatusCode)
                throw new InvalidOperationException($"Token exchange failed ({(int)tokenResp.StatusCode}): {tokenBody}");

            var tokenObj = JObject.Parse(tokenBody);
            string accessToken = tokenObj["access_token"]?.ToString() ?? string.Empty;
            string refreshToken = tokenObj["refresh_token"]?.ToString() ?? string.Empty;
            int expiresIn = tokenObj["expires_in"]?.Value<int>() ?? 86400;

            if (string.IsNullOrEmpty(accessToken))
                throw new InvalidOperationException("OAuth proxy returned an empty access_token.");

            onStatus?.Invoke("Fetching osu! profile...");
            using var meReq = new HttpRequestMessage(HttpMethod.Get, "https://osu.ppy.sh/api/v2/me");
            meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var meResp = await http.SendAsync(meReq, ct);
            string meBody = await meResp.Content.ReadAsStringAsync(ct);
            if (!meResp.IsSuccessStatusCode)
                throw new InvalidOperationException($"Failed to fetch /api/v2/me ({(int)meResp.StatusCode}).");

            var meObj = JObject.Parse(meBody);
            var session = new OsuOAuthSession
            {
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                ExpiresAtUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 60)),
                UserId = meObj["id"]?.Value<int>() ?? 0,
                Username = meObj["username"]?.ToString() ?? string.Empty,
                AvatarUrl = meObj["avatar_url"]?.ToString() ?? string.Empty,
                ProxyUrlUsed = proxyUrl,
            };

            SaveSession(session);
            return session;
        }
        finally
        {
            try { listener.Stop(); } catch { }
        }
    }

    public static async Task<string?> GetValidAccessTokenAsync(string? configuredProxyUrl = null)
    {
        var session = CurrentSession;
        if (session == null || string.IsNullOrEmpty(session.AccessToken))
            return null;

        if (DateTime.UtcNow < session.ExpiresAtUtc)
            return session.AccessToken;

        string proxyUrl = NormalizeProxyUrl(!string.IsNullOrWhiteSpace(configuredProxyUrl) ? configuredProxyUrl : session.ProxyUrlUsed);
        if (string.IsNullOrEmpty(session.RefreshToken) || !IsValidProxyUrl(proxyUrl))
            return null;

        await refreshLock.WaitAsync();
        try
        {
            if (currentSession != null && DateTime.UtcNow < currentSession.ExpiresAtUtc)
                return currentSession.AccessToken;

            string payload = JsonConvert.SerializeObject(new { refresh_token = session.RefreshToken });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var resp = await http.PostAsync($"{proxyUrl}/refresh", content);
            if (!resp.IsSuccessStatusCode)
                return null;

            var obj = JObject.Parse(await resp.Content.ReadAsStringAsync());
            string newAccess = obj["access_token"]?.ToString() ?? string.Empty;
            string newRefresh = obj["refresh_token"]?.ToString() ?? session.RefreshToken;
            int expiresIn = obj["expires_in"]?.Value<int>() ?? 86400;
            if (string.IsNullOrEmpty(newAccess))
                return null;

            session.AccessToken = newAccess;
            session.RefreshToken = newRefresh;
            session.ExpiresAtUtc = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 60));
            session.ProxyUrlUsed = proxyUrl;
            SaveSession(session);
            return newAccess;
        }
        catch
        {
            return null;
        }
        finally
        {
            refreshLock.Release();
        }
    }

    /// <summary>
    /// Looks up a player's official avatar URL via osu! API v2 when signed in.
    /// Returns null when not logged in or on API failure so callers can fall back cleanly.
    /// </summary>
    public static async Task<string?> LookupUserAvatarUrlAsync(string username, string? configuredProxyUrl = null)
    {
        string? token = await GetValidAccessTokenAsync(configuredProxyUrl);
        if (string.IsNullOrEmpty(token))
            return null;

        try
        {
            string url = $"https://osu.ppy.sh/api/v2/users/@{Uri.EscapeDataString(username)}?key=username";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var resp = await http.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
                return null;

            var obj = JObject.Parse(await resp.Content.ReadAsStringAsync());
            return obj["avatar_url"]?.ToString();
        }
        catch
        {
            return null;
        }
    }

    private static async Task WriteHtmlResponseAsync(HttpListenerResponse response, bool ok, string title, string message)
    {
        string accent = ok ? "#66DD88" : "#FF5E7E";
        string html =
            "<!doctype html><html><head><meta charset=\"utf-8\"><title>" + WebUtility.HtmlEncode(title) + "</title>" +
            "<style>body{margin:0;height:100vh;display:flex;align-items:center;justify-content:center;background:#111216;color:#fff;font-family:system-ui,-apple-system,sans-serif;}" +
            ".card{max-width:440px;padding:32px;background:#1A1C22;border-top:3px solid " + accent + ";text-align:center;}" +
            "h1{margin:0 0 10px;font-size:22px;color:" + accent + ";}p{margin:0;color:#C8CDD6;font-size:14px;line-height:1.5;}</style></head>" +
            "<body><div class=\"card\"><h1>" + WebUtility.HtmlEncode(title) + "</h1><p>" + WebUtility.HtmlEncode(message) + "</p></div></body></html>";
        byte[] buf = Encoding.UTF8.GetBytes(html);
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = buf.Length;
        await response.OutputStream.WriteAsync(buf);
        response.OutputStream.Close();
    }
}
