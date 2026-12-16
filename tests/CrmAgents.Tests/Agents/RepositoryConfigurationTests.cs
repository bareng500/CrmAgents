using System;
using System.IO;
using System.Linq;
using CrmAgents.Core.Access;
using CrmAgents.Core.Agents;
using CrmAgents.Core.Configuration;
using CrmAgents.Core.Tools;
using Xunit;

namespace CrmAgents.Tests.Agents
{
    /// <summary>
    /// Depodaki gerçek ajanlar/ajanlar.json ve promptlar için tutarlılık testleri. Katalog kod değişikliği
    /// olmadan düzenlenebildiği için yazım hataları ancak çalışma anında (ajan başladıktan sonra) ortaya çıkardı;
    /// bu testler onları CI'da yakalar.
    /// </summary>
    public class RepositoryConfigurationTests
    {
        private static readonly string RepoRoot =
            RunnerSettings.FindWorkspaceRoot(AppDomain.CurrentDomain.BaseDirectory);

        private static readonly RunnerSettings Settings = new RunnerSettings { WorkspaceRoot = RepoRoot, Offline = true };

        private static AgentCatalog LoadCatalog()
            => AgentCatalog.Load(Path.Combine(RepoRoot, Settings.AgentsFolder));

        [Fact]
        public void Depo_koku_cozum_dosyasindan_bulunur()
        {
            Assert.True(File.Exists(Path.Combine(RepoRoot, RunnerSettings.SolutionFileName)), "Depo kökü bulunamadı: " + RepoRoot);
        }

        [Fact]
        public void Katalog_yuklenir_ve_dort_temel_ajani_icerir()
        {
            var ids = LoadCatalog().Agents.Select(a => a.Id).ToList();

            foreach (var id in new[] { "talep-analiz", "plugin-gelistirici", "workflow-gelistirici", "cozum-paketleyici" })
                Assert.Contains(id, ids);
        }

        [Fact]
        public void Pipeline_asamalari_analiz_gelistirme_paketleme_sirasini_korur()
        {
            var catalog = LoadCatalog();

            Assert.True(catalog.Find("talep-analiz").Stage < catalog.Find("plugin-gelistirici").Stage);
            Assert.Equal(catalog.Find("plugin-gelistirici").Stage, catalog.Find("workflow-gelistirici").Stage);
            Assert.True(catalog.Find("workflow-gelistirici").Stage < catalog.Find("cozum-paketleyici").Stage);
        }

        [Fact]
        public void Her_ajanin_sistem_promptu_olusturulabilir()
        {
            var catalog = LoadCatalog();
            foreach (var agent in catalog.Agents)
                Assert.False(string.IsNullOrWhiteSpace(catalog.BuildSystemPrompt(agent)), agent.Id + " promptu boş.");
        }

        [Fact]
        public void Katalogdaki_tum_araclar_kayitli()
        {
            var registry = ToolRegistry.CreateDefault();
            var unknown = LoadCatalog().Agents
                .SelectMany(a => a.Tools.Where(t => !registry.Contains(t)).Select(t => a.Id + ": " + t))
                .ToList();

            Assert.True(unknown.Count == 0, "Bilinmeyen araçlar: " + string.Join(", ", unknown));
        }

        [Fact]
        public void Listelenen_her_aracin_istedigi_yetki_erisim_profilinde_var()
        {
            // Yetkisi olmayan araç çalışma anında sessizce düşürülür; ajan beklediği aracı bulamaz.
            var registry = ToolRegistry.CreateDefault();
            var missing = (from agent in LoadCatalog().Agents
                           let guard = new AccessGuard(agent, Settings)
                           from tool in registry.All
                           where agent.Tools.Contains(tool.Name, StringComparer.OrdinalIgnoreCase)
                                 && !guard.HasPermission(tool.Permission)
                           select agent.Id + ": " + tool.Name + " (" + tool.Permission + ")").ToList();

            Assert.True(missing.Count == 0, "Yetkisi verilmemiş araçlar: " + string.Join(", ", missing));
        }

        [Fact]
        public void CRM_araci_kullanan_ajanin_CRM_baglantisi_tanimli()
        {
            var registry = ToolRegistry.CreateDefault();
            foreach (var agent in LoadCatalog().Agents)
            {
                var usesCrm = registry.All.Any(t => t.Permission != ToolPermission.FileSystem
                                                     && agent.Tools.Contains(t.Name, StringComparer.OrdinalIgnoreCase));
                if (usesCrm)
                    Assert.False(string.IsNullOrWhiteSpace(agent.Access.CrmConnection), agent.Id + " için crmBaglantisi tanımlı değil.");
            }
        }

        [Fact]
        public void Paralel_calisan_ajanlarin_yazma_klasorleri_cakismaz()
        {
            // Paralel modda dört ajan aynı anda çalışır; yazma klasörleri iç içe olursa birbirlerinin dosyalarını ezebilirler.
            var roots = LoadCatalog().Agents
                .SelectMany(a => a.Access.FileSystem.Write.Select(w => new { a.Id, Path = Normalize(w) }))
                .ToList();

            var overlaps = (from x in roots
                            from y in roots
                            where x.Id != y.Id
                                  && (x.Path == y.Path || x.Path.StartsWith(y.Path + "/", StringComparison.Ordinal))
                            select x.Id + " (" + x.Path + ") ↔ " + y.Id + " (" + y.Path + ")").ToList();

            Assert.True(overlaps.Count == 0, "Çakışan yazma klasörleri: " + string.Join("; ", overlaps));
        }

        [Fact]
        public void Hicbir_ajan_ajan_tanimlarini_degistiremez()
        {
            var catalog = LoadCatalog();
            foreach (var agent in catalog.Agents)
            {
                var guard = new AccessGuard(agent, Settings);
                Assert.Throws<ToolException>(() => guard.ResolveForWrite("ajanlar/ajanlar.json"));
                Assert.Throws<ToolException>(() => guard.ResolveForWrite("ajanlar/promptlar/" + agent.Id + ".md"));
            }
        }

        [Fact]
        public void Okuma_klasorlerindeki_gizli_dosyalar_hicbir_ajana_acilmaz()
        {
            foreach (var agent in LoadCatalog().Agents)
            {
                var guard = new AccessGuard(agent, Settings);
                Assert.Throws<ToolException>(() => guard.ResolveForRead("src/CrmKey.snk"));
                Assert.Throws<ToolException>(() => guard.ResolveForRead("src/CrmAgents.Runner/App.config"));
            }
        }

        [Fact]
        public void Ornek_talep_dosyasi_yuklenir()
        {
            var talep = Core.Orchestration.TalepDocument.Load(RepoRoot, "talepler/TLP-2026-001.md");

            Assert.Equal("TLP-2026-001", talep.TalepNo);
            Assert.False(string.IsNullOrWhiteSpace(talep.Content));
        }

        private static string Normalize(string path) => path.Replace('\\', '/').Trim('/').ToLowerInvariant();
    }
}
