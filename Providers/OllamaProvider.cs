using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using Pebble.Models;
using Pebble.Services;

namespace Pebble.Providers
{
    public class OllamaProvider : IAiUsageProvider
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };

        public string Name
        {
            get { return "Ollama (Local)"; }
        }

        public async Task<AiProviderUsage> FetchUsageAsync(LocalAiSecrets secrets, AppSettings settings)
        {
            string baseUrl = (secrets != null && !string.IsNullOrWhiteSpace(secrets.OllamaBaseUrl))
                ? secrets.OllamaBaseUrl.TrimEnd('/')
                : "http://127.0.0.1:11434";

            try
            {
                string psJson = await Http.GetStringAsync(baseUrl + "/api/ps");
                Dictionary<string, object> psRoot = JsonHelper.ParseObject(psJson);
                object[] running = JsonHelper.GetArray(psRoot, "models");

                if (running != null && running.Length > 0)
                {
                    Dictionary<string, object> first = running[0] as Dictionary<string, object>;
                    string modelName = JsonHelper.GetString(first, "name", "model");
                    double vramBytes = JsonHelper.GetDouble(first, "size_vram", 0);
                    string vramText = vramBytes > 0
                        ? string.Format("{0:F1} GB VRAM", vramBytes / (1024.0 * 1024.0 * 1024.0))
                        : "loaded";

                    string extra = running.Length > 1
                        ? string.Format("{0} (+{1})", modelName, running.Length - 1)
                        : modelName;

                    return new AiProviderUsage
                    {
                        ProviderName = "Ollama",
                        State = AiProviderState.Connected,
                        PrimaryMetric = extra,
                        SecondaryMetric = vramText
                    };
                }

                string tagsJson = await Http.GetStringAsync(baseUrl + "/api/tags");
                Dictionary<string, object> tagsRoot = JsonHelper.ParseObject(tagsJson);
                object[] installed = JsonHelper.GetArray(tagsRoot, "models");
                int count = installed != null ? installed.Length : 0;

                return new AiProviderUsage
                {
                    ProviderName = "Ollama",
                    State = AiProviderState.Connected,
                    PrimaryMetric = "Idle",
                    SecondaryMetric = string.Format("{0} local models", count)
                };
            }
            catch
            {
                return new AiProviderUsage
                {
                    ProviderName = "Ollama",
                    State = AiProviderState.Offline,
                    PrimaryMetric = "Offline",
                    SecondaryMetric = "Not running"
                };
            }
        }
    }
}
