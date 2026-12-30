using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Pebble.Models;

namespace Pebble.Services
{
    public interface IWeatherProvider
    {
        Task<WeatherSnapshot> GetWeatherAsync(AppSettings settings, bool forceRefresh);
    }

    public class WeatherService : IWeatherProvider
    {
        public const double BandarAbbasLatitude = 27.1865;
        public const double BandarAbbasLongitude = 56.2808;
        public const string BandarAbbasDisplayName = "Bandar Abbas";

        private static readonly HttpClient Http = CreateHttpClient();
        private WeatherSnapshot _lastSuccessful;
        private DateTime _rateLimitedUntilUtc = DateTime.MinValue;
        private bool _hasLastAqi;
        private int _lastUsAqi;
        private double _lastPm25;
        private string _lastAqiCategory = string.Empty;

        private class AirQualityFetchResult
        {
            public bool Available;
            public bool Stale;
            public int UsAqi;
            public double Pm25;
            public string Category;
        }

        private static HttpClient CreateHttpClient()
        {
            HttpClient client = new HttpClient();
            client.Timeout = TimeSpan.FromSeconds(8);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("PebbleDesktopCompanion/1.0");
            return client;
        }

        public Task<WeatherSnapshot> GetWeatherAsync(AppSettings settings)
        {
            return GetWeatherAsync(settings, false);
        }

        public void ClearCache()
        {
            _lastSuccessful = null;
            _rateLimitedUntilUtc = DateTime.MinValue;
            _hasLastAqi = false;
        }

        public async Task<WeatherSnapshot> GetWeatherAsync(AppSettings settings, bool forceRefresh)
        {
            bool wantAqi = settings == null || settings.ShowAirQuality;
            if (DateTime.UtcNow < _rateLimitedUntilUtc)
            {
                return BuildFallback("Rate limited", true, wantAqi);
            }

            try
            {
                string url = string.Format(
                    CultureInfo.InvariantCulture,
                    "https://api.open-meteo.com/v1/forecast?latitude={0:F4}&longitude={1:F4}&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day,weather_code,wind_speed_10m&daily=weather_code,temperature_2m_max,temperature_2m_min&forecast_days=4&timezone=Asia%2FTehran",
                    BandarAbbasLatitude, BandarAbbasLongitude);

                Task<AirQualityFetchResult> aqiTask = wantAqi ? FetchAirQualityAsync() : Task.FromResult(new AirQualityFetchResult());
                Task<HttpResponseMessage> weatherRespTask = Http.GetAsync(url);

                await Task.WhenAll(weatherRespTask, aqiTask);

                using (HttpResponseMessage resp = weatherRespTask.Result)
                {
                    if ((int)resp.StatusCode == 429)
                    {
                        _rateLimitedUntilUtc = DateTime.UtcNow.AddMinutes(5);
                        return BuildFallback("Rate limited", true, wantAqi);
                    }
                    if (!resp.IsSuccessStatusCode)
                    {
                        return BuildFallback("Unavailable", false, wantAqi);
                    }

                    string json = await resp.Content.ReadAsStringAsync();
                    Dictionary<string, object> root = JsonHelper.ParseObject(json);
                    Dictionary<string, object> current = JsonHelper.GetDict(root, "current");
                    if (current == null)
                    {
                        return BuildFallback("Unavailable", false, wantAqi);
                    }

                    WeatherSnapshot snap = new WeatherSnapshot();
                    snap.Available = true;
                    snap.IsStale = false;
                    snap.IsRateLimited = false;
                    snap.LocationName = BandarAbbasDisplayName;
                    snap.TemperatureCelsius = JsonHelper.GetDouble(current, "temperature_2m", 0);
                    snap.FeelsLikeCelsius = JsonHelper.GetDouble(current, "apparent_temperature", snap.TemperatureCelsius);
                    snap.HumidityPercent = JsonHelper.GetInt(current, "relative_humidity_2m", 0);
                    snap.WindKmh = JsonHelper.GetDouble(current, "wind_speed_10m", 0);
                    snap.WeatherCode = JsonHelper.GetInt(current, "weather_code", 0);
                    snap.IsDay = JsonHelper.GetInt(current, "is_day", 1) == 1;
                    snap.Condition = MapWmoCondition(snap.WeatherCode);
                    snap.UpdatedAt = DateTime.Now;

                    ParseDailyForecast(root, snap);
                    ApplyAqiResult(snap, wantAqi ? aqiTask.Result : null);

                    _lastSuccessful = snap;
                    return snap;
                }
            }
            catch
            {
                return BuildFallback("Offline", false, wantAqi);
            }
        }

        private async Task<AirQualityFetchResult> FetchAirQualityAsync()
        {
            try
            {
                string aqiUrl = string.Format(
                    CultureInfo.InvariantCulture,
                    "https://air-quality-api.open-meteo.com/v1/air-quality?latitude={0:F4}&longitude={1:F4}&current=us_aqi,pm2_5",
                    BandarAbbasLatitude, BandarAbbasLongitude);

                using (HttpResponseMessage resp = await Http.GetAsync(aqiUrl))
                {
                    if (resp.IsSuccessStatusCode)
                    {
                        string json = await resp.Content.ReadAsStringAsync();
                        int aqi;
                        double pm25;
                        if (ParseAirQualityJson(json, out aqi, out pm25))
                        {
                            string cat = MapUsAqiCategory(aqi);
                            _hasLastAqi = true;
                            _lastUsAqi = aqi;
                            _lastPm25 = pm25;
                            _lastAqiCategory = cat;
                            return new AirQualityFetchResult
                            {
                                Available = true,
                                Stale = false,
                                UsAqi = aqi,
                                Pm25 = pm25,
                                Category = cat
                            };
                        }
                    }
                }
            }
            catch
            {
            }

            if (_hasLastAqi)
            {
                return new AirQualityFetchResult
                {
                    Available = true,
                    Stale = true,
                    UsAqi = _lastUsAqi,
                    Pm25 = _lastPm25,
                    Category = _lastAqiCategory
                };
            }
            return new AirQualityFetchResult { Available = false };
        }

        public static bool ParseAirQualityJson(string json, out int usAqi, out double pm25)
        {
            usAqi = 0;
            pm25 = 0;
            try
            {
                Dictionary<string, object> root = JsonHelper.ParseObject(json);
                Dictionary<string, object> cur = JsonHelper.GetDict(root, "current");
                if (cur == null || !cur.ContainsKey("us_aqi")) return false;
                usAqi = JsonHelper.GetInt(cur, "us_aqi", -1);
                if (usAqi < 0) return false;
                pm25 = JsonHelper.GetDouble(cur, "pm2_5", 0.0);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static string MapUsAqiCategory(int usAqi)
        {
            if (usAqi <= 50) return "Good";
            if (usAqi <= 100) return "Moderate";
            if (usAqi <= 150) return "Unhealthy for Sensitive";
            if (usAqi <= 200) return "Unhealthy";
            if (usAqi <= 300) return "Very Unhealthy";
            return "Hazardous";
        }

        private static void ApplyAqiResult(WeatherSnapshot snap, AirQualityFetchResult aqi)
        {
            if (aqi != null && aqi.Available)
            {
                snap.AirQualityAvailable = true;
                snap.AqiStale = aqi.Stale;
                snap.UsAqi = aqi.UsAqi;
                snap.Pm25 = aqi.Pm25;
                snap.AqiCategory = aqi.Category;
            }
        }

        private WeatherSnapshot BuildFallback(string reason, bool rateLimited, bool wantAqi)
        {
            if (_lastSuccessful != null)
            {
                return new WeatherSnapshot
                {
                    Available = true,
                    IsStale = true,
                    IsRateLimited = rateLimited,
                    LocationName = BandarAbbasDisplayName,
                    TemperatureCelsius = _lastSuccessful.TemperatureCelsius,
                    FeelsLikeCelsius = _lastSuccessful.FeelsLikeCelsius,
                    TodayHighCelsius = _lastSuccessful.TodayHighCelsius,
                    TodayLowCelsius = _lastSuccessful.TodayLowCelsius,
                    HumidityPercent = _lastSuccessful.HumidityPercent,
                    WindKmh = _lastSuccessful.WindKmh,
                    WeatherCode = _lastSuccessful.WeatherCode,
                    Condition = _lastSuccessful.Condition,
                    IsDay = _lastSuccessful.IsDay,
                    ErrorMessage = reason,
                    UpdatedAt = _lastSuccessful.UpdatedAt,
                    DailyForecast = new List<DailyForecastItem>(_lastSuccessful.DailyForecast),
                    AirQualityAvailable = wantAqi && _lastSuccessful.AirQualityAvailable,
                    AqiStale = true,
                    UsAqi = _lastSuccessful.UsAqi,
                    Pm25 = _lastSuccessful.Pm25,
                    AqiCategory = _lastSuccessful.AqiCategory
                };
            }

            return new WeatherSnapshot
            {
                Available = false,
                IsStale = true,
                IsRateLimited = rateLimited,
                LocationName = BandarAbbasDisplayName,
                ErrorMessage = reason,
                AirQualityAvailable = wantAqi && _hasLastAqi,
                AqiStale = true,
                UsAqi = _lastUsAqi,
                Pm25 = _lastPm25,
                AqiCategory = _lastAqiCategory
            };
        }

        private static void ParseDailyForecast(Dictionary<string, object> root, WeatherSnapshot snap)
        {
            Dictionary<string, object> daily = JsonHelper.GetDict(root, "daily");
            if (daily == null) return;

            object[] times = JsonHelper.GetArray(daily, "time");
            object[] codes = JsonHelper.GetArray(daily, "weather_code");
            object[] highs = JsonHelper.GetArray(daily, "temperature_2m_max");
            object[] lows = JsonHelper.GetArray(daily, "temperature_2m_min");
            if (times == null || codes == null || highs == null || lows == null) return;

            int count = Math.Min(4, Math.Min(times.Length, Math.Min(codes.Length, Math.Min(highs.Length, lows.Length))));
            for (int i = 0; i < count; i++)
            {
                int code = 3;
                double hi = 0;
                double lo = 0;
                int.TryParse(Convert.ToString(codes[i], CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out code);
                double.TryParse(Convert.ToString(highs[i], CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out hi);
                double.TryParse(Convert.ToString(lows[i], CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out lo);

                if (i == 0)
                {
                    snap.TodayHighCelsius = hi;
                    snap.TodayLowCelsius = lo;
                }

                string dayLabel = i == 0 ? "TODAY" : string.Format("+{0}D", i);
                DateTime parsedDate;
                if (i > 0 && DateTime.TryParse(Convert.ToString(times[i], CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.None, out parsedDate))
                {
                    dayLabel = parsedDate.ToString("ddd", CultureInfo.InvariantCulture).ToUpperInvariant();
                }

                snap.DailyForecast.Add(new DailyForecastItem
                {
                    DayLabel = dayLabel,
                    WeatherCode = code,
                    Condition = MapWmoCondition(code),
                    HighCelsius = hi,
                    LowCelsius = lo
                });
            }
        }

        public static string MapWmoCondition(int code)
        {
            switch (code)
            {
                case 0: return "Clear sky";
                case 1: return "Mostly clear";
                case 2: return "Partly cloudy";
                case 3: return "Overcast";
                case 45:
                case 48: return "Foggy";
                case 51:
                case 53:
                case 55: return "Drizzle";
                case 56:
                case 57: return "Freezing drizzle";
                case 61:
                case 63:
                case 65: return "Rain";
                case 66:
                case 67: return "Freezing rain";
                case 71:
                case 73:
                case 75:
                case 77: return "Snow";
                case 80:
                case 81:
                case 82: return "Rain showers";
                case 85:
                case 86: return "Snow showers";
                case 95:
                case 96:
                case 99: return "Thunderstorm";
                default: return "Cloudy";
            }
        }
    }
}
