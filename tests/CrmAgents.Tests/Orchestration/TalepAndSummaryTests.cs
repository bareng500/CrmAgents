using System;
using System.IO;
using CrmAgents.Core.Agents;
using CrmAgents.Core.Orchestration;
using Xunit;

namespace CrmAgents.Tests.Orchestration
{
    public class TalepDocumentTests : IDisposable
    {
        private readonly TempWorkspace _ws = new TempWorkspace();

        public void Dispose() => _ws.Dispose();

        [Fact]
        public void Talep_no_dosya_adindan_okunur_ve_buyuk_harfe_cevrilir()
        {
            _ws.Write("talepler/tlp-2026-007-teklif.md", "Teklif onayı");

            var talep = TalepDocument.Load(_ws.Root, "talepler/tlp-2026-007-teklif.md");

            Assert.Equal("TLP-2026-007", talep.TalepNo);
            Assert.Equal("talepler/tlp-2026-007-teklif.md", talep.RelativePath);
            Assert.Equal("Teklif onayı", talep.Content);
        }

        [Fact]
        public void Dosya_adinda_yoksa_talep_no_icerikten_okunur()
        {
            _ws.Write("talepler/teklif.md", "# Talep\nTalep No: TLP-2026-1234\n");

            Assert.Equal("TLP-2026-1234", TalepDocument.Load(_ws.Root, @"talepler\teklif.md").TalepNo);
        }

        [Fact]
        public void Talep_no_bulunamazsa_dosya_adi_kullanilir()
        {
            _ws.Write("talepler/acil-istek.md", "numarasız talep");

            Assert.Equal("acil-istek", TalepDocument.Load(_ws.Root, "talepler/acil-istek.md").TalepNo);
        }

        [Fact]
        public void Calisma_alani_icindeki_mutlak_yol_kabul_edilir()
        {
            var full = _ws.Write("talepler/TLP-2026-001.md", "x");

            Assert.Equal("talepler/TLP-2026-001.md", TalepDocument.Load(_ws.Root, full).RelativePath);
        }

        [Fact]
        public void Calisma_alani_disindaki_talep_reddedilir()
        {
            using (var other = new TempWorkspace())
            {
                var outside = other.Write("TLP-2026-002.md", "x");

                Assert.Throws<InvalidOperationException>(() => TalepDocument.Load(_ws.Root, outside));
            }
        }

        [Fact]
        public void Kok_onekiyle_baslayip_disari_cikan_mutlak_yol_reddedilir()
        {
            // "D:\...\kok\..\baska\TLP.md" metin olarak kökle başlar ama çalışma alanı dışındadır.
            using (var other = new TempWorkspace())
            {
                other.Write("TLP-2026-003.md", "x");
                var tricky = Path.Combine(_ws.Root, "..", Path.GetFileName(other.Root), "TLP-2026-003.md");

                Assert.Throws<InvalidOperationException>(() => TalepDocument.Load(_ws.Root, tricky));
            }
        }

        [Fact]
        public void Bos_yol_ve_olmayan_dosya_anlasilir_hata_verir()
        {
            Assert.Throws<ArgumentException>(() => TalepDocument.Load(_ws.Root, " "));
            Assert.Throws<FileNotFoundException>(() => TalepDocument.Load(_ws.Root, "talepler/yok.md"));
        }
    }

    public class RunSummaryWriterTests : IDisposable
    {
        private readonly TempWorkspace _ws = new TempWorkspace();

        public void Dispose() => _ws.Dispose();

        [Theory]
        [InlineData(0, 0, 0, "00:00")]
        [InlineData(0, 2, 5, "02:05")]
        [InlineData(0, 59, 59, "59:59")]
        [InlineData(1, 5, 0, "1:05:00")]
        [InlineData(26, 0, 9, "26:00:09")]
        public void Sure_bir_saati_asinca_saatle_yazilir(int hours, int minutes, int seconds, string expected)
        {
            Assert.Equal(expected, RunSummaryWriter.FormatDuration(new TimeSpan(hours, minutes, seconds)));
        }

        [Fact]
        public void Markdown_ozet_tabloyu_dosyalari_hatalari_ve_raporlari_icerir()
        {
            _ws.Write("talepler/TLP-2026-010.md", "talep");
            var talep = TalepDocument.Load(_ws.Root, "talepler/TLP-2026-010.md");

            var ok = new AgentRunResult(TestAgents.Create(id: "analiz"))
            {
                Status = AgentRunStatus.Completed,
                Turns = 3,
                ToolCalls = 5,
                InputTokens = 1200,
                OutputTokens = 300,
                CacheReadTokens = 800,
                Duration = TimeSpan.FromMinutes(65),
                FinalReport = "## Rapor\nAnaliz tamamlandı.",
                LogFile = _ws.Full("ciktilar/loglar/20261216-101500_analiz.md"),
            };
            ok.WrittenFiles.Add("ciktilar/analiz/TLP-2026-010.md");
            var failed = new AgentRunResult(TestAgents.Create(id: "paket"))
            {
                Status = AgentRunStatus.Failed,
                ErrorMessage = "Claude API hatası: 529",
            };

            var settings = _ws.Settings();
            var path = RunSummaryWriter.WriteMarkdown(settings, "20261216-101500", talep, new[] { ok, failed });

            Assert.Equal(_ws.Full("ciktilar/ozet_TLP-2026-010_20261216-101500.md"), path);
            var md = File.ReadAllText(path);
            Assert.Contains("# Ajan çalışma özeti — TLP-2026-010", md);
            Assert.Contains("- Talep: `talepler/TLP-2026-010.md`", md);
            Assert.Contains("- CRM DryRun: açık, çevrimdışı: evet", md);
            Assert.Contains("| analiz | Completed | 3 | 5 | 1200 | 300 | 800 | 1:05:00 |", md);
            Assert.Contains("| paket | Failed | 0 | 0 | 0 | 0 | 0 | 00:00 |", md);
            Assert.Contains("- `ciktilar/analiz/TLP-2026-010.md`", md);
            Assert.Contains("Analiz tamamlandı.", md);
            Assert.Contains("> **Hata:** Claude API hatası: 529", md);
            Assert.Contains("_Ayrıntılı günlük: `ciktilar/loglar/20261216-101500_analiz.md`_", md);
        }
    }
}
