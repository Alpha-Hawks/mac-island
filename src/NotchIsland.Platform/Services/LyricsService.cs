using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NotchIsland.Core.Models;
using NotchIsland.Core.Services;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Authorized, strictly verified lyrics retrieval service using LRCLIB's public API.
/// Verifies every match against title, artist, album, and track duration via LyricsMatchingService
/// so wrong songs are rejected cleanly ("Lyrics unavailable for this track.").
/// </summary>
public sealed class LyricsService : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _cacheDir;
    private CancellationTokenSource? _inflightCts;
    private string _currentKey = string.Empty;
    private bool _disposed;

    public LyricsTrack? CurrentLyrics { get; private set; }
    public bool IsLoading { get; private set; }
    public bool AutoFetchEnabled { get; set; } = true;
    public string StatusMessage { get; private set; } = "Lyrics unavailable for this track.";

    public event Action<LyricsTrack?>? LyricsChanged;

    public LyricsService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("MacIsland/1.0 (https://github.com/macisland)");

        _cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MacIsland",
            "LyricsCache");
        Directory.CreateDirectory(_cacheDir);
    }

    public void OnMediaStateChanged(MediaPlaybackState state)
    {
        if (!AutoFetchEnabled || !state.HasSession || string.IsNullOrWhiteSpace(state.Title))
        {
            if (CurrentLyrics is not null || _currentKey.Length > 0 || IsLoading)
            {
                _currentKey = string.Empty;
                CurrentLyrics = null;
                IsLoading = false;
                StatusMessage = "Lyrics unavailable for this track.";
                LyricsChanged?.Invoke(null);
            }
            return;
        }

        string key = $"{state.Title.Trim()}|{state.Artist.Trim()}|{(int)state.Duration.TotalSeconds}";
        if (key.Equals(_currentKey, StringComparison.OrdinalIgnoreCase))
            return;

        _currentKey = key;
        _inflightCts?.Cancel();
        _inflightCts?.Dispose();
        _inflightCts = new CancellationTokenSource();
        var ct = _inflightCts.Token;

        CurrentLyrics = null;
        IsLoading = true;
        StatusMessage = "Searching for verified lyrics...";
        LyricsChanged?.Invoke(null);

        _ = Task.Run(() => FetchForTrackAsync(key, state.Title, state.Artist, state.AlbumTitle, state.Duration, ct), ct);
    }

    private async Task FetchForTrackAsync(
        string key,
        string rawTitle,
        string rawArtist,
        string rawAlbum,
        TimeSpan duration,
        CancellationToken ct)
    {
        try
        {
            var (cleanTitle, cleanArtist) = TrackTitleCleaner.Clean(rawTitle, rawArtist);
            if (string.IsNullOrWhiteSpace(cleanTitle))
                cleanTitle = rawTitle.Trim();

            // 1. Local cache hit (<1ms)
            string cachePath = GetCacheFilePath(key);
            if (File.Exists(cachePath))
            {
                var cachedJson = await File.ReadAllTextAsync(cachePath, ct);
                var cached = ParseCandidateToTrack(key, cachedJson, duration);
                PublishIfStillCurrent(key, cached, ct);
                return;
            }

            var candidates = new List<LyricsCandidate>();

            // 2. Exact LRCLIB /api/get when title + artist are present
            if (!string.IsNullOrWhiteSpace(cleanArtist))
            {
                var getUrl = $"https://lrclib.net/api/get?track_name={Uri.EscapeDataString(cleanTitle)}&artist_name={Uri.EscapeDataString(cleanArtist)}";
                if (!string.IsNullOrWhiteSpace(rawAlbum))
                    getUrl += $"&album_name={Uri.EscapeDataString(rawAlbum)}";
                if (duration.TotalSeconds > 10)
                    getUrl += $"&duration={(int)Math.Round(duration.TotalSeconds)}";

                var json = await TryGetStringAsync(getUrl, ct);
                if (json is not null && TryParseSingleCandidate(json, out var exact))
                    candidates.Add(exact);
            }

            // 3. Search LRCLIB /api/search with cleaned title + artist
            string query = string.IsNullOrWhiteSpace(cleanArtist) ? cleanTitle : $"{cleanTitle} {cleanArtist}";
            await CollectSearchCandidatesAsync(query, candidates, ct);

            // 4. If artist was noisy, also try title-only search so strict verifier can check duration & exact title
            if (candidates.Count == 0 && !string.IsNullOrWhiteSpace(cleanArtist))
            {
                await CollectSearchCandidatesAsync(cleanTitle, candidates, ct);
            }

            // Strict verification — never display lyrics from a different song!
            var verified = LyricsMatchingService.SelectVerifiedMatch(cleanTitle, cleanArtist, rawAlbum, duration, candidates);
            LyricsTrack? result = null;
            if (verified is not null)
            {
                result = BuildTrackFromCandidate(key, verified, duration);
                if (result is { HasLyrics: true })
                {
                    try { await File.WriteAllTextAsync(cachePath, verified.RawJson, ct); } catch { }
                }
            }

            PublishIfStillCurrent(key, result, ct);
        }
        catch (OperationCanceledException) { }
        catch
        {
            PublishIfStillCurrent(key, null, ct);
        }
    }

    private void PublishIfStillCurrent(string key, LyricsTrack? track, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || key != _currentKey) return;
        CurrentLyrics = track is { HasLyrics: true } ? track : null;
        IsLoading = false;
        StatusMessage = CurrentLyrics is null
            ? "Lyrics unavailable for this track."
            : CurrentLyrics.IsSynced
                ? $"Synced · {CurrentLyrics.Source}"
                : $"Static lyrics · {CurrentLyrics.Source}";
        LyricsChanged?.Invoke(CurrentLyrics);
    }

    private async Task CollectSearchCandidatesAsync(string query, List<LyricsCandidate> sink, CancellationToken ct)
    {
        var url = $"https://lrclib.net/api/search?q={Uri.EscapeDataString(query)}";
        var json = await TryGetStringAsync(url, ct);
        if (string.IsNullOrWhiteSpace(json)) return;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (TryParseElement(item, out var c))
                    sink.Add(c);
            }
        }
        catch { }
    }

    private async Task<string?> TryGetStringAsync(string url, CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadAsStringAsync(ct);
        }
        catch
        {
            return null;
        }
    }

    private static bool TryParseSingleCandidate(string json, out LyricsCandidate candidate)
    {
        candidate = default!;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return TryParseElement(doc.RootElement, out candidate);
        }
        catch { return false; }
    }

    private static bool TryParseElement(JsonElement el, out LyricsCandidate candidate)
    {
        candidate = default!;
        if (el.ValueKind != JsonValueKind.Object) return false;
        string track = el.TryGetProperty("trackName", out var tn) && tn.ValueKind == JsonValueKind.String ? tn.GetString() ?? "" : "";
        string artist = el.TryGetProperty("artistName", out var an) && an.ValueKind == JsonValueKind.String ? an.GetString() ?? "" : "";
        string album = el.TryGetProperty("albumName", out var al) && al.ValueKind == JsonValueKind.String ? al.GetString() ?? "" : "";
        double dur = el.TryGetProperty("duration", out var d) && d.TryGetDouble(out var dv) ? dv : 0;
        string? synced = el.TryGetProperty("syncedLyrics", out var sl) && sl.ValueKind == JsonValueKind.String ? sl.GetString() : null;
        string? plain = el.TryGetProperty("plainLyrics", out var pl) && pl.ValueKind == JsonValueKind.String ? pl.GetString() : null;

        if (string.IsNullOrWhiteSpace(synced) && string.IsNullOrWhiteSpace(plain))
            return false;

        candidate = new LyricsCandidate(track, artist, album, dur, synced, plain, el.GetRawText());
        return true;
    }

    private static LyricsTrack? ParseCandidateToTrack(string key, string json, TimeSpan duration) =>
        TryParseSingleCandidate(json, out var c) ? BuildTrackFromCandidate(key, c, duration) : null;

    private static LyricsTrack? BuildTrackFromCandidate(string key, LyricsCandidate c, TimeSpan duration)
    {
        if (!string.IsNullOrWhiteSpace(c.SyncedLyrics))
        {
            var synced = LrcParser.ParseSyncedLrc(key, c.SyncedLyrics, duration, c.TrackName, c.ArtistName);
            if (synced.HasLyrics) return synced;
        }
        if (!string.IsNullOrWhiteSpace(c.PlainLyrics))
        {
            var plain = LrcParser.ParsePlainLyrics(key, c.PlainLyrics, duration, c.TrackName, c.ArtistName);
            if (plain.HasLyrics) return plain;
        }
        return null;
    }

    private string GetCacheFilePath(string key)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToLowerInvariant())))[..20];
        return Path.Combine(_cacheDir, $"{hash}.json");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _inflightCts?.Cancel();
        _inflightCts?.Dispose();
        _http.Dispose();
    }
}
