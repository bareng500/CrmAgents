using System;
using System.Activities;
using System.Collections.Generic;
using Crm.Workflows;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Workflow;
using Moq;
using Xunit;

namespace CrmAgents.Tests.Workflows
{
    /// <summary>
    /// Aktiviteyi CRM'in yaptığı gibi Windows Workflow Foundation ile çalıştırır (WorkflowInvoker);
    /// CRM bağlamı ve servisleri Moq ile taklit edilir. Tarihler UTC verilir; gün sınırı Türkiye saatine göredir.
    /// 18.12.2026 Cuma, 21.12.2026 Pazartesi.
    /// </summary>
    public class IsGunuEkleActivityTests
    {
        private readonly List<string> _traces = new List<string>();

        private DateTime Run(DateTime startUtc, int days, string holidays = null)
        {
            var workflowContext = new Mock<IWorkflowContext>();
            workflowContext.SetupGet(c => c.PrimaryEntityName).Returns("task");
            workflowContext.SetupGet(c => c.PrimaryEntityId).Returns(Guid.NewGuid());
            workflowContext.SetupGet(c => c.UserId).Returns(Guid.NewGuid());

            var tracing = new Mock<ITracingService>();
            tracing.Setup(t => t.Trace(It.IsAny<string>(), It.IsAny<object[]>()))
                   .Callback<string, object[]>((format, args) => _traces.Add(format));

            var factory = new Mock<IOrganizationServiceFactory>();
            factory.Setup(f => f.CreateOrganizationService(It.IsAny<Guid?>())).Returns(Mock.Of<IOrganizationService>());

            var invoker = new WorkflowInvoker(new IsGunuEkleActivity());
            invoker.Extensions.Add(workflowContext.Object);
            invoker.Extensions.Add(tracing.Object);
            invoker.Extensions.Add(factory.Object);

            var inputs = new Dictionary<string, object> { ["BaslangicTarihi"] = startUtc, ["IsGunuSayisi"] = days };
            if (holidays != null) inputs["ResmiTatiller"] = holidays;

            var outputs = invoker.Invoke(inputs);
            return (DateTime)outputs["SonucTarihi"];
        }

        private static DateTime Utc(int month, int day, int hour, int year = 2026) => new DateTime(year, month, day, hour, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void Cumaya_bir_is_gunu_eklenince_pazartesi_olur_ve_saat_korunur()
        {
            Assert.Equal(Utc(12, 21, 7), Run(Utc(12, 18, 7), 1));
        }

        [Fact]
        public void Resmi_tatil_atlanir()
        {
            Assert.Equal(Utc(12, 22, 7), Run(Utc(12, 18, 7), 1, "2026-12-21"));
        }

        [Fact]
        public void Negatif_gun_geriye_dogru_sayar()
        {
            Assert.Equal(Utc(12, 18, 7), Run(Utc(12, 21, 7), -1));
        }

        [Fact]
        public void Sifir_gun_baslangic_tarihini_dondurur()
        {
            Assert.Equal(Utc(12, 19, 7), Run(Utc(12, 19, 7), 0));
        }

        [Fact]
        public void Yil_donumunu_ve_yilbasi_tatilini_gecer()
        {
            Assert.Equal(Utc(1, 4, 7, 2027), Run(Utc(12, 21, 7), 10));
            Assert.Equal(Utc(1, 5, 7, 2027), Run(Utc(12, 21, 7), 10, "2027-01-01"));
        }

        [Fact]
        public void Gun_siniri_turkiye_saatine_gore_hesaplanir()
        {
            // Cuma 22:00 UTC = Cumartesi 01:00 TR. Bir iş günü sonrası Pazartesi 01:00 TR = Pazar 22:00 UTC.
            // UTC'ye göre hesaplansaydı Pazartesi 22:00 UTC (TR'de Salı) çıkardı.
            Assert.Equal(Utc(12, 20, 22), Run(Utc(12, 18, 22), 1));
        }

        [Fact]
        public void Tatil_listesi_noktali_virgul_virgul_ve_satir_sonuyla_ayrilabilir()
        {
            Assert.Equal(Utc(12, 25, 7), Run(Utc(12, 18, 7), 1, "2026-12-21; 2026-12-22,2026-12-23\n2026-12-24"));
        }

        [Fact]
        public void Hatali_yazilmis_tatiller_izleme_gunlugunde_uyari_olarak_gorunur()
        {
            var result = Run(Utc(12, 18, 7), 1, "2026-12-21;21.12.2026;yarın");

            Assert.Equal(Utc(12, 22, 7), result);
            Assert.Contains(_traces, t => t.StartsWith("UYARI:") && t.EndsWith("21.12.2026, yarın"));
        }

        [Fact]
        public void Gecerli_tatillerde_uyari_yazilmaz_ve_izleme_baslangic_bitis_icerir()
        {
            Run(Utc(12, 18, 7), 1, "2026-12-21");

            Assert.DoesNotContain(_traces, t => t.StartsWith("UYARI:"));
            Assert.Contains(_traces, t => t.StartsWith("IsGunuEkleActivity başladı."));
            Assert.Contains(_traces, t => t == "IsGunuEkleActivity bitti.");
        }
    }
}
