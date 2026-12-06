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
    public class OpenRouterProvider : IAiUsageProvider
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

        public string Name
        {
            get { return "OpenRouter"; }
        }

        public async Task<AiProviderUsage> FetchUsageAsync(LocalAiSecrets secrets, AppSettings settings)
        {
            string key = (secrets != null && !string.IsNullOrWhiteSpace(secrets.OpenRouterApiKey))
                ? secrets.OpenRouterApiKey.Trim()
                : Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");

            if (string.IsNullOrWhiteSpace(key))
            {
                return new AiProviderUsage
                {
                    ProviderName = "OpenRouter",
                    State = AiProviderState.NotConfigured,
                    PrimaryMetric = "Not connected",
                    SecondaryMetric = "No API key"
                };
            }

            try
            {
                using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, "https://openrouter.ai/api/v1/key"))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                    using (HttpResponseMessage resp = await Http.SendAsync(req))
                    {
                        if (!resp.IsSuccessStatusCode)
                        {
                            return new AiProviderUsage
                            {
                                ProviderName = "OpenRouter",
                                State = AiProviderState.Unavailable,
                                PrimaryMetric = "Unavailable",
                                SecondaryMetric = string.Format("HTTP {0}", (int)resp.StatusCode)
                            };
                        }

                        string json = await resp.Content.ReadAsStringAsync();
                        Dictionary<string, object> root = JsonHelper.ParseObject(json);
                        Dictionary<string, object> data = JsonHelper.GetDict(root, "data");
                        if (data == null)
                        {
                            return new AiProviderUsage
                            {
                                ProviderName = "OpenRouter",
                                State = AiProviderState.Unavailable,
                                PrimaryMetric = "Unavailable",
                                SecondaryMetric = "Unexpected response"
                            };
                        }

                        double usage = JsonHelper.GetDouble(data, "usage", 0);
                        bool hasLimit = data.ContainsKey("limit") && data["limit"] != null;
                        string primary = string.Format(CultureInfo.InvariantCulture, "${0:F2} used", usage);
                        string secondary = hasLimit
                            ? string.Format(CultureInfo.InvariantCulture, "of ${0:F2} limit", JsonHelper.GetDouble(data, "limit", 0))
                            : (JsonHelper.GetBool(data, "is_free_tier", false) ? "Free tier" : "Active key");

                        return new AiProviderUsage
                        {
                            ProviderName = "OpenRouter",
                            State = AiProviderState.Connected,
                            PrimaryMetric = primary,
                            SecondaryMetric = secondary
                        };
                    }
                }
            }
            catch
            {
                return new AiProviderUsage
                {
                    ProviderName = "OpenRouter",
                    State = AiProviderState.Unavailable,
                    PrimaryMetric = "Unavailable",
                    SecondaryMetric = "Network error"
                };
            }
        }
    }
}
