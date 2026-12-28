using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OWHudVisualizer.Services;

/// <summary>
/// Searches iTunes (default + US store + album search) and Deezer for crisp 1000x1000 HD square
/// album covers, replacing low-res or watermarked SMTC thumbnails (like Spotify's bottom banner).
/// </summary>
public class HdArtworkService : IDisposable
{
    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(5)
    };

    private readonly ConcurrentDictionary<string, (byte[] Bytes, string Mime)?> _cache = new();

    private static readonly Regex ItunesSizeRegex = new(@"\d+x\d+(bb)?\.(jpg|png)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StripTopic = new(@"\s*-\s*Topic\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StripVevo = new(@"\s*VEVO\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StripBracketsTag = new(@"\s*[\(\[][^\)\]]*\b(official|video|audio|lyrics?|remaster(ed)?|visuali[sz]er|hd|hq|4k|mv|live|explicit|clean|version|edit|radio|slowed|reverb|sped\s*up)\b[^\)\]]*[\)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StripFeatBrackets = new(@"\s*[\(\[]\s*(feat|ft|with)\.?\s*[^\)\]]*[\)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StripFeatInline = new(@"\s+\b(feat|ft)\.?\s+.*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ArtistSplitter = new(@",|&|;|\bfeat\.?\b|\bft\.?\b|\bx\b|\bwith\b|\/", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NonAlphaNum = new(@"[^\p{L}\p{N}]+", RegexOptions.Compiled);
    private static readonly Regex DashSuffix = new(@"\s+[-–—]\s+.*$", RegexOptions.Compiled);

    private record Candidate(string Url, bool ExactTitle, bool AlbumMatch, int SourcePriority);

    public HdArtworkService()
    {
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("HUDVisualizer/1.0");
    }

    public async Task<(byte[] Bytes, string Mime)?> FindAndDownloadHdCoverAsync(
        string rawTitle, string rawArtist, string? rawAlbum, CancellationToken ct)
    {
        var cacheKey = $"{rawTitle}||{rawArtist}||{rawAlbum}".ToLowerInvariant();
        if (_cache.TryGetValue(cacheKey, out var cached))
            return cached;

        var url = await FindHdCoverUrlAsync(rawTitle, rawArtist, rawAlbum, ct);
        if (string.IsNullOrWhiteSpace(url))
        {
            TrimCacheIfNeeded();
            _cache[cacheKey] = null;
            return null;
        }

        try
        {
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length < 1024) return null;

            var mime = resp.Content.Headers.ContentType?.MediaType;
            if (string.IsNullOrWhiteSpace(mime) || !mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                mime = DetectImageMime(bytes);

            var result = (bytes, mime);
            TrimCacheIfNeeded();
            _cache[cacheKey] = result;
            return result;
        }
        catch
        {
            return null;
        }
    }

    private void TrimCacheIfNeeded()
    {
        if (_cache.Count > 64)
            _cache.Clear();
    }

    private async Task<string?> FindHdCoverUrlAsync(string rawTitle, string rawArtist, string? rawAlbum, CancellationToken ct)
    {
        var (title, artist) = CleanMeta(rawTitle, rawArtist);
        if (string.IsNullOrWhiteSpace(title)) return null;

        var baseTitle = StripSubtitle(title);
        var normTitle = Normalize(baseTitle);
        var normAlbum = Normalize(rawAlbum);
        var artistParts = GetArtistParts(artist);
        var primaryArtist = GetPrimaryArtist(artist);

        if (string.IsNullOrEmpty(normTitle)) return null;

        var candidates = new List<Candidate>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string? cTitle, string? cArtist, string? url, string? cAlbum, int priority, bool allowAlbumOnly = false)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            lock (candidates)
            {
                if (!seenUrls.Add(url)) return;
            }

            var rt = Normalize(cTitle);
            bool titleHit = allowAlbumOnly || (!string.IsNullOrEmpty(rt) &&
                (rt.Contains(normTitle, StringComparison.Ordinal) || normTitle.Contains(rt, StringComparison.Ordinal)));
            bool artistHit = artistParts.Count == 0 || ArtistMatches(cArtist, artistParts);
            if (!titleHit || !artistHit) return;

            bool exact = !string.IsNullOrEmpty(rt) && rt == normTitle;
            var rAlb = Normalize(cAlbum);
            bool albumHit = !string.IsNullOrEmpty(normAlbum) && !string.IsNullOrEmpty(rAlb) &&
                            (rAlb.Contains(normAlbum, StringComparison.Ordinal) || normAlbum.Contains(rAlb, StringComparison.Ordinal));

            lock (candidates)
            {
                candidates.Add(new Candidate(url, exact, albumHit, priority));
            }
        }

        var term = Uri.EscapeDataString($"{primaryArtist} {baseTitle}".Trim());

        // Tier 1: Single lightweight iTunes query first (avoids 4 simultaneous HTTP+JSON bursts on every track switch)
        await QueryItunesAsync($"https://itunes.apple.com/search?media=music&entity=song&limit=10&term={term}", 3, false, TryAdd, ct);
        if (ct.IsCancellationRequested) return null;

        bool hasStrongMatch;
        lock (candidates)
        {
            hasStrongMatch = candidates.Any(c => c.ExactTitle || c.AlbumMatch);
        }

        // Tier 2: Only query fallback sources if Tier 1 didn't find a strong match
        if (!hasStrongMatch)
        {
            var fallbackTasks = new List<Task>
            {
                QueryDeezerAsync($"https://api.deezer.com/search?limit=8&q={term}", 2, TryAdd, ct),
                QueryItunesAsync($"https://itunes.apple.com/search?media=music&entity=song&limit=10&country=us&term={term}", 3, false, TryAdd, ct)
            };

            if (!string.IsNullOrEmpty(normAlbum))
            {
                var albTerm = Uri.EscapeDataString($"{primaryArtist} {rawAlbum}".Trim());
                fallbackTasks.Add(QueryItunesAsync($"https://itunes.apple.com/search?media=music&entity=album&limit=8&term={albTerm}", 2, true, TryAdd, ct));
            }

            try { await Task.WhenAll(fallbackTasks); } catch { }
        }

        if (ct.IsCancellationRequested || candidates.Count == 0) return null;

        var best = candidates
            .OrderByDescending(c => (c.AlbumMatch ? 5 : 0) + (c.ExactTitle ? 3 : 0) + c.SourcePriority)
            .FirstOrDefault();

        return best?.Url;
    }

    private async Task QueryItunesAsync(
        string url, int priority, bool isAlbumQuery,
        Action<string?, string?, string?, string?, int, bool> add, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return;
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return;

            foreach (var item in results.EnumerateArray())
            {
                var art = GetStr(item, "artworkUrl100");
                if (string.IsNullOrEmpty(art)) continue;
                // 300x300 is >3x retina for the 84px cover box and ~11x lighter to download/decode than 1000x1000
                var hd = ItunesSizeRegex.Replace(art, "300x300bb.$2");
                var col = GetStr(item, "collectionName");
                var artist = GetStr(item, "artistName");
                var track = isAlbumQuery ? col : GetStr(item, "trackName");
                add(track, artist, hd, col, priority, isAlbumQuery);
            }
        }
        catch { }
    }

    private async Task QueryDeezerAsync(
        string url, int priority,
        Action<string?, string?, string?, string?, int, bool> add, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return;
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return;

            foreach (var item in data.EnumerateArray())
            {
                if (!item.TryGetProperty("album", out var alb) || alb.ValueKind != JsonValueKind.Object) continue;
                var cover = GetStr(alb, "cover_medium") ?? GetStr(alb, "cover_big");
                if (string.IsNullOrEmpty(cover)) continue;
                string? cArtist = item.TryGetProperty("artist", out var artObj) ? GetStr(artObj, "name") : null;
                add(GetStr(item, "title"), cArtist, cover, GetStr(alb, "title"), priority, false);
            }
        }
        catch { }
    }

    private static string? GetStr(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var formD = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (var ch in formD)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        }
        return NonAlphaNum.Replace(sb.ToString(), " ").Trim();
    }

    private static (string Title, string Artist) CleanMeta(string? title, string? artist)
    {
        var a = StripVevo.Replace(StripTopic.Replace(artist ?? "", ""), "").Trim();
        var t = (title ?? "").Trim();

        if (!string.IsNullOrEmpty(a))
        {
            var pre = a + " - ";
            if (t.StartsWith(pre, StringComparison.OrdinalIgnoreCase))
                t = t[pre.Length..].Trim();
        }

        t = StripBracketsTag.Replace(t, "");
        t = StripFeatBrackets.Replace(t, "");
        t = StripFeatInline.Replace(t, "").Trim();

        return (string.IsNullOrEmpty(t) ? (title ?? "").Trim() : t, a);
    }

    private static string StripSubtitle(string title)
    {
        var stripped = DashSuffix.Replace(title, "").Trim();
        return string.IsNullOrEmpty(stripped) ? title : stripped;
    }

    private static string GetPrimaryArtist(string? artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return "";
        var parts = ArtistSplitter.Split(artist).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        return parts.Count > 0 ? parts[0] : artist.Trim();
    }

    private static List<string> GetArtistParts(string? artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return new();
        return ArtistSplitter.Split(artist).Select(Normalize).Where(p => p.Length >= 2).Distinct().ToList();
    }

    private static bool ArtistMatches(string? candidateArtist, List<string> targetParts)
    {
        var ra = Normalize(candidateArtist);
        if (string.IsNullOrEmpty(ra) || targetParts.Count == 0) return false;
        return targetParts.Any(p => ra.Contains(p, StringComparison.Ordinal) || p.Contains(ra, StringComparison.Ordinal));
    }

    private static string DetectImageMime(byte[] bytes)
    {
        if (bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == 0x50) return "image/png";
        if (bytes.Length >= 4 && bytes[0] == 0x52 && bytes[1] == 0x49) return "image/webp";
        return "image/jpeg";
    }

    public void Dispose()
    {
        _http.Dispose();
    }
}
