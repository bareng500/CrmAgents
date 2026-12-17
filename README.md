# CrmAgents — Dynamics CRM Paralel Ajan Fabrikası (.NET Framework 4.6.2)

[![Derleme ve testler](https://github.com/bareng500/CrmAgents/actions/workflows/build.yml/badge.svg)](https://github.com/bareng500/CrmAgents/actions/workflows/build.yml)

Bir iş talebini (requirement) alıp **dört uzman ajanı aynı anda** çalıştıran bir .NET Framework 4.6.2 çözümü:

| Ajan | Kimlik | Ürettiği |
|---|---|---|
| Talep Analiz Ajanı | `talep-analiz` | Talep analiz dokümanı (FG'ler, veri modeli, plugin/workflow tabloları, test senaryoları, efor) |
| Plugin Geliştirme Ajanı | `plugin-gelistirici` | `src/Crm.Plugins/Plugins/*.cs` + plugin kayıt dokümanı |
| Workflow Geliştirme Ajanı | `workflow-gelistirici` | `src/Crm.Workflows/Activities/*.cs` + workflow tasarım dokümanı |
| Çözüm Paketi Ajanı | `cozum-paketleyici` | CRM'de yayıncı/çözüm, bileşen ekleme, dışa aktarılmış zip, `mapping.xml`, `DAGITIM.md` |

Ajanlar Claude API (**Claude Opus 5.5**, araç kullanımı / tool use) ile çalışır. CRM'e `CrmServiceClient` (XrmTooling) üzerinden bağlanırlar ve her biri kendi **erişim profiliyle** sınırlandırılmıştır (bkz. [ERISIMLER.md](ERISIMLER.md)).

## Mimari

```
                       ┌──────────────────────────┐
  talepler/TLP-*.md ─▶ │  CrmAgents.Runner (exe)  │  --mod paralel | pipeline
                       └────────────┬─────────────┘
                                    │ AgentOrchestrator (Task.WhenAll + SemaphoreSlim)
        ┌───────────────┬───────────┴───────────┬────────────────────┐
        ▼               ▼                       ▼                    ▼
  AgentRunner     AgentRunner             AgentRunner          AgentRunner
  talep-analiz    plugin-gelistirici      workflow-gelistirici cozum-paketleyici
   │  Claude Messages API döngüsü: istek → tool_use → araç → tool_result → … → end_turn
   │
   ├─ AccessGuard  : dosya okuma/yazma klasörleri, CRM yetkileri, gizli dosya engeli
   ├─ CrmGateway   : ajan başına ayrı CrmServiceClient (CrmOkuma / CrmOzellestirme)
   └─ ToolRegistry : list_files, read_file, write_file, crm_* araçları
```

- **Paralel mod (varsayılan):** dört ajan aynı anda başlar. Her ajanın ayrı konuşması, ayrı CRM bağlantısı ve ayrı yazma klasörü vardır. Böylece birbirlerinin dosyalarını ezmezler.
- **Pipeline modu:** `ajanlar.json` içindeki `asama` değerine göre sıralı çalışır: analiz (1) → plugin + workflow paralel (2) → çözüm paketi (3). Sonraki aşamaya, önceki ajanların raporları ve yazdığı dosyalar aktarılır.

## Klasör yapısı

```
CrmAgents/
├─ CrmAgents.sln
├─ ajanlar/
│  ├─ ajanlar.json            ← AJAN TANIMLARI: model, efor, araçlar, erişim profilleri
│  └─ promptlar/              ← _ortak.md + her ajanın sistem promptu
├─ talepler/TLP-2026-001.md   ← örnek talep
├─ sablonlar/                 ← talep analiz dokümanı şablonu
├─ ciktilar/                  ← analiz / plugin / workflow dokümanları, loglar, özetler
├─ cozum/                     ← çözüm paketleri, SolutionPackager betikleri, örnek mapping.xml
├─ src/
│  ├─ CrmAgents.Core/         ← ajan çalışma zamanı (net462 kütüphane)
│  ├─ CrmAgents.Runner/       ← komut satırı uygulaması (net462 exe) + App.config.ornek
│  ├─ Crm.Plugins/            ← plugin derlemesi (net462, imzalı) + PluginBase + örnek plugin
│  ├─ Crm.Workflows/          ← custom workflow activity derlemesi (net462, imzalı) + örnek aktivite
│  └─ CrmKey.snk              ← örnek güçlü ad anahtarı (kendi anahtarınızla değiştirin)
├─ tests/CrmAgents.Tests/     ← xUnit testleri (net462): erişim, katalog, araçlar, orkestratör, plugin, workflow
├─ .github/workflows/         ← CI: her push'ta derleme + testler (Windows)
├─ ERISIMLER.md               ← erişim matrisi, CRM uygulama kullanıcıları, gizli bilgi yönetimi
└─ Directory.Build.props      ← tüm projeler: TargetFramework = net462
```

## Kurulum

1. **Gereksinimler:** Visual Studio 2019/2022 ya da .NET SDK 8+ ve .NET Framework 4.6.2 (Developer Pack ya da `Microsoft.NETFramework.ReferenceAssemblies`; projede zaten tanımlı).
2. **App.config:** `src/CrmAgents.Runner/App.config.ornek` dosyasını aynı klasöre `App.config` adıyla kopyalayın (`App.config` depoya alınmaz, `.gitignore` kapsamındadır). CRM URL'lerini kendi ortamınıza göre düzenleyin. Gizli değerler dosyaya yazılmaz, `%CRM_OKUMA_CLIENT_SECRET%` gibi ortam değişkenlerinden okunur. Değerleri Azure Key Vault ya da benzeri bir kasadan sağlayın (bkz. [ERISIMLER.md](ERISIMLER.md)).
3. **CRM uygulama kullanıcıları:** salt okunur `CrmOkuma` ve System Customizer rolündeki `CrmOzellestirme` (ayrıntılar ERISIMLER.md'de).
4. **Claude API kimliği:** önerilen yol `ant auth login` komutudur (tarayıcıyla giriş, anahtar kopyalamaya gerek yok). Alternatif olarak `ANTHROPIC_API_KEY` ortam değişkeni.
   > Not: Claude Code içinde çalışıyorsanız ve Claude Code kendi `/login` oturumunun süresinin dolduğunu söylerse devam etmeden önce `/login` çalıştırın. Aksi halde Claude Code bu girişe sormadan geçebilir; bu durumda o ana kadarki konuşma Console organizasyonuna gönderilir ve oradan faturalanır.
5. **Derleme:**
   ```powershell
   dotnet build CrmAgents.sln -c Release
   ```
6. **İmza anahtarı:** `src/CrmKey.snk` örnek amaçlı üretildi. Kurum anahtarınız varsa onunla değiştirin (`sn -k src\CrmKey.snk`).
7. **Testler:** `dotnet test CrmAgents.sln` (ayrıntılar aşağıda, [Testler](#testler) bölümünde).

## Testler

```powershell
dotnet test CrmAgents.sln
```

Testler Claude API'ye ve CRM'e **bağlanmaz**; anahtar veya bağlantı dizesi gerekmez. Dosya sistemi testleri `%TEMP%` altında geçici çalışma alanları kurar, CRM servisleri Moq ile taklit edilir. .NET Framework 4.6.2 hedeflendiği için testler Windows'ta çalışır (CI: `windows-latest`).

| Test sınıfı | Kapsam |
|---|---|
| `AccessGuardTests` | Okuma/yazma klasörleri, `..` ve mutlak yolla dışarı çıkma, gizli dosyalar (`App.config`, `.env.*`, `.snk`, `.pfx` …), 8.3 kısa adlar, geçersiz yollar, CRM yetkileri |
| `AgentCatalogTests` | `ajanlar.json` okuma, varsayılanlar, yorum/sondaki virgül, yinelenen kimlik, geçersiz efor/aşama/tur değerleri, sistem promptu |
| `RepositoryConfigurationTests` | **Depodaki gerçek katalog:** araçlar kayıtlı mı, promptlar var mı, araç yetkileri profille uyumlu mu, paralel ajanların yazma klasörleri çakışıyor mu |
| `FileToolsTests`, `ToolRegistryTests`, `ToolArgsTests` | `list_files` / `read_file` / `write_file`, araçların profile ve çevrimdışı moda göre verilmesi, araç girdisi okuma |
| `AgentOrchestratorTests` | Paralel sınır (`--paralel`), pipeline aşama sırası ve rapor aktarımı, eksik prompt, iptal (Ctrl+C) sonrası özetin korunması |
| `CrmCreateSolutionToolTests` | Yeni yayıncı ön eklerinin (`customization_prefix`, `option_value_prefix`) CRM kurallarına göre DryRun'da da doğrulanması |
| `FetchXmlLimitTests`, `CrmFormatTests` | Kayıt sınırı (`enFazlaKayit`, aggregate dahil), CRM değerlerinin JSON'a çevrilmesi |
| `TelefonNormalizasyonPluginTests` | Örnek plugin, CRM'in çağırdığı gibi (`IPlugin.Execute`); yabancı numaralara dokunulmaması |
| `IsGunuEkleActivityTests` | Örnek workflow aktivitesi `WorkflowInvoker` ile: hafta sonu, resmi tatil, Türkiye saati gün sınırı |
| `CommandLineOptionsTests` | Komut satırı parametreleri ve hatalı kullanım mesajları |

Yeni bir plugin veya workflow aktivitesi eklediğinizde aynı kalıpla (`Mock<IServiceProvider>` / `WorkflowInvoker`) testini `tests/CrmAgents.Tests` altına ekleyin.

## Çalıştırma

```powershell
cd src\CrmAgents.Runner\bin\Release\net462
```

```powershell
.\CrmAgents.Runner.exe --liste
```

```powershell
.\CrmAgents.Runner.exe --talep talepler\TLP-2026-001.md
```

```powershell
.\CrmAgents.Runner.exe --talep talepler\TLP-2026-001.md --mod pipeline
```

```powershell
.\CrmAgents.Runner.exe --talep talepler\TLP-2026-001.md --ajanlar plugin-gelistirici,workflow-gelistirici --cevrimdisi
```

| Parametre | Açıklama |
|---|---|
| `-t, --talep` | Talep dosyası (çalışma alanı köküne göre) |
| `-a, --ajanlar` | Yalnızca seçilen ajanlar (virgülle) |
| `-m, --mod` | `paralel` (varsayılan) ya da `pipeline` |
| `--paralel <n>` | Aynı anda en fazla n ajan |
| `--cevrimdisi` | CRM'e bağlanmadan çalış (CRM araçları ajanlara verilmez) |
| `--uygula` | CRM DryRun'ı kapatır: çözüm/yayıncı oluşturma ve bileşen ekleme gerçekten yapılır |
| `-l, --liste` | Ajanları, araçlarını ve erişim profillerini listele |

Çalışma sırasında her ajanın çıktısı konsolda kendi renginde ve `[ajan-id]` önekiyle görünür. Ayrıntılı günlükler `ciktilar/loglar/`, çalışma özeti `ciktilar/ozet_{TalepNo}_{zaman}.md` altına yazılır.

## Yeni ajan eklemek

1. `ajanlar/promptlar/yeni-ajan.md` dosyasını yazın (rol, kaynaklar, ilkeler, çıktılar).
2. `ajanlar/ajanlar.json` içine bir giriş ekleyin: `id`, `ad`, `asama`, `prompt`, `araclar`, `erisim`.
3. Yeni bir araç gerekiyorsa `src/CrmAgents.Core/Tools/` altına `IAgentTool` uygulayan bir sınıf yazın ve `ToolRegistry.CreateDefault()` içine ekleyin. Araç, gerektirdiği yetkiyi `Permission` ile bildirir; erişim profili bu yetkiyi vermiyorsa araç ajana sunulmaz.

Kod değişikliği gerekmeden ajan eklenebilir, prompt ve erişim değiştirilebilir. Yalnızca yeni araç türleri derleme gerektirir.

Katalog yüklenirken doğrulanır: kimlik yalnızca harf, rakam, `-` ve `_` içerebilir; `efor` `low | medium | high | max` olmalıdır; `asama`, `enFazlaTur`, `enFazlaCiktiToken` ve `enFazlaKayit` en az 1 olmalıdır. Değişiklikten sonra `dotnet test` çalıştırın: `RepositoryConfigurationTests` yeni ajanın araçlarını, promptunu ve yazma klasörlerinin diğer ajanlarla çakışmadığını denetler.

## Claude API ayrıntıları

- **Model:** `claude-opus-5-5` (`ajanlar.json` > `varsayilanlar.model`; ajan bazında değiştirilebilir).
- **Düşünme ve efor:** Opus 5.5'te düşünme (adaptive thinking) her zaman açıktır, derinliği `efor` belirler (`low` / `medium` / `high` / `max`). Analiz ve kod ajanları `high`, çözüm paketi ajanı `medium` ile çalışır.
- **Reddedilen istekler için yedek model:** `redYedekModeli: true` (varsayılan). Güvenlik sınıflandırıcısı bir isteği reddederse sunucu, kategoriye uygun yedek modelle otomatik yeniden dener (`server-side-fallback-2026-07-01`, `fallbacks: "default"`). Kapatmak için `false` yapın.
- **Prompt önbellekleme:** araç tanımları ve sistem promptu ajan boyunca sabit tutulur. Otomatik önbellekleme sayesinde her turda büyüyen geçmiş yeniden kullanılır; özet tablodaki "Önbellekten okunan" sütunu bunu gösterir.
- **Güvenlik sınırları:** tur sınırı (`enFazlaTur`), çıktı sınırı (`enFazlaCiktiToken`), Ctrl+C ile güvenli iptal.
- SDK: resmi `Anthropic` NuGet paketi (13.18.0, .NET Standard 2.0, net462 ile uyumlu). .NET Framework 4.6.2'de TLS 1.2 açıkça etkinleştirilir.

## Sorun giderme

| Belirti | Çözüm |
|---|---|
| `CRM bağlantısı kurulamadı ... çözümlenmemiş ortam değişkeni` | `CRM_*` ortam değişkenlerini ayarlayın (ERISIMLER.md) |
| `App.config içinde bu adla bir bağlantı dizesi yok` | `App.config.ornek` dosyasını `App.config` adıyla kopyalayıp yeniden derleyin |
| `Claude API kimlik doğrulaması başarısız` | `ant auth login` çalıştırın ya da `ANTHROPIC_API_KEY` ayarlayın |
| Derlemede `MSB3030 ... dosyası bulunamadığı için kopyalanamadı` | Depo yolu Windows'un 260 karakter sınırını aşıyor. Depoyu daha kısa bir yola taşıyın (ör. `D:\Projeler\CrmAgents`) ya da Windows'ta uzun yol desteğini açın |
| Ajan `TurnLimitReached` ile bitiyor | `ajanlar.json` içinde `enFazlaTur` değerini artırın ya da talebi bölün |
