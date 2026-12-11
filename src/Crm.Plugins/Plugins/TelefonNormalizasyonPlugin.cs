using System.Linq;
using System.Text;
using Microsoft.Xrm.Sdk;

namespace Crm.Plugins
{
    /// <summary>
    /// ÖRNEK PLUGIN — Kişi (contact) telefon numaralarını tek biçime getirir: "+90 5XX XXX XX XX".
    ///
    /// Kayıt bilgileri:
    ///   Mesaj      : Create ve Update (iki ayrı adım)
    ///   Varlık     : contact
    ///   Aşama      : PreOperation (20) — Target üzerinde değişiklik, ek Update çağrısı yok
    ///   Mod        : Senkron
    ///   Filtreleme : mobilephone, telephone1 (yalnızca Update adımı)
    ///   Image      : gerekmez (yalnızca Target'taki alanlar işlenir)
    /// </summary>
    public sealed class TelefonNormalizasyonPlugin : PluginBase
    {
        private static readonly string[] TelefonAlanlari = { "mobilephone", "telephone1" };

        public TelefonNormalizasyonPlugin()
            : base(typeof(TelefonNormalizasyonPlugin))
        {
        }

        public TelefonNormalizasyonPlugin(string unsecureConfiguration, string secureConfiguration)
            : base(typeof(TelefonNormalizasyonPlugin), unsecureConfiguration, secureConfiguration)
        {
        }

        protected override void ExecuteCrmPlugin(LocalPluginContext context)
        {
            var ctx = context.PluginExecutionContext;
            if (ctx.PrimaryEntityName != "contact" || ctx.Stage != PluginStage.PreOperation)
            {
                context.Trace("Beklenmeyen kayıt: " + ctx.PrimaryEntityName + "/" + ctx.Stage + " — atlandı.");
                return;
            }

            var target = context.Target;
            if (target == null) return;

            foreach (var alan in TelefonAlanlari.Where(target.Contains))
            {
                var ham = target.GetAttributeValue<string>(alan);
                var normal = Normalize(ham);
                if (normal != null && normal != ham)
                {
                    target[alan] = normal;
                    context.Trace(alan + " normalize edildi.");
                }
            }
        }

        /// <summary>
        /// Türkiye numaralarını "+90 5XX XXX XX XX" biçimine çevirir. Tanınmayan biçimler olduğu gibi bırakılır
        /// (null döner) — veri kaybını önlemek için kayıt engellenmez.
        /// </summary>
        internal static string Normalize(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;

            var rakamlar = new StringBuilder();
            foreach (var c in value)
                if (char.IsDigit(c)) rakamlar.Append(c);

            // Kabul edilen girişler: "0090 5XX…" (uluslararası 00 öneki), "+90 0 5XX…" (ülke kodundan sonra
            // fazladan 0), "+90 5XX…", "0 5XX…" ve "5XX…". Hepsi 10 haneli ulusal numaraya indirgenir.
            var d = rakamlar.ToString();
            if (d.Length == 14 && d.StartsWith("0090")) d = d.Substring(4);
            else if (d.Length == 13 && d.StartsWith("900")) d = d.Substring(3);
            else if (d.Length == 12 && d.StartsWith("90")) d = d.Substring(2);
            else if (d.Length == 11 && d.StartsWith("0")) d = d.Substring(1);

            if (d.Length != 10) return null;

            return "+90 " + d.Substring(0, 3) + " " + d.Substring(3, 3) + " " + d.Substring(6, 2) + " " + d.Substring(8, 2);
        }
    }
}
