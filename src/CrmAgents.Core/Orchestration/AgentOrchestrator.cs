using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CrmAgents.Core.Agents;
using CrmAgents.Core.Configuration;

namespace CrmAgents.Core.Orchestration
{
    public enum RunMode
    {
        /// <summary>Seçilen tüm ajanlar aynı anda başlar.</summary>
        Parallel,

        /// <summary>Ajanlar 'asama' değerine göre gruplanır; aynı aşamadakiler paralel, aşamalar sırayla çalışır.</summary>
        Pipeline,
    }

    /// <summary>
    /// Ajanları paralel (veya aşamalı paralel) çalıştırır. Her ajan kendi Claude konuşmasına,
    /// CRM bağlantısına ve erişim profiline sahiptir; ortak tek kaynak dosya sistemidir ve
    /// erişim profilleri ajanların farklı klasörlere yazmasını sağlar.
    /// <para>
    /// Bir ajanın başlatılamaması (ör. eksik prompt dosyası) ya da iptal, diğer ajanların sonuçlarını
    /// kaybettirmez: orkestratör istisna fırlatmak yerine o ajan için <see cref="AgentRunStatus.Failed"/>
    /// veya <see cref="AgentRunStatus.Cancelled"/> durumlu bir sonuç döndürür; böylece özet her zaman yazılır.
    /// </para>
    /// </summary>
    public sealed class AgentOrchestrator
    {
        private readonly IAgentRunner _runner;
        private readonly AgentCatalog _catalog;
        private readonly RunnerSettings _settings;

        public AgentOrchestrator(IAgentRunner runner, AgentCatalog catalog, RunnerSettings settings)
        {
            _runner = runner ?? throw new ArgumentNullException(nameof(runner));
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        public string RunId { get; } = DateTime.Now.ToString("yyyyMMdd-HHmmss");

        public Task<IReadOnlyList<AgentRunResult>> RunAsync(
            IReadOnlyList<AgentDefinition> agents, TalepDocument talep, RunMode mode, CancellationToken cancellationToken)
        {
            return mode == RunMode.Pipeline
                ? RunPipelineAsync(agents, talep, cancellationToken)
                : RunParallelAsync(agents, talep, previousResults: null, cancellationToken);
        }

        public async Task<IReadOnlyList<AgentRunResult>> RunParallelAsync(
            IReadOnlyList<AgentDefinition> agents,
            TalepDocument talep,
            IReadOnlyList<AgentRunResult> previousResults,
            CancellationToken cancellationToken)
        {
            using (var throttle = new SemaphoreSlim(Math.Max(1, _settings.MaxParallelAgents)))
            {
                var tasks = agents
                    .Select(agent => RunOneAsync(agent, talep, agents, previousResults, throttle, cancellationToken))
                    .ToList();

                return await Task.WhenAll(tasks).ConfigureAwait(false);
            }
        }

        public async Task<IReadOnlyList<AgentRunResult>> RunPipelineAsync(
            IReadOnlyList<AgentDefinition> agents, TalepDocument talep, CancellationToken cancellationToken)
        {
            var all = new List<AgentRunResult>();
            foreach (var stage in agents.GroupBy(a => a.Stage).OrderBy(g => g.Key))
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    // Kalan aşamalar başlatılmaz ama özette görünürler.
                    all.AddRange(stage.Select(a => NotRun(a, AgentRunStatus.Cancelled, "İptal edildiği için bu aşama başlatılmadı.")));
                    continue;
                }

                Console.WriteLine();
                Console.WriteLine("=== Aşama " + stage.Key + ": " + string.Join(", ", stage.Select(a => a.Id)) + " ===");
                var results = await RunParallelAsync(stage.ToList(), talep, all.ToList(), cancellationToken).ConfigureAwait(false);
                all.AddRange(results);
            }
            return all;
        }

        private async Task<AgentRunResult> RunOneAsync(
            AgentDefinition agent,
            TalepDocument talep,
            IReadOnlyList<AgentDefinition> peers,
            IReadOnlyList<AgentRunResult> previousResults,
            SemaphoreSlim throttle,
            CancellationToken cancellationToken)
        {
            try
            {
                await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // --paralel sınırı yüzünden sırada bekleyen ajan: istisna Task.WhenAll'ı düşürüp
                // biten ajanların sonuçlarını kaybettirirdi.
                return NotRun(agent, AgentRunStatus.Cancelled, "Sırası gelmeden iptal edildi.");
            }

            try
            {
                string systemPrompt;
                string task;
                try
                {
                    systemPrompt = _catalog.BuildSystemPrompt(agent);
                    task = BuildTaskMessage(agent, talep, peers, previousResults);
                }
                catch (Exception ex)
                {
                    return NotRun(agent, AgentRunStatus.Failed, "Ajan başlatılamadı: " + ex.Message);
                }

                return await _runner.RunAsync(agent, systemPrompt, task, RunId, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return NotRun(agent, AgentRunStatus.Cancelled, "İptal edildi.");
            }
            catch (Exception ex)
            {
                // Çalıştırıcının kendi yakalayamadığı hatalar (ör. günlük dosyası açılamadı) yalnızca bu ajanı etkiler.
                return NotRun(agent, AgentRunStatus.Failed, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                throttle.Release();
            }
        }

        private static AgentRunResult NotRun(AgentDefinition agent, AgentRunStatus status, string message)
            => new AgentRunResult(agent) { Status = status, ErrorMessage = message };

        internal static string BuildTaskMessage(
            AgentDefinition agent,
            TalepDocument talep,
            IReadOnlyList<AgentDefinition> peers,
            IReadOnlyList<AgentRunResult> previousResults)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Görev");
            sb.AppendLine();
            sb.AppendLine("Aşağıdaki talep için kendi rolünün gerektirdiği çıktıları üret.");
            sb.AppendLine();
            sb.AppendLine("- Talep No: " + talep.TalepNo);
            sb.AppendLine("- Talep dosyası: `" + talep.RelativePath + "`");
            sb.AppendLine("- Tarih: " + DateTime.Now.ToString("yyyy-MM-dd"));

            var others = peers.Where(p => !string.Equals(p.Id, agent.Id, StringComparison.OrdinalIgnoreCase)).ToList();
            if (others.Count > 0)
                sb.AppendLine("- Seninle aynı anda çalışan ajanlar: " + string.Join(", ", others.Select(o => o.DisplayName + " (" + o.Id + ")")));

            var writable = agent.Access?.FileSystem?.Write ?? new List<string>();
            sb.AppendLine("- Yazabileceğin klasörler: " + (writable.Count == 0 ? "(yok)" : string.Join(", ", writable.Select(w => "`" + w + "`"))));
            sb.AppendLine();

            if (previousResults != null && previousResults.Count > 0)
            {
                sb.AppendLine("## Önceki aşamaların çıktıları");
                sb.AppendLine();
                foreach (var r in previousResults)
                {
                    sb.AppendLine("### " + r.Agent.DisplayName + " — " + r.Status);
                    foreach (var file in r.WrittenFiles)
                        sb.AppendLine("- `" + file + "`");
                    if (!string.IsNullOrWhiteSpace(r.FinalReport))
                    {
                        sb.AppendLine();
                        sb.AppendLine("<rapor ajan=\"" + r.Agent.Id + "\">");
                        sb.AppendLine(r.FinalReport);
                        sb.AppendLine("</rapor>");
                    }
                    sb.AppendLine();
                }
            }

            sb.AppendLine("## Talep metni");
            sb.AppendLine();
            sb.AppendLine("<talep>");
            sb.AppendLine(talep.Content);
            sb.AppendLine("</talep>");
            return sb.ToString();
        }
    }
}
