using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.RegularExpressions;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Textures;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace OsuReplayTourney;

/// <summary>
/// Resolves osu! player avatars from replay usernames (zero auth / no API key needed)
/// via https://osu.ppy.sh/users/{username} -> userId -> https://a.ppy.sh/{userId},
/// caching downloaded images locally in %APPDATA%\osu-replay-tourney\avatars\.
/// </summary>
public static class PlayerAvatarCache
{
    private static readonly HttpClient http = CreateHttpClient();
    private static readonly ConcurrentDictionary<string, Task<byte[]?>> byteTasks = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string cacheDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "osu-replay-tourney",
        "avatars");

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = true };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("OsuReplayViewer/1.0");
        return client;
    }

    public static async Task<Texture?> FetchAvatarTextureAsync(string username, IRenderer renderer)
    {
        if (string.IsNullOrWhiteSpace(username) || username == "(Unknown)")
            return null;

        byte[]? bytes = await GetAvatarBytesAsync(username.Trim());
        if (bytes == null || bytes.Length < 64)
            return null;

        try
        {
            using var ms = new MemoryStream(bytes);
            var img = Image.Load<Rgba32>(ms);
            var upload = new TextureUpload(img);
            var tex = renderer.CreateTexture(upload.Width, upload.Height);
            tex.SetData(upload);
            return tex;
        }
        catch
        {
            return null;
        }
    }

    private static Task<byte[]?> GetAvatarBytesAsync(string username)
    {
        return byteTasks.GetOrAdd(username, u => Task.Run(() => DownloadOrReadCacheAsync(u)));
    }

    private static async Task<byte[]?> DownloadOrReadCacheAsync(string username)
    {
        try
        {
            Directory.CreateDirectory(cacheDir);
            string safe = Regex.Replace(username.ToLowerInvariant(), @"[^a-z0-9_\-]", "_");
            string file = Path.Combine(cacheDir, $"{safe}.avatar");

            if (File.Exists(file))
            {
                var info = new FileInfo(file);
                if (info.Length > 64 && (DateTime.UtcNow - info.LastWriteTimeUtc).TotalDays < 14)
                    return await File.ReadAllBytesAsync(file);
            }

            string? avatarUrl = await OsuOAuthClient.LookupUserAvatarUrlAsync(username);

            // Fallback when not signed into osu! API v2 yet: resolve username -> userId via public profile redirect
            if (string.IsNullOrEmpty(avatarUrl))
            {
                string userUrl = $"https://osu.ppy.sh/users/{Uri.EscapeDataString(username)}";
                using var resp = await http.GetAsync(userUrl, HttpCompletionOption.ResponseHeadersRead);
                if (!resp.IsSuccessStatusCode)
                    return null;

                string? finalUri = resp.RequestMessage?.RequestUri?.ToString();
                string? userId = null;

                if (!string.IsNullOrEmpty(finalUri))
                {
                    var mId = Regex.Match(finalUri, @"/users/(\d+)");
                    if (mId.Success)
                        userId = mId.Groups[1].Value;
                }

                if (string.IsNullOrEmpty(userId))
                {
                    string html = await resp.Content.ReadAsStringAsync();
                    var mAv = Regex.Match(html, @"https://a\.ppy\.sh/(\d+)[^""'\\]*");
                    if (mAv.Success)
                        avatarUrl = mAv.Value;
                }
                else
                {
                    avatarUrl = $"https://a.ppy.sh/{userId}";
                }
            }

            if (string.IsNullOrEmpty(avatarUrl))
                return null;

            // 2. Download avatar bytes
            using var avResp = await http.GetAsync(avatarUrl);
            if (!avResp.IsSuccessStatusCode)
                return null;

            byte[] data = await avResp.Content.ReadAsByteArrayAsync();
            if (data.Length < 64)
                return null;

            try { await File.WriteAllBytesAsync(file, data); } catch { }
            return data;
        }
        catch
        {
            return null;
        }
    }
}
