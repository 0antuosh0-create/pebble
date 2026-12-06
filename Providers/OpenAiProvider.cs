using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Pebble.Models;
using Pebble.Services;

namespace Pebble.Providers
{
    public class OpenAiProvider : IAiUsageProvider
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

        public string Name
        {
            get { return "OpenAI"; }
        }

        public async Task<AiProviderUsage> FetchUsageAsync(LocalAiSecrets secrets, AppSettings settings)
        {
            string adminKey = (secrets != null && !string.IsNullOrWhiteSpace(secrets.OpenAiAdminKey))
                ? secrets.OpenAiAdminKey.Trim()
                : Environment.GetEnvironmentVariable("OPENAI_ADMIN_KEY");

            if (string.IsNullOrWhiteSpace(adminKey))
            {
                string standardKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
                if (!string.IsNullOrWhiteSpace(standardKey))
                {
                    return new AiProviderUsage
                    {
                        ProviderName = "OpenAI",
                        State = AiProviderState.Unavailable,
                        PrimaryMetric = "Key set",
                        SecondaryMetric = "Admin key needed for usage"
                    };
                }

                return new AiProviderUsage
                {
                    ProviderName = "OpenAI",
                    State = AiProviderState.NotConfigured,
                    PrimaryMetric = "Not connected",
                    SecondaryMetric = "No admin key"
                };
            }

            try
            {
                DateTime utcToday = DateTime.UtcNow.Date;
                long unixStart = (long)(utcToday - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                string url = string.Format(
                    CultureInfo.InvariantCulture,
                    "https://api.openai.com/v1/organization/usage/completions?start_time={0}&bucket_width=1d&limit=1",
                    unixStart);

                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminKey);
                    using (HttpResponseMessage resp = await Http.SendAsync(req))
                    {
                        if (!resp.IsSuccessStatusCode)
                        {
                            return new AiProviderUsage
                            {
                                ProviderName = "OpenAI",
                                State = AiProviderState.Unavailable,
                                PrimaryMetric = "Unavailable",
                                SecondaryMetric = string.Format("HTTP {0}", (int)resp.StatusCode)
                            };
                        }

                        string json = await resp.Content.ReadAsStringAsync();
                        Dictionary<string, object> root = JsonHelper.ParseObject(json);
                        object[] buckets = JsonHelper.GetArray(root, "data");

                        long tokens = 0;
                        long requests = 0;
                        if (buckets != null)
                        {
                            foreach (object b in buckets)
                            {
                                Dictionary<string, object> bucket = b as Dictionary<string, object>;
                                object[] results = JsonHelper.GetArray(bucket, "results");
                                if (results == null) continue;
                                foreach (object r in results)
                                {
                                    Dictionary<string, object> item = r as Dictionary<string, object>;
                                    tokens += JsonHelper.GetInt(item, "input_tokens", 0);
                                    tokens += JsonHelper.GetInt(item, "output_tokens", 0);
                                    requests += JsonHelper.GetInt(item, "num_model_requests", 0);
                                }
                            }
                        }

                        return new AiProviderUsage
                        {
                            ProviderName = "OpenAI",
                            State = AiProviderState.Connected,
                            PrimaryMetric = FormatTokens(tokens) + " today",
                            SecondaryMetric = string.Format("{0} requests", requests)
                        };
                    }
                }
            }
            catch
            {
                return new AiProviderUsage
                {
                    ProviderName = "OpenAI",
                    State = AiProviderState.Unavailable,
                    PrimaryMetric = "Unavailable",
                    SecondaryMetric = "Network error"
                };
            }
        }

        private static string FormatTokens(long tokens)
        {
            if (tokens >= 1000000)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:F2}M tok", tokens / 1000000.0);
            }
            if (tokens >= 1000)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:F1}k tok", tokens / 1000.0);
            }
            return string.Format("{0} tok", tokens);
        }
    }
}
