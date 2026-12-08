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
    /// </summary>
    public sealed class AgentOrchestrator
    {
        private readonly AgentRunner _runner;
        private readonly AgentCatalog _catalog;
        private readonly RunnerSettings _settings;

        public AgentOrchestrator(AgentRunner runner, AgentCatalog catalog, RunnerSettings settings)
        {
            _runner = runner;
            _catalog = catalog;
            _settings = settings;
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
                var tasks = agents.Select(async agent =>
                {
                    await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        var systemPrompt = _catalog.BuildSystemPrompt(agent);
                        var task = BuildTaskMessage(agent, talep, agents, previousResults);
                        return await _runner.RunAsync(agent, systemPrompt, task, RunId, cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        throttle.Release();
                    }
                }).ToList();

                return await Task.WhenAll(tasks).ConfigureAwait(false);
            }
        }

        public async Task<IReadOnlyList<AgentRunResult>> RunPipelineAsync(
            IReadOnlyList<AgentDefinition> agents, TalepDocument talep, CancellationToken cancellationToken)
        {
            var all = new List<AgentRunResult>();
            foreach (var stage in agents.GroupBy(a => a.Stage).OrderBy(g => g.Key))
            {
                cancellationToken.ThrowIfCancellationRequested();
                Console.WriteLine();
                Console.WriteLine("=== Aşama " + stage.Key + ": " + string.Join(", ", stage.Select(a => a.Id)) + " ===");
                var results = await RunParallelAsync(stage.ToList(), talep, all, cancellationToken).ConfigureAwait(false);
                all.AddRange(results);
            }
            return all;
        }

        private static string BuildTaskMessage(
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

            sb.AppendLine("- Yazabileceğin klasörler: " + string.Join(", ", agent.Access.FileSystem.Write.Select(w => "`" + w + "`")));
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
