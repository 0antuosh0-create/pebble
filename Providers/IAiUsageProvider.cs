using System.Threading.Tasks;
using Pebble.Models;

namespace Pebble.Providers
{
    public interface IAiUsageProvider
    {
        string Name { get; }
        Task<AiProviderUsage> FetchUsageAsync(LocalAiSecrets secrets, AppSettings settings);
    }
}
