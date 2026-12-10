# Ajan Erişimleri (Örnek Erişim Profilleri)

Her ajanın erişimi üç katmanda sınırlandırılır:

1. **CRM kimliği:** hangi uygulama kullanıcısıyla bağlandığı ve o kullanıcının CRM güvenlik rolü. Asıl güvenlik sınırı budur.
2. **Araç ve yetki listesi:** `ajanlar/ajanlar.json` dosyasındaki `araclar` ve `erisim.crm`. İzin verilmeyen araç ajana hiç sunulmaz, çalışma anında yeniden kontrol edilir.
3. **Dosya sistemi:** `erisim.dosyaSistemi`. Ajan yalnızca listelenen klasörleri okuyabilir ve yazabilir. Çalışma alanı dışına (`..`) çıkamaz.

Ek korumalar (kodda sabit, `AccessGuard`):
- `App.config`, `*.exe.config`, `ConnectionStrings.config`, `.env` ve `.env.*`, `*.snk`, `*.pfx`, `*.p12`, `*.pem`, `*.key`, `*.publishsettings`, `*.user` dosyaları hiçbir ajana açık değildir.
- `.csproj`, `.sln`, `.config`, `.dll`, `.exe` dosyaları hiçbir ajan tarafından değiştirilemez.
- `ajanlar/` klasörü (ajan tanımları ve promptlar) ajanlar tarafından değiştirilemez.
- `Crm:DryRun=true` (varsayılan) iken CRM'e yazan araçlar yalnızca plan döndürür. Gerçek değişiklik için `--uygula` gerekir.
- FetchXML sorguları salt okunurdur ve `enFazlaKayit` ile sınırlıdır.

## Erişim matrisi

| | Talep Analiz | Plugin Geliştirme | Workflow Geliştirme | Çözüm Paketi |
|---|:---:|:---:|:---:|:---:|
| **CRM bağlantısı** | `CrmOkuma` | `CrmOkuma` | `CrmOkuma` | `CrmOzellestirme` |
| Metadata okuma | ✔ | ✔ | ✔ | ✔ |
| Veri sorgulama (FetchXML) | ✔ (20 kayıt) | ✔ (50) | ✔ (50) | ✔ (200) |
| Çözüm/yayıncı oluşturma, bileşen ekleme | ✖ | ✖ | ✖ | ✔ (DryRun korumalı) |
| Çözüm dışa aktarma | ✖ | ✖ | ✖ | ✔ |
| **Okuma** | talepler, sablonlar, ciktilar, src/Crm.Plugins, src/Crm.Workflows | talepler, sablonlar, ciktilar/analiz, src/Crm.Plugins | talepler, sablonlar, ciktilar/analiz, src/Crm.Workflows | talepler, sablonlar, ciktilar, src/Crm.Plugins, src/Crm.Workflows, cozum |
| **Yazma** | ciktilar/analiz | src/Crm.Plugins/Plugins, ciktilar/plugin | src/Crm.Workflows/Activities, ciktilar/workflow | cozum, ciktilar/cozum |

## Araç listesi

| Araç | Gerekli yetki | Ne yapar |
|---|---|---|
| `list_files` | Dosya sistemi | Okunabilir bir klasörü listeler. Yol verilmezse erişilebilir klasörleri döndürür. |
| `read_file` | Dosya sistemi | Metin dosyası okur. |
| `write_file` | Dosya sistemi | Yazılabilir klasöre dosya yazar (`append` destekli). |
| `crm_list_entities` | metadataOkuma | Varlıkları listeler. |
| `crm_get_entity_metadata` | metadataOkuma | Alanları, seçenekleri ve ilişkileri döndürür. |
| `crm_fetchxml_query` | veriSorgulama | Salt okunur FetchXML çalıştırır. |
| `crm_list_plugin_steps` | veriSorgulama | Özel plugin adımlarını listeler. |
| `crm_list_processes` | veriSorgulama | Workflow, action, iş kuralı ve BPF'leri listeler. |
| `crm_list_solutions` | veriSorgulama | Çözümleri ve yayıncıları listeler. |
| `crm_get_solution_components` | veriSorgulama | Çözüm bileşenlerini listeler. |
| `crm_create_solution` | cozumYonetimi | Yayıncı ve çözüm oluşturur (yoksa). |
| `crm_add_solution_component` | cozumYonetimi | Mevcut bir bileşeni çözüme ekler. |
| `crm_export_solution` | cozumDisaAktarma | Çözümü zip olarak dışa aktarır. |

## CRM uygulama kullanıcıları (önerilen kurulum)

### 1. `CrmOkuma`: salt okunur ajan kullanıcısı
- Entra ID'de bir uygulama kaydı oluşturun (ör. `crm-ajan-okuma`) ve bir client secret ya da sertifika ekleyin.
- Power Platform yönetim merkezi > Ortam > Ayarlar > Uygulama kullanıcıları > **Yeni uygulama kullanıcısı**.
- Rol: yalnızca okuma ayrıcalıkları içeren özel bir rol (ör. `Ajan - Salt Okuma`):
  - İlgili iş varlıklarında (Firma, Teklif, Görev ...) **Okuma** (Kuruluş düzeyi)
  - Özelleştirme sekmesinde: Varlık, Alan, İlişki, Seçenek Kümesi, Sistem Formu, Görünüm için **Okuma**
  - `sdkmessageprocessingstep`, `plugintype`, `sdkmessage`, `sdkmessagefilter`, `workflow`, `solution`, `publisher` için **Okuma**
  - Oluşturma, yazma ve silme ayrıcalıkları **yok**

### 2. `CrmOzellestirme`: çözüm paketi ajan kullanıcısı
- Ayrı bir uygulama kaydı oluşturun (ör. `crm-ajan-ozellestirme`).
- Rol: **System Customizer** (ya da çözüm/yayıncı oluşturma, çözüm bileşeni ekleme ve dışa aktarma ayrıcalıklarını içeren özel bir rol).
- Yalnızca **DEV** ortamında tanımlayın. TEST ve PROD'a dağıtım insan onayıyla yapılmalıdır.

### On-Premise
`App.config.ornek` içinde AD ve IFD bağlantı örnekleri vardır. Aynı ayrım (salt okuma hesabı ve özelleştirme hesabı) servis hesaplarıyla yapılır.

## Gizli bilgiler

Gizli değerler hiçbir dosyaya yazılmaz. `App.config` bağlantı dizelerinde `%DEGISKEN%` yer tutucuları bulunur. Bunlar çalışma anında ortam değişkenlerinden çözülür. Değerleri bir gizli bilgi kasasından (Azure Key Vault, Windows Credential Manager, CI gizli değişkenleri) sağlayın:

| Ortam değişkeni | Kullanan bağlantı | İçerik |
|---|---|---|
| `CRM_OKUMA_CLIENT_ID` | CrmOkuma | Entra ID uygulama (client) kimliği |
| `CRM_OKUMA_CLIENT_SECRET` | CrmOkuma | Client secret |
| `CRM_OZEL_CLIENT_ID` | CrmOzellestirme | Entra ID uygulama (client) kimliği |
| `CRM_OZEL_CLIENT_SECRET` | CrmOzellestirme | Client secret |

**Claude API** kimliği için önerilen yol tarayıcıyla girişi kullanmaktır: `ant auth login` (anahtar kopyalamaya gerek kalmaz). Alternatif olarak `ANTHROPIC_API_KEY` ortam değişkeni kullanılabilir.

## Yeni bir erişim profili tanımlamak

`ajanlar/ajanlar.json` içinde ilgili ajanın `erisim` bölümünü düzenleyin:

```json
"erisim": {
  "crmBaglantisi": "CrmOkuma",
  "crm": { "metadataOkuma": true, "veriSorgulama": false, "enFazlaKayit": 10,
           "cozumYonetimi": false, "cozumDisaAktarma": false },
  "dosyaSistemi": { "okuma": [ "talepler" ], "yazma": [ "ciktilar/ozel" ] }
}
```

`crmBaglantisi` boş bırakılırsa ajan CRM'e hiç bağlanmaz ve CRM araçları ona sunulmaz.
