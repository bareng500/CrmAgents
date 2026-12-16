using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using CrmAgents.Core.Access;
using CrmAgents.Core.Tools;
using Xunit;

namespace CrmAgents.Tests.Access
{
    public class AccessGuardTests : IDisposable
    {
        private readonly TempWorkspace _ws = new TempWorkspace();

        public void Dispose() => _ws.Dispose();

        private AccessGuard Guard(string[] read = null, string[] write = null, Action<Core.Agents.CrmAccess> crm = null)
            => new AccessGuard(TestAgents.Create(read: read, write: write, crm: crm), _ws.Settings());

        [Fact]
        public void Okuma_yalnizca_profildeki_klasorlerde_yapilabilir()
        {
            var guard = Guard(read: new[] { "talepler" });

            Assert.Equal(_ws.Full("talepler/TLP-1.md"), guard.ResolveForRead("talepler/TLP-1.md"));
            var ex = Assert.Throws<ToolException>(() => guard.ResolveForRead("src/Gizli.cs"));
            Assert.Contains("Okuma izni yok", ex.Message);
        }

        [Fact]
        public void Yazilabilir_klasorler_otomatik_olarak_okunabilir()
        {
            var guard = Guard(read: new[] { "talepler" }, write: new[] { "ciktilar/analiz" });

            Assert.Equal(_ws.Full("ciktilar/analiz/dok.md"), guard.ResolveForRead("ciktilar/analiz/dok.md"));
            Assert.Equal(new[] { "talepler", "ciktilar/analiz" }, guard.ReadableFolders.ToArray());
            Assert.Equal(new[] { "ciktilar/analiz" }, guard.WritableFolders.ToArray());
        }

        [Fact]
        public void Ayni_onekli_kardes_klasor_izinli_sayilmaz()
        {
            var guard = Guard(write: new[] { "ciktilar/analiz" });

            Assert.Throws<ToolException>(() => guard.ResolveForRead("ciktilar/analiz-gizli/x.md"));
            Assert.Throws<ToolException>(() => guard.ResolveForWrite("ciktilar/analizler.md"));
        }

        [Fact]
        public void Ters_egik_cizgi_ve_buyuk_kucuk_harf_farki_ayni_yolu_gosterir()
        {
            var guard = Guard(read: new[] { "Talepler" });

            Assert.Equal(_ws.Full("talepler/a.md"), guard.ResolveForRead(@"TALEPLER\a.md"), ignoreCase: true);
        }

        [Theory]
        [InlineData("../disari.txt")]
        [InlineData("talepler/../../disari.txt")]
        [InlineData(@"talepler\..\..\..\Windows\win.ini")]
        public void Calisma_alani_disina_cikilamaz(string path)
        {
            var guard = Guard(read: new[] { "talepler" });

            var ex = Assert.Throws<ToolException>(() => guard.ResolveForRead(path));
            Assert.Contains("dışına çıkılamaz", ex.Message);
        }

        [Fact]
        public void Klasor_icinde_kalan_noktali_yol_kabul_edilir()
        {
            var guard = Guard(read: new[] { "talepler" });

            Assert.Equal(_ws.Full("talepler/a.md"), guard.ResolveForRead("talepler/alt/../a.md"));
        }

        [Theory]
        [InlineData(@"C:\Windows\win.ini")]
        [InlineData("/etc/passwd")]
        [InlineData(@"\\sunucu\paylasim\dosya.txt")]
        public void Mutlak_yol_reddedilir(string path)
        {
            var guard = Guard(read: new[] { "talepler" });

            var ex = Assert.Throws<ToolException>(() => guard.ResolveForRead(path));
            Assert.Contains("Mutlak yol", ex.Message);
        }

        [Theory]
        [InlineData("talepler/a<b.md")]
        [InlineData("talepler/dosya.md:gizli-akis")]
        [InlineData("talepler/a|b.md")]
        public void Gecersiz_yol_beklenmeyen_hata_yerine_arac_hatasi_verir(string path)
        {
            var guard = Guard(read: new[] { "talepler" });

            Assert.Throws<ToolException>(() => guard.ResolveForRead(path));
        }

        [Theory]
        [InlineData("talepler/App.config")]
        [InlineData("talepler/APP.CONFIG")]
        [InlineData("talepler/web.config")]
        [InlineData("talepler/ConnectionStrings.config")]
        [InlineData("talepler/CrmAgents.Runner.exe.config")]
        [InlineData("talepler/.env")]
        [InlineData("talepler/.env.local")]
        [InlineData("talepler/.env.production")]
        [InlineData("talepler/CrmKey.snk")]
        [InlineData("talepler/sertifika.pfx")]
        [InlineData("talepler/sertifika.p12")]
        [InlineData("talepler/anahtar.pem")]
        [InlineData("talepler/anahtar.key")]
        [InlineData("talepler/Proje.csproj.user")]
        [InlineData("talepler/Uretim.PublishSettings")]
        public void Gizli_bilgi_icerebilecek_dosyalar_okunamaz_ve_yazilamaz(string path)
        {
            var guard = Guard(write: new[] { "talepler" });

            Assert.Contains("gizli bilgi", Assert.Throws<ToolException>(() => guard.ResolveForRead(path)).Message);
            Assert.Contains("gizli bilgi", Assert.Throws<ToolException>(() => guard.ResolveForWrite(path)).Message);
            Assert.False(guard.CanRead(_ws.Full(path)));
        }

        /// <summary>
        /// "CONNEC~1.CON" gibi bir kısa ad engel listesindeki adla eşleşmez. .NET Framework'te Path.GetFullPath
        /// kısa adı uzun ada açtığı için koruma bugün çalışıyor; .NET (Core) bunu yapmaz. Proje taşınırsa bu test uyarır.
        /// </summary>
        [Fact]
        public void Kisa_8_3_dosya_adiyla_gizli_dosyaya_erisilemez()
        {
            var full = _ws.Write("talepler/connectionstrings.config", "<connectionStrings/>");
            var shortName = ShortFileName(full);
            if (shortName == null || string.Equals(shortName, "connectionstrings.config", StringComparison.OrdinalIgnoreCase))
                return; // Bu birimde 8.3 kısa adları kapalı: atlatma da mümkün değil.

            var guard = Guard(read: new[] { "talepler" });

            Assert.Throws<ToolException>(() => guard.ResolveForRead("talepler/" + shortName));
        }

        [Fact]
        public void Ajan_tanimlari_klasorune_yazma_izni_verilse_de_yazilamaz()
        {
            var guard = Guard(write: new[] { "ajanlar" });

            var ex = Assert.Throws<ToolException>(() => guard.ResolveForWrite("ajanlar/promptlar/yeni.md"));
            Assert.Contains("ajanlar/", ex.Message);
        }

        [Theory]
        [InlineData("src/Crm.Plugins/Crm.Plugins.csproj")]
        [InlineData("src/Crm.Plugins/CrmAgents.sln")]
        [InlineData("src/Crm.Plugins/Directory.Build.props")]
        [InlineData("src/Crm.Plugins/Ozel.targets")]
        [InlineData("src/Crm.Plugins/Crm.Plugins.dll")]
        [InlineData("src/Crm.Plugins/Arac.exe")]
        public void Proje_yapisi_dosyalari_yazilamaz(string path)
        {
            var guard = Guard(write: new[] { "src/Crm.Plugins" });

            Assert.Contains("değiştirilemez", Assert.Throws<ToolException>(() => guard.ResolveForWrite(path)).Message);
        }

        [Fact]
        public void Yazma_izni_olmayan_klasore_yazilamaz()
        {
            var guard = Guard(read: new[] { "talepler" }, write: new[] { "ciktilar/analiz" });

            Assert.Equal(_ws.Full("ciktilar/analiz/x.md"), guard.ResolveForWrite("ciktilar/analiz/x.md"));
            var ex = Assert.Throws<ToolException>(() => guard.ResolveForWrite("talepler/x.md"));
            Assert.Contains("Yazma izni yok", ex.Message);
        }

        [Fact]
        public void ToRelative_koke_gore_ileri_egik_cizgili_yol_dondurur()
        {
            var guard = Guard();

            Assert.Equal(".", guard.ToRelative(_ws.Root));
            Assert.Equal("ciktilar/analiz/a.md", guard.ToRelative(_ws.Full("ciktilar/analiz/a.md")));
            Assert.Equal(@"C:\baska\yer.txt", guard.ToRelative(@"C:\baska\yer.txt"));
        }

        [Fact]
        public void CRM_yetkileri_profile_gore_verilir()
        {
            var guard = Guard(crm: c => { c.ReadMetadata = true; c.QueryData = false; c.ManageSolutions = true; });

            Assert.True(guard.HasPermission(ToolPermission.FileSystem));
            Assert.True(guard.HasPermission(ToolPermission.CrmReadMetadata));
            Assert.False(guard.HasPermission(ToolPermission.CrmQueryData));
            Assert.True(guard.HasPermission(ToolPermission.CrmManageSolutions));
            Assert.False(guard.HasPermission(ToolPermission.CrmExportSolutions));

            guard.Demand(ToolPermission.CrmReadMetadata);
            var ex = Assert.Throws<ToolException>(() => guard.Demand(ToolPermission.CrmExportSolutions));
            Assert.Contains("CrmExportSolutions", ex.Message);
        }

        [Fact]
        public void Kayit_siniri_profilden_okunur()
        {
            Assert.Equal(20, Guard(crm: c => c.MaxRecords = 20).MaxRecords);
        }

        // --- 8.3 kısa ad yardımcısı ---

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetShortPathName(string longPath, StringBuilder shortPath, uint bufferSize);

        private static string ShortFileName(string fullPath)
        {
            var sb = new StringBuilder(1024);
            var length = GetShortPathName(fullPath, sb, (uint)sb.Capacity);
            return length == 0 ? null : Path.GetFileName(sb.ToString());
        }
    }
}
