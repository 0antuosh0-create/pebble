using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Threading.Tasks;
using Pebble.Models;
using Pebble.Services;

namespace Pebble.Providers
{
    public class AnthropicProvider : IAiUsageProvider
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

        public string Name
        {
            get { return "Anthropic"; }
        }

        public async Task<AiProviderUsage> FetchUsageAsync(LocalAiSecrets secrets, AppSettings settings)
        {
            string adminKey = (secrets != null && !string.IsNullOrWhiteSpace(secrets.AnthropicAdminKey))
                ? secrets.AnthropicAdminKey.Trim()
                : Environment.GetEnvironmentVariable("ANTHROPIC_ADMIN_KEY");

            if (string.IsNullOrWhiteSpace(adminKey))
            {
                string standardKey = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
                if (!string.IsNullOrWhiteSpace(standardKey))
                {
                    return new AiProviderUsage
                    {
                        ProviderName = "Anthropic",
                        State = AiProviderState.Unavailable,
                        PrimaryMetric = "Key set",
                        SecondaryMetric = "Admin key needed for usage"
                    };
                }

                return new AiProviderUsage
                {
                    ProviderName = "Anthropic",
                    State = AiProviderState.NotConfigured,
                    PrimaryMetric = "Not connected",
                    SecondaryMetric = "No admin key"
                };
            }

            try
            {
                string startIso = DateTime.UtcNow.Date.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                string url = string.Format(
                    "https://api.anthropic.com/v1/organizations/usage_report/messages?starting_at={0}&bucket_width=1d",
                    Uri.EscapeDataString(startIso));

                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    req.Headers.Add("x-api-key", adminKey);
                    req.Headers.Add("anthropic-version", "2023-06-01");

                    using (HttpResponseMessage resp = await Http.SendAsync(req))
                    {
                        if (!resp.IsSuccessStatusCode)
                        {
                            return new AiProviderUsage
                            {
                                ProviderName = "Anthropic",
                                State = AiProviderState.Unavailable,
                                PrimaryMetric = "Unavailable",
                                SecondaryMetric = string.Format("HTTP {0}", (int)resp.StatusCode)
                            };
                        }

                        string json = await resp.Content.ReadAsStringAsync();
                        Dictionary<string, object> root = JsonHelper.ParseObject(json);
                        object[] buckets = JsonHelper.GetArray(root, "data");

                        long tokens = 0;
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
                                    tokens += JsonHelper.GetInt(item, "uncached_input_tokens", 0);
                                    tokens += JsonHelper.GetInt(item, "cache_read_input_tokens", 0);
                                    tokens += JsonHelper.GetInt(item, "output_tokens", 0);
                                }
                            }
                        }

                        string metric = tokens >= 1000
                            ? string.Format(CultureInfo.InvariantCulture, "{0:F1}k tok today", tokens / 1000.0)
                            : string.Format("{0} tok today", tokens);

                        return new AiProviderUsage
                        {
                            ProviderName = "Anthropic",
                            State = AiProviderState.Connected,
                            PrimaryMetric = metric,
                            SecondaryMetric = "API usage"
                        };
                    }
                }
            }
            catch
            {
                return new AiProviderUsage
                {
                    ProviderName = "Anthropic",
                    State = AiProviderState.Unavailable,
                    PrimaryMetric = "Unavailable",
                    SecondaryMetric = "Network error"
                };
            }
        }
    }
}
