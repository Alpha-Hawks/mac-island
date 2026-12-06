using System.Net.Http;
using System.Text.Json;
using NotchIsland.Core.Models;

namespace NotchIsland.Platform.Services;

/// <summary>
/// Free, zero-API-key live weather service powered by Open-Meteo with optional city search
/// and graceful offline fallback.
/// </summary>
public sealed class WeatherService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(8) };
    public WeatherSnapshot Latest { get; private set; } = new()
    {
        TemperatureCelsius = 22,
        HighCelsius = 27,
        LowCelsius = 17,
        Condition = "Clear",
        IsNight = DateTime.Now.Hour is < 6 or >= 19
    };

    public event Action<WeatherSnapshot>? WeatherUpdated;

    public async Task RefreshAsync(string cityPreference = "Auto")
    {
        try
        {
            double lat = 17.385, lon = 78.4867;
            string locName = "Local";

            if (!string.IsNullOrWhiteSpace(cityPreference) && !cityPreference.Equals("Auto", StringComparison.OrdinalIgnoreCase))
            {
                var geoUrl = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(cityPreference)}&count=1&language=en&format=json";
                var geoJson = await _http.GetStringAsync(geoUrl);
                using var doc = JsonDocument.Parse(geoJson);
                if (doc.RootElement.TryGetProperty("results", out var results) && results.GetArrayLength() > 0)
                {
                    var first = results[0];
                    lat = first.GetProperty("latitude").GetDouble();
                    lon = first.GetProperty("longitude").GetDouble();
                    locName = first.GetProperty("name").GetString() ?? cityPreference;
                }
            }
            else
            {
                try
                {
                    var ipJson = await _http.GetStringAsync("http://ip-api.com/json/?fields=lat,lon,city");
                    using var doc = JsonDocument.Parse(ipJson);
                    lat = doc.RootElement.GetProperty("lat").GetDouble();
                    lon = doc.RootElement.GetProperty("lon").GetDouble();
                    locName = doc.RootElement.GetProperty("city").GetString() ?? "Local";
                }
                catch { }
            }

            var url = $"https://api.open-meteo.com/v1/forecast?latitude={lat.ToString(System.Globalization.CultureInfo.InvariantCulture)}&longitude={lon.ToString(System.Globalization.CultureInfo.InvariantCulture)}&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1";
            var json = await _http.GetStringAsync(url);
            using var wdoc = JsonDocument.Parse(json);

            var current = wdoc.RootElement.GetProperty("current");
            double temp = current.GetProperty("temperature_2m").GetDouble();
            int code = current.GetProperty("weather_code").GetInt32();
            bool isNight = current.GetProperty("is_day").GetInt32() == 0;

            var daily = wdoc.RootElement.GetProperty("daily");
            double hi = daily.GetProperty("temperature_2m_max")[0].GetDouble();
            double lo = daily.GetProperty("temperature_2m_min")[0].GetDouble();

            Latest = new WeatherSnapshot
            {
                TemperatureCelsius = Math.Round(temp),
                HighCelsius = Math.Round(hi),
                LowCelsius = Math.Round(lo),
                WeatherCode = code,
                Condition = DescribeWmoCode(code),
                IsNight = isNight,
                LocationName = locName,
                UpdatedAt = DateTimeOffset.Now
            };
            WeatherUpdated?.Invoke(Latest);
        }
        catch
        {
            // Keep cached/default weather silently when offline
        }
    }

    public static string DescribeWmoCode(int code) => code switch
    {
        0 => "Clear",
        1 or 2 => "Partly cloudy",
        3 => "Cloudy",
        45 or 48 => "Fog",
        51 or 53 or 55 => "Drizzle",
        61 or 63 or 65 or 80 or 81 or 82 => "Rain",
        71 or 73 or 75 or 77 => "Snow",
        95 or 96 or 99 => "Storm",
        _ => "Clear"
    };

    public void Dispose() => _http.Dispose();
}
