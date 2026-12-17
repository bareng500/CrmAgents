using CrmAgents.Core.Tools;
using Xunit;

namespace CrmAgents.Tests.Tools
{
    public class CrmCreateSolutionToolTests
    {
        [Theory]
        [InlineData("crma", "crma")]
        [InlineData("  CRMA ", "crma")]
        [InlineData("ab", "ab")]
        [InlineData("akad2026", "akad2026")]
        public void Yeni_yayinci_on_eki_kucuk_harfe_cevrilerek_kabul_edilir(string prefix, string expected)
        {
            Assert.Equal(expected, CrmCreateSolutionTool.ValidateNewPublisher(prefix, 10000));
        }

        [Theory]
        [InlineData("a")]           // 2 karakterden kısa
        [InlineData("crmakademi")]  // 8 karakterden uzun
        [InlineData("1crm")]        // rakamla başlıyor
        [InlineData("crm_a")]       // alt çizgi: CRM ön eke kendisi ekler
        [InlineData("crm-a")]
        [InlineData("şirket")]      // a-z dışında harf
        [InlineData("mscrmx")]      // Microsoft'a ayrılmış
        public void Kurallara_uymayan_on_ek_crmye_gitmeden_reddedilir(string prefix)
        {
            var ex = Assert.Throws<ToolException>(() => CrmCreateSolutionTool.ValidateNewPublisher(prefix, 10000));

            Assert.Contains("customization_prefix geçersiz", ex.Message);
        }

        [Theory]
        [InlineData(null, 10000)]
        [InlineData("  ", 10000)]
        [InlineData("crma", 0)]      // DryRun planında "seçenek ön eki: 0" görünüyordu
        [InlineData("crma", 9999)]
        [InlineData("crma", 100000)]
        public void On_ek_veya_secenek_on_eki_eksik_ya_da_aralik_disindaysa_hata_verir(string prefix, int optionPrefix)
        {
            var ex = Assert.Throws<ToolException>(() => CrmCreateSolutionTool.ValidateNewPublisher(prefix, optionPrefix));

            Assert.Contains("10000-99999", ex.Message);
        }
    }
}
