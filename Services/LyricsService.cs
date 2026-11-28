using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OWHudVisualizer.Services;

public record LyricLine(double T, string Text);

public record LyricsPayload(string TrackKey, string Version, string Status, List<LyricLine> Lines);

/// <summary>
/// Fetches and parses synced LRC lyrics from LRCLIB using exact /api/get lookup
/// with a multi-query smart /api/search fallback (ported from SpotifyLyricsWallpaper).
/// </summary>
public class LyricsService : IDisposable
{
    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(6)
    };

    private readonly ConcurrentDictionary<string, List<LyricLine>?> _cache = new();

    private static readonly Regex LrcTimestampRegex = new(@"\[(\d+):(\d+(?:\.\d+)?)\]", RegexOptions.Compiled);
    private static readonly Regex LrcTagStripRegex = new(@"\[[^\]]*\]", RegexOptions.Compiled);
    private static readonly Regex StripTopic = new(@"\s*-\s*Topic\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StripVevo = new(@"\s*VEVO\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StripBracketsTag = new(@"\s*[\(\[][^\)\]]*\b(official|video|audio|lyrics?|remaster(ed)?|visuali[sz]er|hd|hq|4k|mv|live|explicit|clean|version|edit|radio|slowed|reverb|sped\s*up)\b[^\)\]]*[\)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StripFeatBrackets = new(@"\s*[\(\[]\s*(feat|ft|with)\.?\s*[^\)\]]*[\)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StripFeatInline = new(@"\s+\b(feat|ft)\.?\s+.*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ArtistSplitter = new(@",|&|;|\bfeat\.?\b|\bft\.?\b|\bx\b|\bwith\b|\/", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NonAlphaNum = new(@"[^\p{L}\p{N}]+", RegexOptions.Compiled);
    private static readonly Regex DashSuffix = new(@"\s+[-–—]\s+.*$", RegexOptions.Compiled);

    private record SearchQuery(string QueryString, bool Loose);
    private record LrcCandidate(long Id, string? ArtistName, string? AlbumName, double? Duration, string SyncedLyrics);

    public LyricsService()
    {
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("OWHudVisualizer/1.0 (https://lrclib.net)");
    }

    public async Task<List<LyricLine>?> FetchSyncedLyricsAsync(
        string rawTitle, string rawArtist, string? rawAlbum, double durationSec, CancellationToken ct)
    {
        var (title, artist) = CleanMeta(rawTitle, rawArtist);
        if (string.IsNullOrWhiteSpace(title)) return null;

        var cacheKey = $"{title}||{artist}||{rawAlbum}".ToLowerInvariant();
        if (_cache.TryGetValue(cacheKey, out var cached))
            return cached;

        var baseTitle = StripSubtitle(title);
        var primaryArtist = GetPrimaryArtist(artist);
        var artistParts = GetArtistParts(artist);
        var album = (rawAlbum ?? "").Trim();

        // Stage 1: Exact /api/get lookup
        if (!string.IsNullOrWhiteSpace(artist))
        {
            var sb = new StringBuilder();
            sb.Append("https://lrclib.net/api/get?track_name=").Append(Uri.EscapeDataString(title));
            sb.Append("&artist_name=").Append(Uri.EscapeDataString(artist));
            if (!string.IsNullOrWhiteSpace(album))
                sb.Append("&album_name=").Append(Uri.EscapeDataString(album));
            if (durationSec > 0)
                sb.Append("&duration=").Append((int)Math.Round(durationSec));

            var exact = await TryGetExactAsync(sb.ToString(), ct);
            if (exact != null && exact.Count > 0)
            {
                CacheResult(cacheKey, exact);
                return exact;
            }
        }

        if (ct.IsCancellationRequested) return null;

        // Stage 2: Smart /api/search fallback chain
        var queries = new List<SearchQuery>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddQuery(string q, bool loose)
        {
            if (seen.Add(q))
                queries.Add(new SearchQuery(q, loose));
        }

        if (!string.IsNullOrWhiteSpace(artist))
        {
            AddQuery($"track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}", false);
            if (!string.Equals(baseTitle, title, StringComparison.OrdinalIgnoreCase))
                AddQuery($"track_name={Uri.EscapeDataString(baseTitle)}&artist_name={Uri.EscapeDataString(artist)}", false);

            if (!string.IsNullOrWhiteSpace(primaryArtist) &&
                !string.Equals(primaryArtist, artist, StringComparison.OrdinalIgnoreCase))
            {
                AddQuery($"track_name={Uri.EscapeDataString(baseTitle)}&artist_name={Uri.EscapeDataString(primaryArtist)}", false);
                AddQuery($"q={Uri.EscapeDataString($"{primaryArtist} {baseTitle}".Trim())}", true);
            }

            AddQuery($"q={Uri.EscapeDataString($"{artist} {baseTitle}".Trim())}", true);
        }

        AddQuery($"track_name={Uri.EscapeDataString(baseTitle)}", true);

        List<LrcCandidate>? matched = null;

        foreach (var q in queries)
        {
            if (ct.IsCancellationRequested) return null;
            var list = await SearchAsync($"https://lrclib.net/api/search?{q.QueryString}", ct);
            if (list == null || list.Count == 0) continue;

            var filtered = list.Where(it =>
                !string.IsNullOrWhiteSpace(it.SyncedLyrics) &&
                (!q.Loose || ArtistMatches(it.ArtistName, artistParts, artist))).ToList();

            if (filtered.Any(it => DurationOk(it.Duration, durationSec)))
            {
                matched = filtered;
                break;
            }
        }

        if (matched == null || matched.Count == 0)
        {
            CacheResult(cacheKey, null);
            return null;
        }

        var normAlb = Normalize(album);
        LrcCandidate? best = null;
        double bestScore = double.PositiveInfinity;

        foreach (var it in matched)
        {
            if (!DurationOk(it.Duration, durationSec)) continue;
            double score = (durationSec > 0 && it.Duration is > 0)
                ? Math.Abs(it.Duration.Value - durationSec)
                : 3.0;

            if (!string.IsNullOrEmpty(normAlb) && !string.IsNullOrWhiteSpace(it.AlbumName))
            {
                var ia = Normalize(it.AlbumName);
                if (!string.IsNullOrEmpty(ia) &&
                    (ia == normAlb || ia.Contains(normAlb, StringComparison.Ordinal) || normAlb.Contains(ia, StringComparison.Ordinal)))
                {
                    score -= 1.5;
                }
            }

            if (score < bestScore)
            {
                bestScore = score;
                best = it;
            }
        }

        var parsed = best != null ? ParseLrc(best.SyncedLyrics) : null;
        if (parsed != null && parsed.Count == 0) parsed = null;

        CacheResult(cacheKey, parsed);
        return parsed;
    }

    private void CacheResult(string key, List<LyricLine>? lines)
    {
        if (_cache.Count > 64) _cache.Clear();
        _cache[key] = lines;
    }

    private async Task<List<LyricLine>?> TryGetExactAsync(string url, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var synced = GetStr(doc.RootElement, "syncedLyrics");
            if (string.IsNullOrWhiteSpace(synced)) return null;
            return ParseLrc(synced);
        }
        catch
        {
            return null;
        }
    }

    private async Task<List<LrcCandidate>?> SearchAsync(string url, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;

            var list = new List<LrcCandidate>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var synced = GetStr(item, "syncedLyrics");
                if (string.IsNullOrWhiteSpace(synced)) continue;

                long id = item.TryGetProperty("id", out var idEl) && idEl.TryGetInt64(out var v) ? v : 0;
                double? dur = item.TryGetProperty("duration", out var durEl) && durEl.TryGetDouble(out var d) ? d : null;
                list.Add(new LrcCandidate(
                    id,
                    GetStr(item, "artistName"),
                    GetStr(item, "albumName"),
                    dur,
                    synced));
            }
            return list;
        }
        catch
        {
            return null;
        }
    }

    public static List<LyricLine> ParseLrc(string lrcText)
    {
        var outLines = new List<LyricLine>();
        var rawLines = lrcText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

        foreach (var raw in rawLines)
        {
            var matches = LrcTimestampRegex.Matches(raw);
            if (matches.Count == 0) continue;

            var text = LrcTagStripRegex.Replace(raw, "").Trim();
            foreach (Match m in matches)
            {
                if (int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int min) &&
                    double.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double sec))
                {
                    outLines.Add(new LyricLine(Math.Round(min * 60.0 + sec, 3), text));
                }
            }
        }

        outLines.Sort((a, b) => a.T.CompareTo(b.T));
        return outLines;
    }

    private static bool DurationOk(double? candidateDuration, double trackDuration)
        => trackDuration <= 0 || candidateDuration is null or <= 0 || Math.Abs(candidateDuration.Value - trackDuration) <= 12.0;

    private static bool ArtistMatches(string? candidateArtist, List<string> targetParts, string rawTargetArtist)
    {
        if (string.IsNullOrWhiteSpace(rawTargetArtist)) return true;
        var ra = Normalize(candidateArtist);
        if (string.IsNullOrEmpty(ra)) return false;

        foreach (var part in targetParts)
        {
            if (ra.Contains(part, StringComparison.Ordinal) || part.Contains(ra, StringComparison.Ordinal))
                return true;
        }

        var firstWord = Normalize(rawTargetArtist).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return string.IsNullOrEmpty(firstWord) ||
               ra.Contains(firstWord, StringComparison.Ordinal) ||
               firstWord.Contains(ra, StringComparison.Ordinal);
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

    public void Dispose()
    {
        _http.Dispose();
    }
}
