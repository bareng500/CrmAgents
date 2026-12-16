using System;
using System.Collections.Generic;
using Crm.Plugins;
using Microsoft.Xrm.Sdk;
using Moq;
using Xunit;

namespace CrmAgents.Tests.Plugins
{
    /// <summary>
    /// Plugin'i CRM'in çağırdığı gibi (IPlugin.Execute + IServiceProvider) çalıştırır; servisler Moq ile taklit edilir.
    /// Test verisi uydurma sabit hat numaralarıdır: normalizasyon kuralı cep ve sabit hat için aynıdır,
    /// cep numarası biçimindeki örnekler ise kişisel veri bekçisine takılır.
    /// </summary>
    public class TelefonNormalizasyonPluginTests
    {
        private readonly List<string> _traces = new List<string>();

        private Entity Execute(Entity target, string entityName = "contact", int stage = PluginStage.PreOperation, IPlugin plugin = null)
        {
            var inputs = new ParameterCollection();
            if (target != null) inputs["Target"] = target;

            var context = new Mock<IPluginExecutionContext>();
            context.SetupGet(c => c.PrimaryEntityName).Returns(entityName);
            context.SetupGet(c => c.Stage).Returns(stage);
            context.SetupGet(c => c.MessageName).Returns("Update");
            context.SetupGet(c => c.InputParameters).Returns(inputs);
            context.SetupGet(c => c.UserId).Returns(Guid.NewGuid());

            var tracing = new Mock<ITracingService>();
            tracing.Setup(t => t.Trace(It.IsAny<string>(), It.IsAny<object[]>()))
                   .Callback<string, object[]>((format, args) => _traces.Add(format));

            var factory = new Mock<IOrganizationServiceFactory>();
            factory.Setup(f => f.CreateOrganizationService(It.IsAny<Guid?>())).Returns(Mock.Of<IOrganizationService>());

            var provider = new Mock<IServiceProvider>();
            provider.Setup(p => p.GetService(typeof(IPluginExecutionContext))).Returns(context.Object);
            provider.Setup(p => p.GetService(typeof(ITracingService))).Returns(tracing.Object);
            provider.Setup(p => p.GetService(typeof(IOrganizationServiceFactory))).Returns(factory.Object);

            (plugin ?? new TelefonNormalizasyonPlugin()).Execute(provider.Object);
            return target;
        }

        private static Entity Contact(string field, string phone)
        {
            var e = new Entity("contact", Guid.NewGuid());
            e[field] = phone;
            return e;
        }

        [Theory]
        [InlineData("02125551234", "+90 212 555 12 34")]
        [InlineData("0212 555 12 34", "+90 212 555 12 34")]
        [InlineData("(0212) 555-12-34", "+90 212 555 12 34")]
        [InlineData("2125551234", "+90 212 555 12 34")]
        [InlineData("+90 212 555 12 34", "+90 212 555 12 34")]
        [InlineData("+902125551234", "+90 212 555 12 34")]
        [InlineData("0090 212 555 12 34", "+90 212 555 12 34")]
        [InlineData("+90 0212 555 12 34", "+90 212 555 12 34")]
        [InlineData("0312 444 56 78", "+90 312 444 56 78")]
        [InlineData("0850 222 33 44", "+90 850 222 33 44")]
        public void Turkiye_numaralari_tek_bicime_getirilir(string input, string expected)
        {
            var target = Execute(Contact("telephone1", input));

            Assert.Equal(expected, target["telephone1"]);
        }

        [Theory]
        [InlineData("+49 30 123456")]          // Almanya: rakam sayısı tesadüfen 10
        [InlineData("+1 212 555 0100")]        // ABD
        [InlineData("0049 30 1234567")]        // 00 önekli yabancı numara
        [InlineData("+44 20 7946 0958")]       // Birleşik Krallık
        [InlineData("1234567890")]             // 1 ile başlayan ulusal numara yok
        [InlineData("0000000000")]
        [InlineData("212 555 12")]             // eksik hane
        [InlineData("dahili 1234")]
        public void Taninmayan_veya_yabanci_numaralara_dokunulmaz(string input)
        {
            var target = Execute(Contact("telephone1", input));

            Assert.Equal(input, target["telephone1"]);
        }

        [Fact]
        public void Iki_telefon_alani_da_islenir_digerlerine_dokunulmaz()
        {
            var target = new Entity("contact", Guid.NewGuid());
            target["mobilephone"] = "02165551234";
            target["telephone1"] = "02125551234";
            target["fax"] = "02125551235";

            Execute(target);

            Assert.Equal("+90 216 555 12 34", target["mobilephone"]);
            Assert.Equal("+90 212 555 12 34", target["telephone1"]);
            Assert.Equal("02125551235", target["fax"]);
            Assert.Contains("mobilephone normalize edildi.", _traces);
        }

        [Fact]
        public void Zaten_bicimli_numara_icin_gereksiz_izleme_yazilmaz()
        {
            Execute(Contact("telephone1", "+90 212 555 12 34"));

            Assert.DoesNotContain(_traces, t => t.Contains("normalize edildi"));
        }

        [Fact]
        public void Bos_veya_null_telefon_degistirilmez()
        {
            var target = new Entity("contact", Guid.NewGuid());
            target["mobilephone"] = null;
            target["telephone1"] = "   ";

            Execute(target);

            Assert.Null(target["mobilephone"]);
            Assert.Equal("   ", target["telephone1"]);
        }

        [Fact]
        public void Yanlis_varlik_veya_asamada_calismaz()
        {
            var account = Execute(Contact("telephone1", "02125551234"), entityName: "account");
            var postOp = Execute(Contact("telephone1", "02125551234"), stage: PluginStage.PostOperation);

            Assert.Equal("02125551234", account["telephone1"]);
            Assert.Equal("02125551234", postOp["telephone1"]);
            Assert.Contains(_traces, t => t.Contains("atlandı"));
        }

        [Fact]
        public void Target_yoksa_hata_vermez()
        {
            Execute(target: null);

            Assert.Contains(_traces, t => t.EndsWith("bitti."));
        }

        [Fact]
        public void Beklenmeyen_hata_kullaniciya_anlamli_plugin_hatasi_olarak_doner()
        {
            var ex = Assert.Throws<InvalidPluginExecutionException>(() => Execute(Contact("telephone1", "x"), plugin: new BozukPlugin()));

            Assert.Contains("beklenmeyen bir hata", ex.Message);
            Assert.Contains("BozukPlugin", ex.Message);
            Assert.IsType<InvalidOperationException>(ex.InnerException);
            Assert.Contains(_traces, t => t.StartsWith("Beklenmeyen hata"));
        }

        [Fact]
        public void Is_kurali_hatasi_oldugu_gibi_iletilir()
        {
            var ex = Assert.Throws<InvalidPluginExecutionException>(() => Execute(Contact("telephone1", "x"), plugin: new KuralPlugin()));

            Assert.Equal("Vergi numarası zorunludur.", ex.Message);
        }

        private sealed class BozukPlugin : PluginBase
        {
            public BozukPlugin() : base(typeof(BozukPlugin)) { }
            protected override void ExecuteCrmPlugin(LocalPluginContext context) => throw new InvalidOperationException("boom");
        }

        private sealed class KuralPlugin : PluginBase
        {
            public KuralPlugin() : base(typeof(KuralPlugin)) { }
            protected override void ExecuteCrmPlugin(LocalPluginContext context) => throw new InvalidPluginExecutionException("Vergi numarası zorunludur.");
        }
    }
}
