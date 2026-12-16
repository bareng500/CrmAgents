using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CrmAgents.Core.Access;
using CrmAgents.Core.Agents;
using CrmAgents.Core.Tools;
using Xunit;

namespace CrmAgents.Tests.Tools
{
    public class ToolRegistryTests : IDisposable
    {
        private readonly TempWorkspace _ws = new TempWorkspace();

        public void Dispose() => _ws.Dispose();

        private sealed class FakeTool : IAgentTool
        {
            public FakeTool(string name, ToolPermission permission)
            {
                Name = name;
                Permission = permission;
            }

            public string Name { get; }
            public string Description => "test";
            public ToolSchema Schema { get; } = new ToolSchema();
            public ToolPermission Permission { get; }
            public Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken) => Task.FromResult("ok");
        }

        private static readonly ToolRegistry Registry = new ToolRegistry(new IAgentTool[]
        {
            new FakeTool("dosya", ToolPermission.FileSystem),
            new FakeTool("metadata", ToolPermission.CrmReadMetadata),
            new FakeTool("sorgu", ToolPermission.CrmQueryData),
            new FakeTool("cozum", ToolPermission.CrmManageSolutions),
        });

        private string[] Resolve(AgentDefinition agent, bool crmAvailable)
        {
            using (var log = new AgentLogger(agent, _ws.Settings(), "test"))
            {
                var guard = new AccessGuard(agent, _ws.Settings());
                return Registry.ResolveFor(agent, guard, crmAvailable, log).Select(t => t.Name).ToArray();
            }
        }

        [Fact]
        public void Yalnizca_listelenen_ve_yetkisi_olan_araclar_verilir()
        {
            var agent = TestAgents.Create(crm: c => { c.ReadMetadata = true; c.QueryData = false; },
                tools: new[] { "dosya", "metadata", "sorgu" });

            Assert.Equal(new[] { "dosya", "metadata" }, Resolve(agent, crmAvailable: true));
        }

        [Fact]
        public void CRM_baglantisi_yoksa_yalnizca_dosya_araclari_verilir()
        {
            var agent = TestAgents.Create(crm: c => { c.ReadMetadata = true; c.QueryData = true; c.ManageSolutions = true; },
                tools: new[] { "dosya", "metadata", "sorgu", "cozum" });

            Assert.Equal(new[] { "dosya" }, Resolve(agent, crmAvailable: false));
        }

        [Fact]
        public void Bilinmeyen_arac_atlanir_tekrarlanan_arac_bir_kez_verilir()
        {
            var agent = TestAgents.Create(tools: new[] { "dosya", "DOSYA", "olmayan-arac" });

            Assert.Equal(new[] { "dosya" }, Resolve(agent, crmAvailable: true));
        }

        [Fact]
        public void Arac_adlari_buyuk_kucuk_harfe_duyarsizdir()
        {
            Assert.True(Registry.Contains("METADATA"));
            Assert.False(Registry.Contains("yok"));
        }

        [Fact]
        public void Ayni_adli_iki_arac_kaydedilemez()
        {
            Assert.Throws<ArgumentException>(() => new ToolRegistry(new IAgentTool[]
            {
                new FakeTool("a", ToolPermission.FileSystem),
                new FakeTool("A", ToolPermission.FileSystem),
            }));
        }

        [Fact]
        public void Varsayilan_kayit_on_uc_araci_icerir()
        {
            var names = ToolRegistry.CreateDefault().All.Select(t => t.Name).ToList();

            Assert.Equal(13, names.Count);
            Assert.Contains("write_file", names);
            Assert.Contains("crm_export_solution", names);
        }
    }
}
