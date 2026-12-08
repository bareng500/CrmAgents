using System;
using System.Configuration;
using System.IO;

namespace CrmAgents.Core.Configuration
{
    /// <summary>
    /// App.config &lt;appSettings&gt; değerlerinden okunan çalışma ayarları.
    /// </summary>
    public sealed class RunnerSettings
    {
        public const string SolutionFileName = "CrmAgents.sln";

        /// <summary>Ajanların okuyup yazabildiği çalışma alanı kökü (depo kökü).</summary>
        public string WorkspaceRoot { get; set; }

        /// <summary>Ajan tanımlarının (ajanlar.json + promptlar) bulunduğu klasör, köke göre.</summary>
        public string AgentsFolder { get; set; } = "ajanlar";

        /// <summary>Çalışma günlüklerinin yazılacağı klasör, köke göre.</summary>
        public string LogFolder { get; set; } = "ciktilar/loglar";

        /// <summary>Aynı anda çalışabilecek en fazla ajan sayısı.</summary>
        public int MaxParallelAgents { get; set; } = 4;

        /// <summary>true ise CRM'de değişiklik yapan araçlar yalnızca ne yapacaklarını raporlar.</summary>
        public bool CrmDryRun { get; set; } = true;

        /// <summary>true ise CRM'e hiç bağlanılmaz; CRM araçları ajanlara verilmez.</summary>
        public bool Offline { get; set; }

        /// <summary>CRM bağlantı zaman aşımı (çözüm dışa aktarımı uzun sürebilir).</summary>
        public TimeSpan CrmTimeout { get; set; } = TimeSpan.FromMinutes(10);

        public static RunnerSettings LoadFromAppConfig()
        {
            var s = new RunnerSettings();
            var app = ConfigurationManager.AppSettings;

            var root = app["Calisma:Kok"];
            s.WorkspaceRoot = string.IsNullOrWhiteSpace(root)
                ? FindWorkspaceRoot(AppDomain.CurrentDomain.BaseDirectory)
                : Path.GetFullPath(Environment.ExpandEnvironmentVariables(root));

            s.AgentsFolder = Value(app["Ajanlar:Klasor"], s.AgentsFolder);
            s.LogFolder = Value(app["Calisma:LogKlasoru"], s.LogFolder);

            if (int.TryParse(app["Ajanlar:EnFazlaParalel"], out var maxPar) && maxPar > 0)
                s.MaxParallelAgents = maxPar;

            if (bool.TryParse(app["Crm:DryRun"], out var dryRun))
                s.CrmDryRun = dryRun;

            if (bool.TryParse(app["Crm:Cevrimdisi"], out var offline))
                s.Offline = offline;

            if (int.TryParse(app["Crm:ZamanAsimiDakika"], out var minutes) && minutes > 0)
                s.CrmTimeout = TimeSpan.FromMinutes(minutes);

            return s;
        }

        /// <summary>
        /// Çalıştırılabilir dosyanın klasöründen yukarı doğru CrmAgents.sln dosyasını arar.
        /// Bulamazsa geçerli çalışma klasörünü döndürür.
        /// </summary>
        public static string FindWorkspaceRoot(string startDirectory)
        {
            var dir = new DirectoryInfo(startDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, SolutionFileName)))
                    return dir.FullName;
                dir = dir.Parent;
            }
            return Directory.GetCurrentDirectory();
        }

        private static string Value(string configured, string fallback)
            => string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim();
    }
}
