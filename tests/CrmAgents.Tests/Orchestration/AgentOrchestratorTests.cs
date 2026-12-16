using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CrmAgents.Core.Agents;
using CrmAgents.Core.Orchestration;
using Xunit;

namespace CrmAgents.Tests.Orchestration
{
    public class AgentOrchestratorTests : IDisposable
    {
        private readonly TempWorkspace _ws = new TempWorkspace();

        public void Dispose() => _ws.Dispose();

        /// <summary>Claude API'ye gitmeyen çalıştırıcı: davranışı her test kendisi belirler.</summary>
        private sealed class FakeRunner : IAgentRunner
        {
            private int _running;

            public Func<AgentDefinition, string, CancellationToken, Task<AgentRunResult>> Behavior { get; set; }
            public ConcurrentQueue<string> Started { get; } = new ConcurrentQueue<string>();
            public ConcurrentDictionary<string, string> TaskMessages { get; } = new ConcurrentDictionary<string, string>();
            public ConcurrentDictionary<string, string> SystemPrompts { get; } = new ConcurrentDictionary<string, string>();
            public int MaxConcurrent { get; private set; }

            public async Task<AgentRunResult> RunAsync(AgentDefinition agent, string systemPrompt, string taskMessage, string runId, CancellationToken ct)
            {
                Started.Enqueue(agent.Id);
                TaskMessages[agent.Id] = taskMessage;
                SystemPrompts[agent.Id] = systemPrompt;
                var now = Interlocked.Increment(ref _running);
                lock (this) MaxConcurrent = Math.Max(MaxConcurrent, now);
                try
                {
                    return Behavior != null
                        ? await Behavior(agent, taskMessage, ct)
                        : new AgentRunResult(agent) { Status = AgentRunStatus.Completed, FinalReport = agent.Id + " raporu" };
                }
                finally
                {
                    Interlocked.Decrement(ref _running);
                }
            }
        }

        private AgentCatalog Catalog(params (string id, int stage)[] agents)
        {
            _ws.Write("ajanlar/promptlar/_ortak.md", "ortak");
            foreach (var a in agents)
                _ws.Write("ajanlar/promptlar/" + a.id + ".md", a.id + " promptu");
            var json = "{ \"ajanlar\": [" + string.Join(",", agents.Select(a =>
                "{ \"id\": \"" + a.id + "\", \"asama\": " + a.stage + ", \"erisim\": { \"dosyaSistemi\": { \"yazma\": [ \"ciktilar/" + a.id + "\" ] } } }")) + "] }";
            _ws.Write("ajanlar/ajanlar.json", json);
            return AgentCatalog.Load(_ws.Full("ajanlar"));
        }

        private TalepDocument Talep()
        {
            _ws.Write("talepler/TLP-2026-042.md", "# Talep\nTeklif onayında e-posta gönderilsin.");
            return TalepDocument.Load(_ws.Root, "talepler/TLP-2026-042.md");
        }

        [Fact]
        public async Task Paralel_mod_tum_ajanlari_calistirir_ve_sonuclari_ajan_sirasiyla_dondurur()
        {
            var catalog = Catalog(("a", 1), ("b", 2), ("c", 3));
            var runner = new FakeRunner();

            var results = await new AgentOrchestrator(runner, catalog, _ws.Settings())
                .RunAsync(catalog.Agents, Talep(), RunMode.Parallel, CancellationToken.None);

            Assert.Equal(new[] { "a", "b", "c" }, results.Select(r => r.Agent.Id));
            Assert.All(results, r => Assert.Equal(AgentRunStatus.Completed, r.Status));
            Assert.Equal("ortak" + Environment.NewLine + Environment.NewLine + "a promptu", runner.SystemPrompts["a"]);
        }

        [Fact]
        public async Task Paralel_calisan_ajan_sayisi_siniri_asmaz()
        {
            var catalog = Catalog(("a", 1), ("b", 1), ("c", 1), ("d", 1), ("e", 1));
            var runner = new FakeRunner
            {
                Behavior = async (agent, task, ct) =>
                {
                    await Task.Delay(60, ct);
                    return new AgentRunResult(agent) { Status = AgentRunStatus.Completed };
                },
            };

            await new AgentOrchestrator(runner, catalog, _ws.Settings(maxParallel: 2))
                .RunAsync(catalog.Agents, Talep(), RunMode.Parallel, CancellationToken.None);

            Assert.Equal(5, runner.Started.Count);
            Assert.InRange(runner.MaxConcurrent, 1, 2);
        }

        [Fact]
        public async Task Gorev_mesaji_talebi_diger_ajanlari_ve_yazma_klasorlerini_icerir()
        {
            var catalog = Catalog(("a", 1), ("b", 1));
            var runner = new FakeRunner();

            await new AgentOrchestrator(runner, catalog, _ws.Settings())
                .RunAsync(catalog.Agents, Talep(), RunMode.Parallel, CancellationToken.None);

            var message = runner.TaskMessages["a"];
            Assert.Contains("- Talep No: TLP-2026-042", message);
            Assert.Contains("- Talep dosyası: `talepler/TLP-2026-042.md`", message);
            Assert.Contains("Seninle aynı anda çalışan ajanlar: b (b)", message);
            Assert.Contains("- Yazabileceğin klasörler: `ciktilar/a`", message);
            Assert.Contains("<talep>", message);
            Assert.Contains("Teklif onayında e-posta gönderilsin.", message);
            Assert.DoesNotContain("Önceki aşamaların çıktıları", message);
        }

        [Fact]
        public async Task Pipeline_asamalari_sirayla_calistirir_ve_onceki_raporlari_aktarir()
        {
            var catalog = Catalog(("paket", 3), ("analiz", 1), ("plugin", 2), ("workflow", 2));
            var finished = new ConcurrentQueue<string>();
            var runner = new FakeRunner
            {
                Behavior = async (agent, task, ct) =>
                {
                    await Task.Delay(20, ct);
                    finished.Enqueue(agent.Id);
                    var r = new AgentRunResult(agent) { Status = AgentRunStatus.Completed, FinalReport = agent.Id + " raporu" };
                    r.WrittenFiles.Add("ciktilar/" + agent.Id + "/cikti.md");
                    return r;
                },
            };

            var results = await new AgentOrchestrator(runner, catalog, _ws.Settings())
                .RunAsync(catalog.Agents, Talep(), RunMode.Pipeline, CancellationToken.None);

            // Aşama sırası: analiz → (plugin, workflow) → paket
            var order = runner.Started.ToList();
            Assert.Equal("analiz", order[0]);
            Assert.Equal(new[] { "plugin", "workflow" }, order.Skip(1).Take(2).OrderBy(x => x));
            Assert.Equal("paket", order[3]);
            Assert.Equal("analiz", finished.First());

            // Önceki aşamaların raporları ve dosyaları sonraki aşamaya aktarılır.
            Assert.Contains("<rapor ajan=\"analiz\">", runner.TaskMessages["plugin"]);
            Assert.Contains("analiz raporu", runner.TaskMessages["plugin"]);
            Assert.Contains("- `ciktilar/analiz/cikti.md`", runner.TaskMessages["plugin"]);
            Assert.DoesNotContain("<rapor ajan=\"workflow\">", runner.TaskMessages["plugin"]);
            Assert.Contains("<rapor ajan=\"workflow\">", runner.TaskMessages["paket"]);
            Assert.DoesNotContain("Önceki aşamaların", runner.TaskMessages["analiz"]);

            // Aynı aşamadaki ajanlar birbirini "aynı anda çalışan" olarak görür.
            Assert.Contains("aynı anda çalışan ajanlar: workflow", runner.TaskMessages["plugin"]);
            Assert.Equal(new[] { "analiz", "plugin", "workflow", "paket" }, results.Select(r => r.Agent.Id));
        }

        [Fact]
        public async Task Prompt_dosyasi_eksik_ajan_basarisiz_sayilir_digerleri_calismaya_devam_eder()
        {
            var catalog = Catalog(("a", 1), ("b", 1));
            System.IO.File.Delete(_ws.Full("ajanlar/promptlar/b.md"));
            var runner = new FakeRunner();

            var results = await new AgentOrchestrator(runner, catalog, _ws.Settings())
                .RunAsync(catalog.Agents, Talep(), RunMode.Parallel, CancellationToken.None);

            Assert.Equal(AgentRunStatus.Completed, results[0].Status);
            Assert.Equal(AgentRunStatus.Failed, results[1].Status);
            Assert.Contains("prompt dosyası bulunamadı", results[1].ErrorMessage);
            Assert.Equal(new[] { "a" }, runner.Started.ToArray());
        }

        [Fact]
        public async Task Calistiricinin_beklenmeyen_hatasi_yalnizca_o_ajani_etkiler()
        {
            var catalog = Catalog(("a", 1), ("b", 1));
            var runner = new FakeRunner
            {
                Behavior = (agent, task, ct) => agent.Id == "b"
                    ? throw new System.IO.IOException("günlük dosyası kilitli")
                    : Task.FromResult(new AgentRunResult(agent) { Status = AgentRunStatus.Completed }),
            };

            var results = await new AgentOrchestrator(runner, catalog, _ws.Settings())
                .RunAsync(catalog.Agents, Talep(), RunMode.Parallel, CancellationToken.None);

            Assert.Equal(AgentRunStatus.Completed, results[0].Status);
            Assert.Equal(AgentRunStatus.Failed, results[1].Status);
            Assert.Equal("IOException: günlük dosyası kilitli", results[1].ErrorMessage);
        }

        [Fact]
        public async Task Iptalde_sirada_bekleyen_ajanlar_iptal_sayilir_ve_sonuclar_kaybolmaz()
        {
            // --paralel 1 ile üç ajan: ilki çalışırken Ctrl+C gelir, diğer ikisi sırada bekliyordur.
            var catalog = Catalog(("a", 1), ("b", 1), ("c", 1));
            using (var cts = new CancellationTokenSource())
            {
                var runner = new FakeRunner
                {
                    Behavior = (agent, task, ct) =>
                    {
                        cts.Cancel();
                        return Task.FromResult(new AgentRunResult(agent) { Status = AgentRunStatus.Cancelled });
                    },
                };

                var results = await new AgentOrchestrator(runner, catalog, _ws.Settings(maxParallel: 1))
                    .RunAsync(catalog.Agents, Talep(), RunMode.Parallel, cts.Token);

                Assert.Equal(3, results.Count);
                Assert.All(results, r => Assert.Equal(AgentRunStatus.Cancelled, r.Status));
                Assert.Single(runner.Started);
            }
        }

        [Fact]
        public async Task Calistirici_iptal_istisnasi_firlatirsa_ajan_iptal_sayilir()
        {
            var catalog = Catalog(("a", 1));
            var runner = new FakeRunner { Behavior = (agent, task, ct) => throw new OperationCanceledException() };

            var results = await new AgentOrchestrator(runner, catalog, _ws.Settings())
                .RunAsync(catalog.Agents, Talep(), RunMode.Parallel, CancellationToken.None);

            Assert.Equal(AgentRunStatus.Cancelled, results[0].Status);
        }

        [Fact]
        public async Task Pipeline_iptalinde_kalan_asamalar_baslatilmaz_ama_ozette_gorunur()
        {
            var catalog = Catalog(("analiz", 1), ("plugin", 2), ("paket", 3));
            using (var cts = new CancellationTokenSource())
            {
                var runner = new FakeRunner
                {
                    Behavior = (agent, task, ct) =>
                    {
                        cts.Cancel();
                        return Task.FromResult(new AgentRunResult(agent) { Status = AgentRunStatus.Cancelled });
                    },
                };

                var results = await new AgentOrchestrator(runner, catalog, _ws.Settings())
                    .RunAsync(catalog.Agents, Talep(), RunMode.Pipeline, cts.Token);

                Assert.Equal(new[] { "analiz", "plugin", "paket" }, results.Select(r => r.Agent.Id));
                Assert.All(results, r => Assert.Equal(AgentRunStatus.Cancelled, r.Status));
                Assert.Equal(new[] { "analiz" }, runner.Started.ToArray());
                Assert.Contains("başlatılmadı", results[2].ErrorMessage);
            }
        }

        [Fact]
        public void Yazma_klasoru_olmayan_ajan_icin_gorev_mesaji_yok_der()
        {
            var agent = TestAgents.Create(id: "okuyucu");
            var talep = Talep();

            var message = AgentOrchestrator.BuildTaskMessage(agent, talep, new[] { agent }, previousResults: null);

            Assert.Contains("- Yazabileceğin klasörler: (yok)", message);
            Assert.DoesNotContain("aynı anda çalışan", message);
        }

        [Fact]
        public void Calisma_kimligi_tarih_saat_bicimindedir()
        {
            var orchestrator = new AgentOrchestrator(new FakeRunner(), Catalog(("a", 1)), _ws.Settings());

            Assert.Matches(@"^\d{8}-\d{6}$", orchestrator.RunId);
        }
    }
}
