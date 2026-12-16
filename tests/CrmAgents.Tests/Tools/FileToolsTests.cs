using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CrmAgents.Core.Tools;
using Xunit;

namespace CrmAgents.Tests.Tools
{
    public class FileToolsTests : IDisposable
    {
        private readonly TempWorkspace _ws = new TempWorkspace();
        private readonly ToolTestContext _ctx;

        public FileToolsTests()
        {
            _ctx = new ToolTestContext(_ws, TestAgents.Create(
                read: new[] { "talepler" },
                write: new[] { "ciktilar/analiz" }));
        }

        public void Dispose()
        {
            _ctx.Dispose();
            _ws.Dispose();
        }

        private Task<string> Run(IAgentTool tool, object args)
            => tool.ExecuteAsync(_ctx.Context, TestAgents.Args(args), CancellationToken.None);

        // --- list_files ---

        [Fact]
        public async Task List_yol_verilmezse_erisilebilir_klasorleri_soyler()
        {
            var output = await Run(new ListFilesTool(), new { });

            Assert.Contains("Okunabilir klasörler: talepler, ciktilar/analiz", output);
            Assert.Contains("Yazılabilir klasörler: ciktilar/analiz", output);
        }

        [Fact]
        public async Task List_klasor_ve_dosyalari_boyutlariyla_listeler()
        {
            _ws.Write("talepler/TLP-1.md", "12345");
            _ws.Write("talepler/arsiv/eski.md", "x");

            var flat = await Run(new ListFilesTool(), new { path = "talepler" });
            var recursive = await Run(new ListFilesTool(), new { path = "talepler", recursive = true });

            Assert.Contains("[klasör] talepler/arsiv/", flat);
            Assert.Contains("talepler/TLP-1.md  (5 bayt)", flat);
            Assert.DoesNotContain("eski.md", flat);
            Assert.Contains("talepler/arsiv/eski.md", recursive);
        }

        [Fact]
        public async Task List_derleme_klasorlerini_ve_gizli_dosyalari_gostermez()
        {
            _ws.Write("talepler/bin/Debug/x.dll", "x");
            _ws.Write("talepler/obj/y.cache", "y");
            _ws.Write("talepler/App.config", "<connectionStrings/>");
            _ws.Write("talepler/.env.local", "ANAHTAR=deger");
            _ws.Write("talepler/gorunur.md", "ok");

            var output = await Run(new ListFilesTool(), new { path = "talepler", recursive = true });

            Assert.Contains("gorunur.md", output);
            Assert.DoesNotContain("bin", output);
            Assert.DoesNotContain("obj", output);
            Assert.DoesNotContain("App.config", output);
            Assert.DoesNotContain(".env", output);
        }

        [Fact]
        public async Task List_bos_klasor_ve_olmayan_klasor()
        {
            Directory.CreateDirectory(_ws.Full("talepler/bos"));

            Assert.Equal("(boş klasör)", await Run(new ListFilesTool(), new { path = "talepler/bos" }));
            await Assert.ThrowsAsync<ToolException>(() => Run(new ListFilesTool(), new { path = "talepler/yok" }));
        }

        [Fact]
        public async Task List_okuma_izni_olmayan_klasoru_listelemez()
        {
            Directory.CreateDirectory(_ws.Full("src"));

            await Assert.ThrowsAsync<ToolException>(() => Run(new ListFilesTool(), new { path = "src" }));
        }

        // --- read_file ---

        [Fact]
        public async Task Read_utf8_dosyayi_okur()
        {
            _ws.Write("talepler/TLP-1.md", "Müşteri şikâyeti: İŞ");

            Assert.Equal("Müşteri şikâyeti: İŞ", await Run(new ReadFileTool(), new { path = "talepler/TLP-1.md" }));
        }

        [Fact]
        public async Task Read_cok_buyuk_dosyayi_keserek_dondurur()
        {
            _ws.Write("talepler/buyuk.md", new string('a', 200050));

            var output = await Run(new ReadFileTool(), new { path = "talepler/buyuk.md" });

            Assert.StartsWith(new string('a', 200000), output);
            Assert.EndsWith("[dosya 200000 karakterde kesildi]", output);
        }

        [Fact]
        public async Task Read_olmayan_izinsiz_ve_gizli_dosyada_arac_hatasi_verir()
        {
            _ws.Write("src/Gizli.cs", "x");
            _ws.Write("talepler/App.config", "x");

            await Assert.ThrowsAsync<ToolException>(() => Run(new ReadFileTool(), new { path = "talepler/yok.md" }));
            await Assert.ThrowsAsync<ToolException>(() => Run(new ReadFileTool(), new { path = "src/Gizli.cs" }));
            await Assert.ThrowsAsync<ToolException>(() => Run(new ReadFileTool(), new { path = "talepler/App.config" }));
            await Assert.ThrowsAsync<ToolException>(() => Run(new ReadFileTool(), new { }));
        }

        // --- write_file ---

        [Fact]
        public async Task Write_alt_klasorleri_olusturur_ve_bomsuz_utf8_yazar()
        {
            var output = await Run(new WriteFileTool(), new { path = "ciktilar/analiz/2026/TLP-1.md", content = "Çıktı ğüşiöç" });

            Assert.StartsWith("Yazıldı: ciktilar/analiz/2026/TLP-1.md", output);
            var bytes = File.ReadAllBytes(_ws.Full("ciktilar/analiz/2026/TLP-1.md"));
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "BOM yazılmamalı.");
            Assert.Equal("Çıktı ğüşiöç", Encoding.UTF8.GetString(bytes));
        }

        [Fact]
        public async Task Write_append_ile_parca_parca_yazar_ve_dosyayi_bir_kez_kaydeder()
        {
            await Run(new WriteFileTool(), new { path = "ciktilar/analiz/a.md", content = "1" });
            await Run(new WriteFileTool(), new { path = "ciktilar/analiz/a.md", content = "2", append = true });
            await Run(new WriteFileTool(), new { path = "ciktilar/analiz/A.md", content = "3", append = true });

            Assert.Equal("123", _ws.Read("ciktilar/analiz/a.md"));
            Assert.Equal(new[] { "ciktilar/analiz/a.md" }, _ctx.Result.WrittenFiles.ToArray(), StringComparer.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task Write_uzerine_yazar()
        {
            await Run(new WriteFileTool(), new { path = "ciktilar/analiz/a.md", content = "eski" });
            await Run(new WriteFileTool(), new { path = "ciktilar/analiz/a.md", content = "yeni" });

            Assert.Equal("yeni", _ws.Read("ciktilar/analiz/a.md"));
        }

        [Theory]
        [InlineData("talepler/a.md")]
        [InlineData("ciktilar/analiz/Proje.csproj")]
        [InlineData("ciktilar/analiz/.env")]
        [InlineData("../disari.md")]
        public async Task Write_izinsiz_hedefe_yazmaz(string path)
        {
            await Assert.ThrowsAsync<ToolException>(() => Run(new WriteFileTool(), new { path, content = "x" }));
            Assert.Empty(_ctx.Result.WrittenFiles);
        }

        [Fact]
        public async Task Write_icerik_zorunludur()
        {
            await Assert.ThrowsAsync<ToolException>(() => Run(new WriteFileTool(), new { path = "ciktilar/analiz/a.md" }));
        }
    }
}
