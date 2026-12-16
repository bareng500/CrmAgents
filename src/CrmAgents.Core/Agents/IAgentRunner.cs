using System.Threading;
using System.Threading.Tasks;

namespace CrmAgents.Core.Agents
{
    /// <summary>
    /// Tek bir ajanı baştan sona çalıştıran bileşen. Gerçek uygulaması Claude API ile konuşan
    /// <see cref="AgentRunner"/>'dır; orkestratör bu arayüze bağlı olduğu için testlerde API'ye
    /// gitmeyen bir sahte çalıştırıcı kullanılabilir.
    /// </summary>
    public interface IAgentRunner
    {
        /// <summary>
        /// Ajanı çalıştırır. Beklenen hatalar (API, araç, iptal) istisna olarak fırlatılmaz;
        /// sonuç nesnesinin <see cref="AgentRunResult.Status"/> alanına yansıtılır.
        /// </summary>
        Task<AgentRunResult> RunAsync(
            AgentDefinition agent,
            string systemPrompt,
            string taskMessage,
            string runId,
            CancellationToken cancellationToken);
    }
}
