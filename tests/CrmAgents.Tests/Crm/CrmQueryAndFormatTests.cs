using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using CrmAgents.Core.Crm;
using CrmAgents.Core.Tools;
using Microsoft.Xrm.Sdk;
using Xunit;

namespace CrmAgents.Tests.Crm
{
    public class FetchXmlLimitTests
    {
        private static XElement Prepare(string fetchXml, int max = 50) => FetchToolBase.PrepareFetch(fetchXml, max).Root;

        [Fact]
        public void Count_yoksa_profildeki_sinir_eklenir_ve_ilk_sayfa_istenir()
        {
            var fetch = Prepare("<fetch><entity name='account'/></fetch>", 20);

            Assert.Equal("20", (string)fetch.Attribute("count"));
            Assert.Equal("1", (string)fetch.Attribute("page"));
        }

        [Theory]
        [InlineData("5000", "50")]
        [InlineData("10", "10")]
        [InlineData("0", "50")]
        [InlineData("-3", "50")]
        [InlineData("abc", "50")]
        public void Count_sinirla_kisilir_gecersiz_degerler_sinira_esitlenir(string count, string expected)
        {
            Assert.Equal(expected, (string)Prepare("<fetch count='" + count + "'><entity name='account'/></fetch>").Attribute("count"));
        }

        [Fact]
        public void Top_ozniteligi_kaldirilir_ve_sayfa_bire_cekilir()
        {
            var fetch = Prepare("<fetch top='5000' page='7'><entity name='contact'/></fetch>");

            Assert.Null(fetch.Attribute("top"));
            Assert.Equal("1", (string)fetch.Attribute("page"));
            Assert.Equal("50", (string)fetch.Attribute("count"));
        }

        [Fact]
        public void Aggregate_sorgunun_ozniteliklerine_dokunulmaz()
        {
            var fetch = Prepare("<fetch aggregate='TRUE'><entity name='contact'><attribute name='contactid' aggregate='count' alias='n'/></entity></fetch>");

            Assert.Null(fetch.Attribute("count"));
            Assert.Null(fetch.Attribute("page"));
        }

        [Theory]
        [InlineData("<fetch><entity name='account'>")]
        [InlineData("<sorgu><entity name='account'/></sorgu>")]
        [InlineData("")]
        public void Gecersiz_fetchxml_arac_hatasi_verir(string fetchXml)
        {
            Assert.Throws<ToolException>(() => FetchToolBase.PrepareFetch(fetchXml, 50));
        }

        [Fact]
        public void Aggregate_sonuclari_da_kayit_sinirina_kirpilir()
        {
            // groupby ile (ör. e-posta adresi başına sayım) aggregate sorgu binlerce satır döndürebilir.
            var rows = Enumerable.Range(1, 120).ToList();

            var limited = FetchToolBase.LimitRows(rows, 50, out var truncated);

            Assert.True(truncated);
            Assert.Equal(Enumerable.Range(1, 50), limited);
        }

        [Fact]
        public void Sinirin_altindaki_sonuc_oldugu_gibi_doner()
        {
            var rows = new List<int> { 1, 2, 3 };

            Assert.Same(rows, FetchToolBase.LimitRows(rows, 50, out var truncated));
            Assert.False(truncated);
        }
    }

    public class CrmFormatTests
    {
        [Fact]
        public void Basit_degerler_json_uyumlu_tiplere_cevrilir()
        {
            var id = Guid.NewGuid();

            Assert.Null(CrmFormat.Value(null));
            Assert.Equal(12.5m, CrmFormat.Value(new Money(12.5m)));
            Assert.Equal(7, CrmFormat.Value(7));
            Assert.Equal(1.5f, CrmFormat.Value(1.5f));
            Assert.Equal(id, CrmFormat.Value(id));
            Assert.Equal("2026-12-16T09:30:00.0000000Z", CrmFormat.Value(new DateTime(2026, 12, 16, 9, 30, 0, DateTimeKind.Utc)));
            Assert.Equal("[ikili veri, 3 bayt]", CrmFormat.Value(new byte[3]));
        }

        [Fact]
        public void Uzun_metin_2000_karakterde_kesilir()
        {
            var value = (string)CrmFormat.Value(new string('x', 2500));

            Assert.Equal(2001, value.Length);
            Assert.EndsWith("…", value);
        }

        [Fact]
        public void Secenek_ve_mantiksal_deger_etiketle_birlikte_doner()
        {
            Assert.Equal(1, CrmFormat.Value(new OptionSetValue(1)));
            Assert.Equal(@"{""value"":1,""label"":""Aktif""}", Json(CrmFormat.Value(new OptionSetValue(1), "Aktif")));
            Assert.Equal(@"{""value"":true,""label"":""Evet""}", Json(CrmFormat.Value(true, "Evet")));
            Assert.Equal(false, CrmFormat.Value(false));
        }

        [Fact]
        public void Iliski_ve_takma_adli_deger_acilir()
        {
            var id = Guid.Parse("8f1f6a2c-0000-0000-0000-000000000001");
            var reference = new EntityReference("account", id) { Name = "Örnek A.Ş." };

            Assert.Equal(@"{""id"":""" + id + @""",""entity"":""account"",""name"":""Örnek A.Ş.""}", Json(CrmFormat.Value(reference)));
            Assert.Equal(42, CrmFormat.Value(new AliasedValue("contact", "numberofemployees", 42)));
        }

        [Fact]
        public void Rows_kayit_kimligini_ve_bicimlenmis_degerleri_icerir()
        {
            var entity = new Entity("account", Guid.NewGuid());
            entity["name"] = "Örnek";
            entity["statecode"] = new OptionSetValue(0);
            entity.FormattedValues["statecode"] = "Etkin";

            var row = CrmFormat.Rows(new EntityCollection(new List<Entity> { entity })).Single();

            Assert.Equal(entity.Id, row["_id"]);
            Assert.Equal("Örnek", row["name"]);
            Assert.Equal(@"{""value"":0,""label"":""Etkin""}", Json(row["statecode"]));
        }

        [Fact]
        public void Etiket_kullanici_dilini_yoksa_ilk_cevirisini_dondurur()
        {
            var label = new Label(new LocalizedLabel("Hesap", 1055), new[] { new LocalizedLabel("Hesap", 1055), new LocalizedLabel("Account", 1033) });

            Assert.Equal("Hesap", CrmFormat.Label(label));
            Assert.Equal("Account", CrmFormat.Label(new Label { LocalizedLabels = { new LocalizedLabel("Account", 1033) } }));
            Assert.Null(CrmFormat.Label(null));
        }

        [Fact]
        public void Xml_kacisi_fetchxml_enjeksiyonunu_onler()
        {
            Assert.Equal("a&apos;/&gt;&lt;condition", CrmFormat.Xml("a'/><condition"));
            Assert.Equal(string.Empty, CrmFormat.Xml(null));
        }

        [Fact]
        public void Json_turkce_karakterleri_kacislamaz()
        {
            Assert.Contains("Şirket ğüçö", CrmFormat.ToJson(new { ad = "Şirket ğüçö" }));
        }

        private static string Json(object value)
            => System.Text.Json.JsonSerializer.Serialize(value, new System.Text.Json.JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            });
    }
}
