using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Pebble.Models;
using Pebble.Providers;

namespace Pebble.Services
{
    public class AiUsageService
    {
        private readonly List<IAiUsageProvider> _providers;

        public AiUsageService()
        {
            _providers = new List<IAiUsageProvider>
            {
                new OllamaProvider(),
                new OpenRouterProvider(),
                new OpenAiProvider(),
                new AnthropicProvider(),
                new LocalLogsProvider()
            };
        }

        public async Task<AiUsageSnapshot> FetchAllAsync(LocalAiSecrets secrets, AppSettings settings)
        {
            AiUsageSnapshot snapshot = new AiUsageSnapshot();
            snapshot.UpdatedAt = DateTime.Now;

            List<Task<AiProviderUsage>> tasks = new List<Task<AiProviderUsage>>();
            foreach (IAiUsageProvider provider in _providers)
            {
                tasks.Add(SafeFetchAsync(provider, secrets, settings));
            }

            AiProviderUsage[] results = await Task.WhenAll(tasks.ToArray());
            snapshot.Providers.AddRange(results);
            return snapshot;
        }

        private static async Task<AiProviderUsage> SafeFetchAsync(IAiUsageProvider provider, LocalAiSecrets secrets, AppSettings settings)
        {
            try
            {
                return await provider.FetchUsageAsync(secrets, settings);
            }
            catch
            {
                return new AiProviderUsage
                {
                    ProviderName = provider.Name,
                    State = AiProviderState.Unavailable,
                    PrimaryMetric = "Unavailable",
                    SecondaryMetric = "Error"
                };
            }
        }
    }
}
