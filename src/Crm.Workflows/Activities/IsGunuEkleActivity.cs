using System;
using System.Activities;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xrm.Sdk.Workflow;

namespace Crm.Workflows
{
    /// <summary>
    /// ÖRNEK CUSTOM WORKFLOW ACTIVITY — Bir tarihe iş günü ekler (hafta sonu ve verilen resmi tatiller hariç).
    /// Görev son tarihi, SLA ve hatırlatma hesaplarında yeniden kullanılabilir.
    ///
    /// Süreç tasarımcısında: "Adım Ekle" > "Crm.Workflows" > "İş Günü Ekle"
    ///   Girdi  : Başlangıç Tarihi (zorunlu), Eklenecek İş Günü (zorunlu, negatif olabilir),
    ///            Resmi Tatiller (isteğe bağlı, "yyyy-MM-dd;yyyy-MM-dd" biçiminde)
    ///   Çıktı  : Sonuç Tarihi
    ///
    /// CRM tarihleri UTC'dir; gün sınırları Türkiye saatine (UTC+3) göre hesaplanır ve saat korunur.
    /// </summary>
    public sealed class IsGunuEkleActivity : WorkflowActivityBase
    {
        private const string TurkiyeSaatDilimi = "Turkey Standard Time";

        [RequiredArgument]
        [Input("Başlangıç Tarihi")]
        public InArgument<DateTime> BaslangicTarihi { get; set; }

        [RequiredArgument]
        [Input("Eklenecek İş Günü")]
        public InArgument<int> IsGunuSayisi { get; set; }

        [Input("Resmi Tatiller (yyyy-MM-dd;...)")]
        public InArgument<string> ResmiTatiller { get; set; }

        [Output("Sonuç Tarihi")]
        public OutArgument<DateTime> SonucTarihi { get; set; }

        protected override void ExecuteCrmWorkflowActivity(CodeActivityContext executionContext, LocalWorkflowContext context)
        {
            var baslangicUtc = DateTime.SpecifyKind(BaslangicTarihi.Get(executionContext), DateTimeKind.Utc);
            var gun = IsGunuSayisi.Get(executionContext);
            var gecersizTatiller = new List<string>();
            var tatiller = TatilleriOku(ResmiTatiller.Get(executionContext), gecersizTatiller);
            if (gecersizTatiller.Count > 0)
            {
                // Hatalı yazılmış bir tatil sessizce yok sayılırsa son tarih bir gün erken çıkar; izlemede görünür kılınır.
                context.Trace("UYARI: yyyy-MM-dd biçiminde olmadığı için yok sayılan tatil girdileri: "
                              + string.Join(", ", gecersizTatiller));
            }

            var tz = TimeZoneInfo.FindSystemTimeZoneById(TurkiyeSaatDilimi);
            var yerel = TimeZoneInfo.ConvertTimeFromUtc(baslangicUtc, tz);
            var sonucYerel = IsGunuEkle(yerel, gun, tatiller);
            var sonucUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(sonucYerel, DateTimeKind.Unspecified), tz);

            context.Trace("Başlangıç (TR): " + yerel.ToString("u") + ", " + gun.ToString("+0;-0;0", CultureInfo.InvariantCulture)
                          + " iş günü = " + sonucYerel.ToString("u"));
            SonucTarihi.Set(executionContext, sonucUtc);
        }

        internal static DateTime IsGunuEkle(DateTime baslangic, int isGunu, ISet<DateTime> tatiller)
        {
            var adim = isGunu >= 0 ? 1 : -1;
            var kalan = Math.Abs(isGunu);
            var tarih = baslangic;

            while (kalan > 0)
            {
                tarih = tarih.AddDays(adim);
                if (IsGunuMu(tarih, tatiller)) kalan--;
            }
            return tarih;
        }

        internal static bool IsGunuMu(DateTime tarih, ISet<DateTime> tatiller)
        {
            return tarih.DayOfWeek != DayOfWeek.Saturday
                   && tarih.DayOfWeek != DayOfWeek.Sunday
                   && !tatiller.Contains(tarih.Date);
        }

        internal static ISet<DateTime> TatilleriOku(string deger)
        {
            return TatilleriOku(deger, null);
        }

        /// <summary>Tatil listesini okur; ayrıştırılamayan girdiler (verildiyse) <paramref name="gecersizler"/> listesine eklenir.</summary>
        internal static ISet<DateTime> TatilleriOku(string deger, ICollection<string> gecersizler)
        {
            var sonuc = new HashSet<DateTime>();
            if (string.IsNullOrWhiteSpace(deger)) return sonuc;

            foreach (var parca in deger.Split(new[] { ';', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var metin = parca.Trim();
                if (metin.Length == 0) continue;
                if (DateTime.TryParseExact(metin, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                    sonuc.Add(t.Date);
                else
                    gecersizler?.Add(metin);
            }
            return sonuc;
        }
    }
}
