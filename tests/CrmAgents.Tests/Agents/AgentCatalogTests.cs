using System;
using System.IO;
using CrmAgents.Core.Agents;
using Xunit;

namespace CrmAgents.Tests.Agents
{
    public class AgentCatalogTests : IDisposable
    {
        private readonly TempWorkspace _ws = new TempWorkspace();

        public void Dispose() => _ws.Dispose();

        private AgentCatalog Load(string json)
        {
            _ws.Write("ajanlar/ajanlar.json", json);
            return AgentCatalog.Load(_ws.Full("ajanlar"));
        }

        [Fact]
        public void Varsayilanlar_ajana_uygulanir()
        {
            var catalog = Load(@"{
                ""varsayilanlar"": { ""model"": ""model-x"", ""efor"": ""medium"", ""enFazlaTur"": 7, ""enFazlaCiktiToken"": 900, ""redYedekModeli"": false },
                ""ajanlar"": [ { ""id"": ""analiz"" } ]
            }");

            var a = Assert.Single(catalog.Agents);
            Assert.Equal("analiz", a.DisplayName);
            Assert.Equal("promptlar/analiz.md", a.PromptFile);
            Assert.Equal("model-x", a.Model);
            Assert.Equal("medium", a.Effort);
            Assert.Equal(7, a.MaxTurns);
            Assert.Equal(900, a.MaxTokens);
            Assert.False(a.RefusalFallback);
            Assert.Equal(1, a.Stage);
            Assert.NotNull(a.Access.Crm);
            Assert.Empty(a.Access.FileSystem.Read);
            Assert.Empty(a.Access.FileSystem.Write);
            Assert.Equal(Path.GetFullPath(_ws.Full("ajanlar")), catalog.FolderPath);
        }

        [Fact]
        public void Ajan_ayari_varsayilani_ezer()
        {
            var catalog = Load(@"{
                ""varsayilanlar"": { ""model"": ""model-x"", ""efor"": ""high"", ""enFazlaTur"": 40 },
                ""ajanlar"": [ { ""id"": ""paket"", ""ad"": ""Paket Ajanı"", ""model"": ""model-y"", ""efor"": ""low"", ""enFazlaTur"": 3, ""asama"": 3, ""prompt"": ""ozel.md"" } ]
            }");

            var a = catalog.Agents[0];
            Assert.Equal("Paket Ajanı", a.DisplayName);
            Assert.Equal("model-y", a.Model);
            Assert.Equal("low", a.Effort);
            Assert.Equal(3, a.MaxTurns);
            Assert.Equal(3, a.Stage);
            Assert.Equal("ozel.md", a.PromptFile);
        }

        [Fact]
        public void Yorum_satirlari_ve_sondaki_virgul_kabul_edilir()
        {
            var catalog = Load(@"// katalog
            {
                ""ajanlar"": [
                    { ""id"": ""a"", ""araclar"": [ ""list_files"", ], }, // sondaki virgül
                ],
            }");

            Assert.Equal(new[] { "list_files" }, catalog.Agents[0].Tools);
        }

        [Fact]
        public void Erisim_listeleri_null_verilse_de_bos_liste_olur()
        {
            var catalog = Load(@"{ ""ajanlar"": [ { ""id"": ""a"", ""araclar"": null, ""erisim"": { ""crm"": null, ""dosyaSistemi"": { ""okuma"": null, ""yazma"": null } } } ] }");

            var a = catalog.Agents[0];
            Assert.Empty(a.Tools);
            Assert.NotNull(a.Access.Crm);
            Assert.Empty(a.Access.FileSystem.Read);
            Assert.Empty(a.Access.FileSystem.Write);
        }

        [Fact]
        public void Ayni_kimlik_iki_kez_kullanilamaz()
        {
            var ex = Assert.Throws<InvalidDataException>(() => Load(@"{ ""ajanlar"": [ { ""id"": ""analiz"" }, { ""id"": ""Analiz"" } ] }"));
            Assert.Contains("analiz", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Kimliksiz_ajan_reddedilir()
        {
            var ex = Assert.Throws<InvalidDataException>(() => Load(@"{ ""ajanlar"": [ { ""ad"": ""İsimsiz"" } ] }"));
            Assert.Contains("'id'", ex.Message);
        }

        [Theory]
        [InlineData("plugin/gelistirici")]
        [InlineData("plugin gelistirici")]
        [InlineData("..")]
        [InlineData("-baslangic")]
        public void Dosya_adina_uygun_olmayan_kimlik_reddedilir(string id)
        {
            var ex = Assert.Throws<InvalidDataException>(() => Load(@"{ ""ajanlar"": [ { ""id"": """ + id + @""" } ] }"));
            Assert.Contains("kimlik", ex.Message);
        }

        [Theory]
        [InlineData("çözüm-paketleyici")]
        [InlineData("ajan_2")]
        public void Turkce_harf_alt_cizgi_ve_rakam_iceren_kimlik_gecerlidir(string id)
        {
            Assert.Equal(id, Load(@"{ ""ajanlar"": [ { ""id"": """ + id + @""" } ] }").Agents[0].Id);
        }

        [Theory]
        [InlineData(@"""efor"": ""hihg""", "efor")]
        [InlineData(@"""asama"": 0", "asama")]
        [InlineData(@"""enFazlaTur"": 0", "enFazlaTur")]
        [InlineData(@"""enFazlaCiktiToken"": -1", "enFazlaCiktiToken")]
        [InlineData(@"""erisim"": { ""crm"": { ""enFazlaKayit"": 0 } }", "enFazlaKayit")]
        public void Gecersiz_ayar_calisma_baslamadan_yakalanir(string property, string expectedInMessage)
        {
            var ex = Assert.Throws<InvalidDataException>(() => Load(@"{ ""ajanlar"": [ { ""id"": ""a"", " + property + " } ] }"));
            Assert.Contains(expectedInMessage, ex.Message);
            Assert.Contains("'a' ajanı", ex.Message);
        }

        [Theory]
        [InlineData("LOW")]
        [InlineData(" max ")]
        public void Efor_buyuk_kucuk_harf_ve_bosluga_duyarsizdir(string effort)
        {
            Load(@"{ ""ajanlar"": [ { ""id"": ""a"", ""efor"": """ + effort + @""" } ] }");
        }

        [Fact]
        public void Katalog_dosyasi_yoksa_anlasilir_hata_verir()
        {
            var ex = Assert.Throws<FileNotFoundException>(() => AgentCatalog.Load(_ws.Full("yok")));
            Assert.Contains(AgentCatalog.CatalogFileName, ex.Message);
        }

        [Fact]
        public void Find_buyuk_kucuk_harfe_duyarsizdir()
        {
            var catalog = Load(@"{ ""ajanlar"": [ { ""id"": ""plugin-gelistirici"" } ] }");

            Assert.Same(catalog.Agents[0], catalog.Find("Plugin-Gelistirici"));
            Assert.Null(catalog.Find("yok"));
        }

        [Fact]
        public void Sistem_promptu_ortak_ve_ajana_ozel_promptu_birlestirir()
        {
            _ws.Write("ajanlar/promptlar/_ortak.md", "ORTAK");
            _ws.Write("ajanlar/promptlar/a.md", "OZEL");
            var catalog = Load(@"{ ""ajanlar"": [ { ""id"": ""a"" } ] }");

            var prompt = catalog.BuildSystemPrompt(catalog.Agents[0]);

            Assert.Equal("ORTAK" + Environment.NewLine + Environment.NewLine + "OZEL", prompt);
        }

        [Fact]
        public void Ortak_prompt_yoksa_yalnizca_ajan_promptu_kullanilir()
        {
            _ws.Write("ajanlar/promptlar/a.md", "OZEL");
            var catalog = Load(@"{ ""ajanlar"": [ { ""id"": ""a"" } ] }");

            Assert.Equal("OZEL", catalog.BuildSystemPrompt(catalog.Agents[0]));
        }

        [Fact]
        public void Ajan_promptu_yoksa_hata_verir()
        {
            var catalog = Load(@"{ ""ajanlar"": [ { ""id"": ""a"" } ] }");

            var ex = Assert.Throws<FileNotFoundException>(() => catalog.BuildSystemPrompt(catalog.Agents[0]));
            Assert.Contains("a ajanının prompt dosyası", ex.Message);
        }
    }
}
