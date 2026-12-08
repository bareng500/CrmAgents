# ciktilar/

Ajanların ürettiği dokümanlar burada toplanır:

| Klasör | Yazan ajan | İçerik |
|---|---|---|
| `analiz/` | Talep Analiz Ajanı | `{TalepNo}-analiz.md`: talep analiz dokümanı |
| `plugin/` | Plugin Geliştirme Ajanı | `{TalepNo}-plugin-kayit.md`: plugin kayıt bilgileri ve test senaryoları |
| `workflow/` | Workflow Geliştirme Ajanı | `{TalepNo}-workflow-tasarim.md`: workflow tasarım dokümanı |
| `cozum/` | Çözüm Paketi Ajanı | Ek notlar (asıl çıktılar `cozum/` klasöründe) |
| `loglar/` | Çalıştırıcı | Her ajanın ayrıntılı çalışma günlüğü (araç çağrıları, girdi/çıktılar) |
| `ozet_*.md` | Çalıştırıcı | Çalışma özeti (durum, token kullanımı, yazılan dosyalar, ajan raporları) |

Kaynak kodlar doğrudan projelere yazılır: `src/Crm.Plugins/Plugins/` ve `src/Crm.Workflows/Activities/`.
