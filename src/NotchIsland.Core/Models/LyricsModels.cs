using System.Text.RegularExpressions;

namespace NotchIsland.Core.Models;

public sealed record LyricWord(TimeSpan Timestamp, TimeSpan EndTimestamp, string Text);

public sealed record LyricLine(
    TimeSpan Timestamp,
    TimeSpan EndTimestamp,
    string Text,
    IReadOnlyList<LyricWord>? Words = null);

public sealed class LyricsTrack
{
    public string TrackKey { get; init; } = string.Empty;
    public string MatchedTitle { get; init; } = string.Empty;
    public string MatchedArtist { get; init; } = string.Empty;
    public bool IsSynced { get; init; }
    public string Source { get; init; } = "LRCLIB";
    public IReadOnlyList<LyricLine> Lines { get; init; } = [];
    public bool HasLyrics => Lines.Count > 0;

    /// <summary>
    /// Finds the active lyric line index and its smooth 0..1 sweep progress at the given playback time.
    /// </summary>
    public (int ActiveIndex, double LineProgress) EvaluateAt(TimeSpan position)
    {
        if (Lines.Count == 0) return (-1, 0);

        int active = -1;
        for (int i = 0; i < Lines.Count; i++)
        {
            if (position >= Lines[i].Timestamp)
                active = i;
            else
                break;
        }

        if (active < 0)
            return (0, 0.0);

        var line = Lines[active];
        var span = line.EndTimestamp - line.Timestamp;
        if (span.TotalMilliseconds <= 50)
            return (active, 1.0);

        // If enhanced word-level timestamps exist, interpolate exact character fraction
        if (line.Words is { Count: > 0 } words)
        {
            int totalChars = Math.Max(1, line.Text.Length);
            int charsBefore = 0;
            for (int w = 0; w < words.Count; w++)
            {
                var word = words[w];
                if (position < word.Timestamp)
                    return (active, Math.Clamp(charsBefore / (double)totalChars, 0, 1));

                if (position <= word.EndTimestamp)
                {
                    double wSpan = Math.Max(0.05, (word.EndTimestamp - word.Timestamp).TotalSeconds);
                    double wFrac = Math.Clamp((position - word.Timestamp).TotalSeconds / wSpan, 0, 1);
                    return (active, Math.Clamp((charsBefore + word.Text.Length * wFrac) / totalChars, 0, 1));
                }
                charsBefore += word.Text.Length + 1;
            }
            return (active, 1.0);
        }

        // Smooth linear-with-gentle-ease sweep across the line duration (matches Apple Music karaoke flow)
        double raw = Math.Clamp((position - line.Timestamp).TotalSeconds / span.TotalSeconds, 0.0, 1.0);
        return (active, raw);
    }
}

public static partial class LrcParser
{
    [GeneratedRegex(@"\[(\d{1,2}):(\d{2})(?:[\.:](\d{1,3}))?\]")]
    private static partial Regex LineTagRegex();

    [GeneratedRegex(@"<(\d{1,2}):(\d{2})(?:[\.:](\d{1,3}))?>")]
    private static partial Regex WordTagRegex();

    public static LyricsTrack ParseSyncedLrc(string trackKey, string lrcText, TimeSpan totalDuration, string title = "", string artist = "")
    {
        var rawEntries = new List<(TimeSpan Time, string Text, List<(TimeSpan Time, string Text)>? Words)>();

        foreach (var rawLine in lrcText.Split('\n'))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line)) continue;

            var matches = LineTagRegex().Matches(line);
            if (matches.Count == 0) continue;

            string body = LineTagRegex().Replace(line, string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(body)) continue;

            // Parse optional enhanced word timestamps <mm:ss.xx>
            List<(TimeSpan Time, string Text)>? parsedWords = null;
            string cleanBody = body;
            var wordMatches = WordTagRegex().Matches(body);
            if (wordMatches.Count > 0)
            {
                parsedWords = [];
                var cleanParts = new List<string>();
                for (int i = 0; i < wordMatches.Count; i++)
                {
                    var wm = wordMatches[i];
                    var wt = ParseTimestamp(wm.Groups[1].Value, wm.Groups[2].Value, wm.Groups[3].Value);
                    int start = wm.Index + wm.Length;
                    int end = i + 1 < wordMatches.Count ? wordMatches[i + 1].Index : body.Length;
                    var seg = body[start..end].Trim();
                    if (!string.IsNullOrEmpty(seg))
                    {
                        parsedWords.Add((wt, seg));
                        cleanParts.Add(seg);
                    }
                }
                cleanBody = string.Join(" ", cleanParts);
            }

            if (string.IsNullOrWhiteSpace(cleanBody)) continue;

            foreach (Match m in matches)
            {
                var ts = ParseTimestamp(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
                rawEntries.Add((ts, cleanBody, parsedWords));
            }
        }

        rawEntries.Sort((a, b) => a.Time.CompareTo(b.Time));

        var lines = new List<LyricLine>(rawEntries.Count);
        for (int i = 0; i < rawEntries.Count; i++)
        {
            var start = rawEntries[i].Time;
            TimeSpan end;
            if (i + 1 < rawEntries.Count)
            {
                var nextStart = rawEntries[i + 1].Time;
                // Cap single line sweep to at most 8 seconds so instrumental gaps don't slow-crawl text
                var maxReasonable = start + TimeSpan.FromSeconds(Math.Clamp(rawEntries[i].Text.Length * 0.12 + 1.5, 2.5, 8.5));
                end = nextStart < maxReasonable ? nextStart : maxReasonable;
            }
            else
            {
                var fallbackEnd = start + TimeSpan.FromSeconds(4.5);
                end = totalDuration > start ? (totalDuration < fallbackEnd ? totalDuration : fallbackEnd) : fallbackEnd;
            }

            if (end <= start) end = start + TimeSpan.FromSeconds(2.5);

            List<LyricWord>? words = null;
            if (rawEntries[i].Words is { Count: > 0 } wRaw)
            {
                words = new List<LyricWord>(wRaw.Count);
                for (int w = 0; w < wRaw.Count; w++)
                {
                    var ws = wRaw[w].Time;
                    var we = w + 1 < wRaw.Count ? wRaw[w + 1].Time : end;
                    if (we <= ws) we = ws + TimeSpan.FromMilliseconds(350);
                    words.Add(new LyricWord(ws, we, wRaw[w].Text));
                }
            }

            lines.Add(new LyricLine(start, end, rawEntries[i].Text, words));
        }

        return new LyricsTrack
        {
            TrackKey = trackKey,
            MatchedTitle = title,
            MatchedArtist = artist,
            IsSynced = true,
            Lines = lines
        };
    }

    public static LyricsTrack ParsePlainLyrics(string trackKey, string plainText, TimeSpan totalDuration, string title = "", string artist = "")
    {
        var rawLines = plainText.Split('\n')
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();

        if (rawLines.Count == 0)
            return new LyricsTrack { TrackKey = trackKey };

        double durSec = totalDuration.TotalSeconds > 15 ? totalDuration.TotalSeconds : rawLines.Count * 3.5;
        double introOffset = Math.Min(8.0, durSec * 0.06);
        double usable = Math.Max(10.0, durSec - introOffset - Math.Min(6.0, durSec * 0.05));
        double perLine = usable / rawLines.Count;

        var lines = new List<LyricLine>(rawLines.Count);
        for (int i = 0; i < rawLines.Count; i++)
        {
            var start = TimeSpan.FromSeconds(introOffset + i * perLine);
            var end = TimeSpan.FromSeconds(introOffset + (i + 1) * perLine);
            lines.Add(new LyricLine(start, end, rawLines[i]));
        }

        return new LyricsTrack
        {
            TrackKey = trackKey,
            MatchedTitle = title,
            MatchedArtist = artist,
            IsSynced = false,
            Lines = lines
        };
    }

    private static TimeSpan ParseTimestamp(string minStr, string secStr, string fracStr)
    {
        int min = int.TryParse(minStr, out var m) ? m : 0;
        int sec = int.TryParse(secStr, out var s) ? s : 0;
        int ms = 0;
        if (!string.IsNullOrEmpty(fracStr))
        {
            ms = fracStr.Length switch
            {
                1 => int.Parse(fracStr) * 100,
                2 => int.Parse(fracStr) * 10,
                _ => int.Parse(fracStr[..3])
            };
        }
        return new TimeSpan(0, 0, min, sec, ms);
    }
}

/// <summary>
/// Cleans noisy browser/YouTube/Spotify SMTC titles ("Song Name (Official Video) | Aditya Music")
/// so LRCLIB lookup achieves very high hit rates across English, Hindi, Punjabi, Telugu, and global tracks.
/// </summary>
public static partial class TrackTitleCleaner
{
    [GeneratedRegex(@"\s*[\(\[\{][^)\]\}]*(?:official|video|audio|lyric|lyrical|full\s*song|hd|4k|8k|mv|visualizer|remix|telugu|hindi|punjabi|tamil|malayalam|kannada|feat\.?|ft\.?)[^)\]\}]*[\)\]\}]", RegexOptions.IgnoreCase)]
    private static partial Regex NoiseBracketsRegex();

    [GeneratedRegex(@"\s*\|\s*.*$")]
    private static partial Regex PipeSuffixRegex();

    [GeneratedRegex(@"\s*-\s*Topic$", RegexOptions.IgnoreCase)]
    private static partial Regex TopicSuffixRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();

    public static (string Title, string Artist) Clean(string rawTitle, string rawArtist)
    {
        string title = (rawTitle ?? string.Empty).Trim();
        string artist = (rawArtist ?? string.Empty).Trim();

        title = PipeSuffixRegex().Replace(title, string.Empty);
        title = NoiseBracketsRegex().Replace(title, string.Empty);
        title = title.Replace("Full Video Song", "", StringComparison.OrdinalIgnoreCase)
                     .Replace("Video Song", "", StringComparison.OrdinalIgnoreCase)
                     .Replace("Lyrical Video", "", StringComparison.OrdinalIgnoreCase)
                     .Replace("Official Music Video", "", StringComparison.OrdinalIgnoreCase)
                     .Replace("Official Video", "", StringComparison.OrdinalIgnoreCase)
                     .Replace("Official Audio", "", StringComparison.OrdinalIgnoreCase);

        // If YouTube title is formatted as "Artist - Track Title" and artist is a channel name (e.g. T-Series, Aditya Music)
        if (title.Contains(" - "))
        {
            var parts = title.Split(" - ", 2, StringSplitOptions.TrimEntries);
            if (IsMusicLabelChannel(artist) && parts.Length == 2 && parts[1].Length >= 2)
            {
                // Keep the song title part if it's more specific
                title = parts[0].Length >= 2 ? parts[0] : parts[1];
            }
        }

        artist = TopicSuffixRegex().Replace(artist, string.Empty);
        if (IsMusicLabelChannel(artist))
            artist = string.Empty;

        title = MultiSpaceRegex().Replace(title, " ").Trim(' ', '-', '|', '•', ':');
        artist = MultiSpaceRegex().Replace(artist, " ").Trim(' ', '-', '|', '•', ':');
        return (title, artist);
    }

    private static bool IsMusicLabelChannel(string channel)
    {
        if (string.IsNullOrWhiteSpace(channel)) return true;
        string lower = channel.ToLowerInvariant();
        return lower.Contains("t-series")
            || lower.Contains("aditya music")
            || lower.Contains("saregama")
            || lower.Contains("sony music")
            || lower.Contains("zeemusic")
            || lower.Contains("zee music")
            || lower.Contains("tips official")
            || lower.Contains("yrf")
            || lower.Contains("vevo")
            || lower.Contains("music channel")
            || lower.Contains("youtube");
    }
}
