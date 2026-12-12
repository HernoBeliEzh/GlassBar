using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GlassBar.Music;

internal sealed class Lyrics
{
    private static readonly HttpClient client = new()
    {
        Timeout = TimeSpan.FromSeconds(7),
        MaxResponseContentBufferSize = 1024 * 1024,
    };
    private static readonly SemaphoreSlim lookup = new(1, 1);
    private static (string Key, DateTime Until, Lyrics? Value) cache;
    private static DateTime retry;
    private readonly List<(double Time, string Text)> lines = [];

    internal Lyrics(string lrc)
    {
        foreach (var row in lrc.Split('\n'))
        {
            var times = Regex.Matches(row, @"\[(\d{1,3}):(\d{2}(?:\.\d{1,3})?)\]");
            if (times.Count == 0)
                continue;
            var last = times[^1];
            var text = row[(last.Index + last.Length)..].Trim();
            foreach (Match m in times)
                lines.Add(
                    (
                        int.Parse(m.Groups[1].Value) * 60
                            + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                        text
                    )
                );
        }
        lines.Sort((a, b) => a.Time.CompareTo(b.Time));
    }

    internal bool Adjusted => timeScale != 1;
    private double timeScale = 1;

    internal string? At(double seconds)
    {
        seconds *= timeScale;
        int i = lines.FindLastIndex(line => line.Time <= seconds);
        return i < 0 || lines[i].Text.Length == 0 ? null : lines[i].Text;
    }

    private static string Words(string value) =>
        Regex.Replace(value.ToLowerInvariant().Replace('ё', 'е'), @"[^\p{L}\p{N}]+", " ").Trim();

    private static string Clean(string value) =>
        Words(
            Regex.Replace(
                value,
                @"(?i)(?:[\(\[]\s*(?:official|music video|video|lyrics?|audio|visualizer|клип|текст|официальн|видео|hd\b|4k\b)[^\]\)]*[\]\)]|\s*-\s*Topic$)",
                " "
            )
        );

    // Browser media sessions can put both fields in the title, even in reverse order.
    internal static IEnumerable<string> Queries(string artist, string title)
    {
        string song = Clean(title),
            author = Clean(artist);
        if (song.Length == 0)
            yield break;
        bool combined = Regex.IsMatch(title.Trim().TrimEnd('.'), @"(?:\s+[-–—|]\s+|\.\s+|:\s+)");
        if (combined || author.Length == 0 || song.Contains(author, StringComparison.Ordinal))
            yield return song;
        if (author.Length != 0 && !song.Contains(author, StringComparison.Ordinal))
            yield return author + " " + song;
        if (!combined && author.Length != 0 && !song.Contains(author, StringComparison.Ordinal))
            yield return song;
    }

    internal static Lyrics? Select(JsonElement results, string artist, string title, int duration)
    {
        string song = Clean(title),
            author = Clean(artist);
        double best = double.MaxValue;
        Lyrics? winner = null;
        if (results.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var hit in results.EnumerateArray())
        {
            if (
                !hit.TryGetProperty("syncedLyrics", out var field)
                || field.GetString() is not { Length: > 0 } text
                || !hit.TryGetProperty("artistName", out var by)
                || !hit.TryGetProperty("trackName", out var name)
            )
                continue;
            var a = Clean(by.GetString() ?? "");
            var t = Clean(name.GetString() ?? "");
            if (a.Length == 0 || t.Length == 0)
                continue;
            double distance =
                duration > 0
                && hit.TryGetProperty("duration", out var seconds)
                && seconds.TryGetDouble(out var length)
                    ? Math.Abs(duration - length)
                    : double.NaN;
            if (distance > Math.Clamp(duration * .04, 5, 14))
                continue;
            bool pair = song == a + " " + t || song == t + " " + a;
            bool exact =
                song == t
                && (author == a || author.StartsWith(a + " ") || a.StartsWith(author + " "));
            bool embedded =
                (" " + song + " ").Contains(" " + t + " ")
                && (" " + song + " ").Contains(" " + a + " ");
            // A title alone is ambiguous. Only accept it at an almost exact runtime.
            if (!pair && !exact && !embedded && !(song == t && distance <= 2))
                continue;
            double score =
                (
                    pair || exact ? 0
                    : embedded ? 4
                    : 16
                ) + (double.IsNaN(distance) ? 5 : distance);
            if (score >= best)
                continue;
            var candidate = new Lyrics(text);
            if (!candidate.lines.Any(l => l.Text.Length > 0))
                continue;
            // Some records for shorter edits carry timestamps from the full album version.
            double end = candidate.lines[^1].Time;
            if (duration > 0 && end > duration + 5)
            {
                if (end > duration * 1.25)
                    continue;
                candidate.timeScale = end / duration;
                score += 12;
                if (score >= best)
                    continue;
            }
            best = score;
            winner = candidate;
        }
        return winner;
    }

    internal static double Position(
        double position,
        double age,
        bool playing,
        double? speed,
        int duration
    )
    {
        if (!playing || age <= 0 || !double.IsFinite(age))
            return position;
        var estimate = position + age * (speed is > 0 ? speed.Value : 1);
        // Some players publish an old update time with a newly seeked position.
        return duration > 0 && estimate > duration + 2 ? position : estimate;
    }

    internal static async Task<Lyrics?> FindAsync(
        string artist,
        string title,
        int duration,
        CancellationToken token
    )
    {
        if (string.IsNullOrWhiteSpace(title))
            return null;
        var key = $"{artist}\n{title}\n{duration}";
        await lookup.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (cache.Key == key && cache.Until > DateTime.UtcNow)
                return cache.Value;
            if (retry > DateTime.UtcNow)
                return null;
            foreach (string query in Queries(artist, title).Distinct().Take(2))
            {
                var url = "https://lrclib.net/api/search?q=" + Uri.EscapeDataString(query);
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd(
                    "GlassBar/1.0 (Windows 11; local desktop build)"
                );
                using var response = await client.SendAsync(request, token).ConfigureAwait(false);
                if ((int)response.StatusCode is 429 or 503)
                {
                    var delay = response.Headers.RetryAfter;
                    retry = delay?.Date?.UtcDateTime
                        ?? DateTime.UtcNow.Add(delay?.Delta ?? TimeSpan.FromMinutes(1));
                    return null;
                }
                response.EnsureSuccessStatusCode();
                using var json = JsonDocument.Parse(
                    await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false)
                );
                var result = Select(json.RootElement, artist, title, duration);
                if (result == null)
                    continue;
                cache = (key, DateTime.UtcNow.AddMinutes(30), result);
                return result;
            }
            cache = (key, DateTime.UtcNow.AddMinutes(3), null);
            return null;
        }
        catch (Exception ex)
            when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            if (!token.IsCancellationRequested)
                retry = DateTime.UtcNow.AddSeconds(25);
            return null;
        }
        finally
        {
            lookup.Release();
        }
    }

    internal static bool Unavailable => retry > DateTime.UtcNow;
}
