using System.Text.RegularExpressions;
using NotchIsland.Core.Models;

namespace NotchIsland.Core.Services;

public sealed record LyricsCandidate(
    string TrackName,
    string ArtistName,
    string AlbumName,
    double DurationSeconds,
    string? SyncedLyrics,
    string? PlainLyrics,
    string RawJson);

/// <summary>
/// Strict lyrics verification & candidate scoring engine.
/// Rejects wrong songs with vaguely similar titles so Mac Island never silently displays
/// incorrect lyrics, and prioritizes exact title + artist + album + duration matches.
/// </summary>
public static partial class LyricsMatchingService
{
    [GeneratedRegex(@"[^\p{L}\p{N}\s]+")]
    private static partial Regex NonAlphaNumRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();

    public static string Normalize(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var clean = NonAlphaNumRegex().Replace(input.ToLowerInvariant(), " ");
        return MultiSpaceRegex().Replace(clean, " ").Trim();
    }

    public static double TokenSimilarity(string a, string b)
    {
        var na = Normalize(a);
        var nb = Normalize(b);
        if (string.IsNullOrEmpty(na) || string.IsNullOrEmpty(nb)) return 0;
        if (na == nb) return 1.0;

        var setA = na.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var setB = nb.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (setA.Count == 0 || setB.Count == 0) return 0;

        int inter = setA.Count(setB.Contains);
        int union = setA.Count + setB.Count - inter;
        double jaccard = (double)inter / union;

        // Strong containment bonus when query is a clean substring of candidate (or vice versa)
        if (na.Contains(nb) || nb.Contains(na))
        {
            double lenRatio = (double)Math.Min(na.Length, nb.Length) / Math.Max(na.Length, nb.Length);
            return Math.Max(jaccard, 0.55 + 0.45 * lenRatio);
        }

        return jaccard;
    }

    /// <summary>
    /// Selects the highest-confidence verified candidate or returns null if no candidate
    /// satisfies the verification threshold ("Lyrics unavailable for this track.").
    /// </summary>
    public static LyricsCandidate? SelectVerifiedMatch(
        string cleanTitle,
        string cleanArtist,
        string albumTitle,
        TimeSpan targetDuration,
        IEnumerable<LyricsCandidate> candidates)
    {
        LyricsCandidate? best = null;
        double bestScore = double.NegativeInfinity;

        foreach (var c in candidates)
        {
            bool hasSynced = !string.IsNullOrWhiteSpace(c.SyncedLyrics);
            bool hasPlain = !string.IsNullOrWhiteSpace(c.PlainLyrics);
            if (!hasSynced && !hasPlain) continue;

            double titleSim = TokenSimilarity(cleanTitle, c.TrackName);
            // Reject unrelated titles outright
            if (titleSim < 0.52) continue;

            double artistSim = string.IsNullOrWhiteSpace(cleanArtist)
                ? 0.65
                : TokenSimilarity(cleanArtist, c.ArtistName);

            // When an artist is known (not a generic YouTube label), require reasonable artist agreement
            // unless title is a virtually exact match AND duration matches tightly
            double durDiff = (targetDuration.TotalSeconds > 10 && c.DurationSeconds > 10)
                ? Math.Abs(c.DurationSeconds - targetDuration.TotalSeconds)
                : 0;

            if (!string.IsNullOrWhiteSpace(cleanArtist) && artistSim < 0.30)
            {
                bool exactTitleAndDuration = titleSim >= 0.92 && targetDuration.TotalSeconds > 10 && durDiff <= 6.0;
                if (!exactTitleAndDuration) continue;
            }

            // Reject wildly mismatched durations (> 30s off) when duration is known
            if (targetDuration.TotalSeconds > 15 && c.DurationSeconds > 15 && durDiff > 30.0)
                continue;

            double albumBonus = (!string.IsNullOrWhiteSpace(albumTitle) && !string.IsNullOrWhiteSpace(c.AlbumName))
                ? TokenSimilarity(albumTitle, c.AlbumName) * 18.0
                : 0;

            double syncedBonus = hasSynced ? 28.0 : 0.0;
            double durationPenalty = durDiff * 1.1;

            double score = titleSim * 100.0 + artistSim * 65.0 + albumBonus + syncedBonus - durationPenalty;
            if (score > bestScore)
            {
                bestScore = score;
                best = c;
            }
        }

        return bestScore >= 72.0 ? best : null;
    }
}

/// <summary>
/// Drift-free playback position synchronization engine for lyrics.
/// Anchors to OS SMTC timeline updates, handles pause/resume/seek/skip cleanly,
/// and distinguishes verified synced timestamps from static unsynchronized lyrics.
/// </summary>
public sealed class LyricsSynchronizationEngine
{
    private TimeSpan _anchorPosition;
    private DateTimeOffset _anchorUtc = DateTimeOffset.UtcNow;
    private bool _isPlaying;
    private TimeSpan _duration;
    private string _trackKey = string.Empty;
    private TimeSpan? _pendingSeekPos;
    private DateTimeOffset _pendingSeekSetUtc;
    private DateTimeOffset _pendingSeekExpiresUtc;

    public void UpdatePlayback(MediaPlaybackState state)
    {
        string key = $"{state.Title}|{state.Artist}";
        if (key != _trackKey)
            _pendingSeekPos = null;

        _trackKey = key;
        _isPlaying = state.IsPlaying;
        _duration = state.Duration;

        if (_pendingSeekPos.HasValue)
        {
            var now = DateTimeOffset.UtcNow;
            var expected = _pendingSeekPos.Value + (_isPlaying ? (now - _pendingSeekSetUtc) : TimeSpan.Zero);
            if (now < _pendingSeekExpiresUtc && Math.Abs((state.Position - expected).TotalSeconds) > 2.2)
            {
                return;
            }
            _pendingSeekPos = null;
        }

        _anchorPosition = state.Position;
        _anchorUtc = state.LastUpdatedUtc;
    }

    public void ApplyManualSeek(TimeSpan newPosition)
    {
        var clamped = newPosition < TimeSpan.Zero ? TimeSpan.Zero : (_duration > TimeSpan.Zero && newPosition > _duration ? _duration : newPosition);
        var now = DateTimeOffset.UtcNow;
        _anchorPosition = clamped;
        _anchorUtc = now;
        _pendingSeekPos = clamped;
        _pendingSeekSetUtc = now;
        _pendingSeekExpiresUtc = now.AddSeconds(1.85);
    }

    public TimeSpan CurrentPosition(DateTimeOffset nowUtc)
    {
        if (!_isPlaying) return _anchorPosition;
        var elapsed = nowUtc - _anchorUtc;
        if (elapsed < TimeSpan.Zero) return _anchorPosition;
        var pos = _anchorPosition + elapsed;
        return (_duration > TimeSpan.Zero && pos > _duration) ? _duration : pos;
    }

    public (int ActiveIndex, double LineProgress) Evaluate(LyricsTrack? track, DateTimeOffset nowUtc)
    {
        if (track is null || !track.HasLyrics || !track.IsSynced)
            return (-1, 0.0);

        return track.EvaluateAt(CurrentPosition(nowUtc));
    }
}
