using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CrmAgents.Core.Agents
{
    /// <summary>
    /// ajanlar/ajanlar.json dosyasının kök nesnesi.
    /// </summary>
    public sealed class AgentCatalog
    {
        public const string CatalogFileName = "ajanlar.json";

        [JsonPropertyName("varsayilanlar")]
        public AgentDefaults Defaults { get; set; } = new AgentDefaults();

        [JsonPropertyName("ajanlar")]
        public List<AgentDefinition> Agents { get; set; } = new List<AgentDefinition>();

        /// <summary>Katalog klasörünün tam yolu (promptlar buna göre çözülür).</summary>
        [JsonIgnore]
        public string FolderPath { get; private set; }

        public static AgentCatalog Load(string agentsFolder)
        {
            var path = Path.Combine(agentsFolder, CatalogFileName);
            if (!File.Exists(path))
                throw new FileNotFoundException("Ajan kataloğu bulunamadı: " + path, path);

            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            };

            var catalog = JsonSerializer.Deserialize<AgentCatalog>(File.ReadAllText(path), options)
                          ?? throw new InvalidDataException("Ajan kataloğu boş: " + path);
            catalog.FolderPath = Path.GetFullPath(agentsFolder);

            foreach (var agent in catalog.Agents)
                agent.ApplyDefaults(catalog.Defaults);

            var duplicate = catalog.Agents.GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase)
                                          .FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null)
                throw new InvalidDataException("Aynı kimliğe sahip birden fazla ajan var: " + duplicate.Key);

            return catalog;
        }

        public AgentDefinition Find(string id)
            => Agents.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));

        /// <summary>Ortak prompt + ajanın kendi promptu.</summary>
        public string BuildSystemPrompt(AgentDefinition agent)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Defaults.CommonPromptFile))
            {
                var common = Path.Combine(FolderPath, Defaults.CommonPromptFile);
                if (File.Exists(common))
                    parts.Add(File.ReadAllText(common));
            }

            var own = Path.Combine(FolderPath, agent.PromptFile);
            if (!File.Exists(own))
                throw new FileNotFoundException(agent.Id + " ajanının prompt dosyası bulunamadı: " + own, own);
            parts.Add(File.ReadAllText(own));

            return string.Join(Environment.NewLine + Environment.NewLine, parts);
        }
    }

    public sealed class AgentDefaults
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = "claude-opus-5-5";

        /// <summary>low | medium | high | max</summary>
        [JsonPropertyName("efor")]
        public string Effort { get; set; } = "high";

        [JsonPropertyName("enFazlaTur")]
        public int MaxTurns { get; set; } = 40;

        [JsonPropertyName("enFazlaCiktiToken")]
        public int MaxTokens { get; set; } = 16000;

        /// <summary>Model bir isteği güvenlik sınıflandırıcısı nedeniyle reddederse sunucu tarafında yedek modele yönlendir.</summary>
        [JsonPropertyName("redYedekModeli")]
        public bool RefusalFallback { get; set; } = true;

        [JsonPropertyName("ortakPrompt")]
        public string CommonPromptFile { get; set; } = "promptlar/_ortak.md";
    }

    /// <summary>
    /// Tek bir ajanın tanımı: kimlik, model ayarları, prompt, araçlar ve erişim profili.
    /// </summary>
    public sealed class AgentDefinition
    {
        [JsonPropertyName("id")]
        public string Id { get; set; }

        [JsonPropertyName("ad")]
        public string DisplayName { get; set; }

        [JsonPropertyName("aciklama")]
        public string Description { get; set; }

        /// <summary>Pipeline modunda çalışma sırası (1 = ilk). Aynı aşamadaki ajanlar paralel çalışır.</summary>
        [JsonPropertyName("asama")]
        public int Stage { get; set; } = 1;

        [JsonPropertyName("model")]
        public string Model { get; set; }

        [JsonPropertyName("efor")]
        public string Effort { get; set; }

        [JsonPropertyName("enFazlaTur")]
        public int? MaxTurns { get; set; }

        [JsonPropertyName("enFazlaCiktiToken")]
        public int? MaxTokens { get; set; }

        [JsonPropertyName("redYedekModeli")]
        public bool? RefusalFallback { get; set; }

        [JsonPropertyName("prompt")]
        public string PromptFile { get; set; }

        /// <summary>Ajanın kullanabileceği araç adları (ToolRegistry'deki adlar).</summary>
        [JsonPropertyName("araclar")]
        public List<string> Tools { get; set; } = new List<string>();

        [JsonPropertyName("erisim")]
        public AccessProfile Access { get; set; } = new AccessProfile();

        [JsonPropertyName("renk")]
        public string ConsoleColor { get; set; }

        internal void ApplyDefaults(AgentDefaults d)
        {
            if (string.IsNullOrWhiteSpace(Id))
                throw new InvalidDataException("Ajan tanımında 'id' zorunludur.");
            if (string.IsNullOrWhiteSpace(PromptFile))
                PromptFile = "promptlar/" + Id + ".md";

            DisplayName = string.IsNullOrWhiteSpace(DisplayName) ? Id : DisplayName;
            Model = string.IsNullOrWhiteSpace(Model) ? d.Model : Model;
            Effort = string.IsNullOrWhiteSpace(Effort) ? d.Effort : Effort;
            MaxTurns = MaxTurns ?? d.MaxTurns;
            MaxTokens = MaxTokens ?? d.MaxTokens;
            RefusalFallback = RefusalFallback ?? d.RefusalFallback;
            Access = Access ?? new AccessProfile();
            Access.Crm = Access.Crm ?? new CrmAccess();
            Access.FileSystem = Access.FileSystem ?? new FileSystemAccess();
            Access.FileSystem.Read = Access.FileSystem.Read ?? new List<string>();
            Access.FileSystem.Write = Access.FileSystem.Write ?? new List<string>();
            Tools = Tools ?? new List<string>();

            Validate();
        }

        private static readonly Regex IdPattern = new Regex(@"^[\p{L}\p{N}][\p{L}\p{N}_-]*$");
        private static readonly string[] Efforts = { "low", "medium", "high", "max" };

        /// <summary>
        /// Yazım hatalarını çalışma başlamadan yakalar: aksi halde geçersiz efor sessizce 'high' sayılır,
        /// geçersiz kimlik ise ancak günlük dosyası açılırken (ajan başladıktan sonra) hata verir.
        /// </summary>
        private void Validate()
        {
            var where = "'" + Id + "' ajanı: ";
            if (!IdPattern.IsMatch(Id))
                throw new InvalidDataException(where + "kimlik yalnızca harf, rakam, '-' ve '_' içerebilir (günlük dosyası adında kullanılır).");
            if (!Efforts.Contains(Effort.Trim().ToLowerInvariant()))
                throw new InvalidDataException(where + "'efor' değeri geçersiz: '" + Effort + "' (low | medium | high | max).");
            if (Stage < 1)
                throw new InvalidDataException(where + "'asama' en az 1 olmalıdır.");
            if (MaxTurns < 1)
                throw new InvalidDataException(where + "'enFazlaTur' en az 1 olmalıdır.");
            if (MaxTokens < 1)
                throw new InvalidDataException(where + "'enFazlaCiktiToken' en az 1 olmalıdır.");
            if (Access.Crm.MaxRecords < 1)
                throw new InvalidDataException(where + "'enFazlaKayit' en az 1 olmalıdır.");
        }
    }

    /// <summary>
    /// Ajanın erişim profili ("örnek erişimler"): hangi CRM bağlantısını, hangi yetkiyle
    /// kullanabileceği ve dosya sisteminde nereleri okuyup nereye yazabileceği.
    /// </summary>
    public sealed class AccessProfile
    {
        /// <summary>App.config connectionStrings içindeki bağlantı adı. Boşsa ajan CRM'e bağlanmaz.</summary>
        [JsonPropertyName("crmBaglantisi")]
        public string CrmConnection { get; set; }

        [JsonPropertyName("crm")]
        public CrmAccess Crm { get; set; } = new CrmAccess();

        [JsonPropertyName("dosyaSistemi")]
        public FileSystemAccess FileSystem { get; set; } = new FileSystemAccess();
    }

    public sealed class CrmAccess
    {
        /// <summary>Varlık/alan/ilişki metadata'sını okuyabilir.</summary>
        [JsonPropertyName("metadataOkuma")]
        public bool ReadMetadata { get; set; }

        /// <summary>FetchXML ile salt okunur veri sorgulayabilir.</summary>
        [JsonPropertyName("veriSorgulama")]
        public bool QueryData { get; set; }

        /// <summary>Tek sorguda dönebilecek en fazla kayıt.</summary>
        [JsonPropertyName("enFazlaKayit")]
        public int MaxRecords { get; set; } = 50;

        /// <summary>Yayıncı/çözüm oluşturabilir, çözüme bileşen ekleyebilir.</summary>
        [JsonPropertyName("cozumYonetimi")]
        public bool ManageSolutions { get; set; }

        /// <summary>Çözümü zip olarak dışa aktarabilir.</summary>
        [JsonPropertyName("cozumDisaAktarma")]
        public bool ExportSolutions { get; set; }
    }

    public sealed class FileSystemAccess
    {
        /// <summary>Okunabilir klasörler (köke göre). Yazılabilir klasörler otomatik olarak okunabilirdir.</summary>
        [JsonPropertyName("okuma")]
        public List<string> Read { get; set; } = new List<string>();

        /// <summary>Yazılabilir klasörler (köke göre).</summary>
        [JsonPropertyName("yazma")]
        public List<string> Write { get; set; } = new List<string>();
    }
}
