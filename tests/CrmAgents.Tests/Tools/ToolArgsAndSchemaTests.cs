using System;
using System.Linq;
using System.Text.Json;
using CrmAgents.Core.Tools;
using Xunit;

namespace CrmAgents.Tests.Tools
{
    public class ToolArgsTests
    {
        [Fact]
        public void GetString_metni_dondurur_metin_olmayan_degeri_ham_json_olarak_verir()
        {
            var args = TestAgents.Args(@"{ ""a"": ""değer"", ""n"": 42, ""o"": { ""x"": 1 } }");

            Assert.Equal("değer", args.GetString("a"));
            Assert.Equal("42", args.GetString("n"));
            Assert.Equal(@"{ ""x"": 1 }", args.GetString("o"));
        }

        [Fact]
        public void GetString_zorunlu_parametre_eksik_veya_null_ise_hata_verir()
        {
            var args = TestAgents.Args(@"{ ""bos"": null }");

            Assert.Contains("'yok' parametresi zorunludur", Assert.Throws<ToolException>(() => args.GetString("yok")).Message);
            Assert.Throws<ToolException>(() => args.GetString("bos"));
            Assert.Null(args.GetString("yok", required: false));
            Assert.Null(args.GetString("bos", required: false));
        }

        [Theory]
        [InlineData(@"{ ""b"": true }", false, true)]
        [InlineData(@"{ ""b"": false }", true, false)]
        [InlineData(@"{ ""b"": ""True"" }", false, true)]
        [InlineData(@"{ ""b"": ""evet"" }", true, true)]
        [InlineData(@"{ ""b"": 1 }", false, false)]
        [InlineData(@"{ }", true, true)]
        public void GetBool_tanimadigi_degerde_varsayilani_kullanir(string json, bool defaultValue, bool expected)
        {
            Assert.Equal(expected, TestAgents.Args(json).GetBool("b", defaultValue));
        }

        [Theory]
        [InlineData(@"{ ""i"": 7 }", 7)]
        [InlineData(@"{ ""i"": ""12"" }", 12)]
        [InlineData(@"{ ""i"": 1.5 }", -1)]
        [InlineData(@"{ ""i"": ""on"" }", -1)]
        [InlineData(@"{ }", -1)]
        public void GetInt_sayi_veya_sayisal_metni_okur(string json, int expected)
        {
            Assert.Equal(expected, TestAgents.Args(json).GetInt("i", -1));
        }

        [Fact]
        public void GetInt_zorunluysa_ve_okunamazsa_hata_verir()
        {
            Assert.Throws<ToolException>(() => TestAgents.Args(@"{ ""i"": ""on"" }").GetInt("i", 0, required: true));
        }

        [Fact]
        public void GetGuid_suslu_parantezli_ve_bosluklu_guidi_kabul_eder()
        {
            var id = Guid.NewGuid();

            Assert.Equal(id, TestAgents.Args(new { g = "{" + id + "}" }).GetGuid("g"));
            Assert.Equal(id, TestAgents.Args(new { g = " " + id + " " }).GetGuid("g"));
            Assert.Null(TestAgents.Args(new { g = "" }).GetGuid("g"));
            Assert.Null(TestAgents.Args("{}").GetGuid("g"));
            Assert.Contains("geçerli bir GUID değil", Assert.Throws<ToolException>(() => TestAgents.Args(new { g = "abc" }).GetGuid("g")).Message);
        }

        [Fact]
        public void Null_girdi_bos_parametre_listesi_sayilir()
        {
            var args = new ToolArgs(null);

            Assert.Equal("{}", args.ToJson());
            Assert.Null(args.GetString("x", required: false));
        }
    }

    public class ToolSchemaTests
    {
        [Fact]
        public void Sema_ozellikleri_ve_zorunlu_alanlari_json_semaya_donusur()
        {
            var schema = new ToolSchema()
                .String("path", "Yol", required: true)
                .Boolean("recursive", "Alt klasörler")
                .Integer("limit", "Sınır")
                .Enum("tur", "Tür", new[] { "a", "b" }, required: true);

            Assert.Equal(new[] { "path", "tur" }, schema.Required);

            var json = schema.PropertiesAsJson();
            Assert.Equal("string", json["path"].GetProperty("type").GetString());
            Assert.Equal("boolean", json["recursive"].GetProperty("type").GetString());
            Assert.Equal("integer", json["limit"].GetProperty("type").GetString());
            Assert.Equal(new[] { "a", "b" }, json["tur"].GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
            Assert.Equal("Yol", json["path"].GetProperty("description").GetString());
        }

        [Fact]
        public void Varsayilan_araclarin_zorunlu_alanlari_semada_tanimli()
        {
            foreach (var tool in ToolRegistry.CreateDefault().All)
            {
                Assert.False(string.IsNullOrWhiteSpace(tool.Description), tool.Name + " açıklaması boş.");
                foreach (var required in tool.Schema.Required)
                    Assert.True(tool.Schema.Properties.ContainsKey(required), tool.Name + ": zorunlu '" + required + "' şemada yok.");
            }
        }

        [Fact]
        public void Varsayilan_arac_adlari_claude_arac_adi_kuralina_uyar()
        {
            // Claude API araç adları: ^[a-zA-Z0-9_-]{1,64}$
            var pattern = new System.Text.RegularExpressions.Regex("^[a-zA-Z0-9_-]{1,64}$");
            foreach (var tool in ToolRegistry.CreateDefault().All)
                Assert.Matches(pattern, tool.Name);
        }
    }
}
