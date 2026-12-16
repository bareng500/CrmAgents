using System;
using System.Collections.Generic;
using System.Linq;
using CrmAgents.Core.Agents;
using CrmAgents.Core.Orchestration;
using CrmAgents.Runner;
using Xunit;

namespace CrmAgents.Tests.Runner
{
    public class CommandLineOptionsTests
    {
        [Fact]
        public void Varsayilanlar_paralel_mod_ve_dryrun()
        {
            var o = CommandLineOptions.Parse(new[] { "--talep", @"talepler\TLP-2026-001.md" });

            Assert.Equal(@"talepler\TLP-2026-001.md", o.TalepPath);
            Assert.Equal(RunMode.Parallel, o.Mode);
            Assert.Empty(o.AgentIds);
            Assert.False(o.Offline);
            Assert.False(o.ApplyCrmChanges);
            Assert.Null(o.MaxParallel);
            Assert.False(o.ListAgents);
            Assert.False(o.ShowHelp);
        }

        [Fact]
        public void Tum_secenekler_kisa_ve_uzun_adlariyla_okunur()
        {
            var o = CommandLineOptions.Parse(new[]
            {
                "-t", "talepler/a.md", "-a", "talep-analiz, plugin-gelistirici;workflow-gelistirici",
                "-m", "pipeline", "--paralel", "2", "--cevrimdisi", "--uygula",
            });

            Assert.Equal("talepler/a.md", o.TalepPath);
            Assert.Equal(new[] { "talep-analiz", "plugin-gelistirici", "workflow-gelistirici" }, o.AgentIds);
            Assert.Equal(RunMode.Pipeline, o.Mode);
            Assert.Equal(2, o.MaxParallel);
            Assert.True(o.Offline);
            Assert.True(o.ApplyCrmChanges);
        }

        [Theory]
        [InlineData("paralel", RunMode.Parallel)]
        [InlineData("PARALLEL", RunMode.Parallel)]
        [InlineData("pipeline", RunMode.Pipeline)]
        [InlineData("asamali", RunMode.Pipeline)]
        public void Mod_adlari_buyuk_kucuk_harfe_duyarsizdir(string mode, RunMode expected)
        {
            Assert.Equal(expected, CommandLineOptions.Parse(new[] { "-t", "a.md", "--MOD", mode }).Mode);
        }

        [Fact]
        public void Ajanlar_parametresi_tekrarlanabilir()
        {
            var o = CommandLineOptions.Parse(new[] { "-t", "a.md", "-a", "x", "--ajanlar", "y" });

            Assert.Equal(new[] { "x", "y" }, o.AgentIds);
        }

        [Fact]
        public void Offline_ingilizce_takma_adi_desteklenir()
        {
            Assert.True(CommandLineOptions.Parse(new[] { "-t", "a.md", "--offline" }).Offline);
        }

        [Theory]
        [InlineData("--liste")]
        [InlineData("-l")]
        public void Liste_icin_talep_gerekmez(string arg)
        {
            Assert.True(CommandLineOptions.Parse(new[] { arg }).ListAgents);
        }

        [Theory]
        [InlineData("--yardim")]
        [InlineData("--help")]
        [InlineData("-h")]
        [InlineData("/?")]
        public void Yardim_icin_talep_gerekmez(string arg)
        {
            Assert.True(CommandLineOptions.Parse(new[] { arg }).ShowHelp);
        }

        [Theory]
        [InlineData(new string[0], "--talep parametresi zorunludur")]
        [InlineData(new[] { "--talep" }, "--talep için değer eksik")]
        [InlineData(new[] { "-t", "a.md", "--mod", "sirali" }, "Geçersiz mod: sirali")]
        [InlineData(new[] { "-t", "a.md", "--paralel", "0" }, "--paralel pozitif")]
        [InlineData(new[] { "-t", "a.md", "--paralel", "iki" }, "--paralel pozitif")]
        [InlineData(new[] { "-t", "a.md", "--ajanlar", " , ; " }, "en az bir ajan")]
        [InlineData(new[] { "-t", "a.md", "--dryrun" }, "Bilinmeyen parametre: --dryrun")]
        public void Hatali_kullanim_anlasilir_mesajla_reddedilir(string[] args, string expected)
        {
            var ex = Assert.Throws<ArgumentException>(() => CommandLineOptions.Parse(args));

            Assert.Contains(expected, ex.Message);
        }
    }

    public class SelectAgentsTests
    {
        private static AgentCatalog Catalog()
        {
            var catalog = new AgentCatalog();
            catalog.Agents.Add(TestAgents.Create(id: "talep-analiz"));
            catalog.Agents.Add(TestAgents.Create(id: "plugin-gelistirici"));
            catalog.Agents.Add(TestAgents.Create(id: "cozum-paketleyici"));
            return catalog;
        }

        [Fact]
        public void Ajan_verilmezse_tum_katalog_secilir()
        {
            var catalog = Catalog();

            Assert.Same(catalog.Agents, Program.SelectAgents(catalog, new List<string>()));
        }

        [Fact]
        public void Verilen_sirayla_secilir_tekrarlanan_ajan_bir_kez_calisir()
        {
            var selected = Program.SelectAgents(Catalog(), new List<string> { "cozum-paketleyici", "Talep-Analiz", "talep-analiz" });

            Assert.Equal(new[] { "cozum-paketleyici", "talep-analiz" }, selected.Select(a => a.Id));
        }

        [Fact]
        public void Bilinmeyen_ajan_listeye_yonlendiren_hata_verir()
        {
            var ex = Assert.Throws<ArgumentException>(() => Program.SelectAgents(Catalog(), new List<string> { "test-ajani" }));

            Assert.Contains("Ajan bulunamadı: test-ajani", ex.Message);
            Assert.Contains("--liste", ex.Message);
        }
    }
}
