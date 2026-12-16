using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Anthropic;
using CrmAgents.Core.Agents;
using CrmAgents.Core.Configuration;
using CrmAgents.Core.Orchestration;
using CrmAgents.Core.Tools;

namespace CrmAgents.Runner
{
    internal static class Program
    {
        private static async Task<int> Main(string[] args)
        {
            // .NET Framework 4.6.2: Claude API ve Dynamics 365 Online için TLS 1.2 zorunlu.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Console.OutputEncoding = Encoding.UTF8;

            CommandLineOptions options;
            try
            {
                options = CommandLineOptions.Parse(args);
            }
            catch (ArgumentException ex)
            {
                WriteError(ex.Message);
                CommandLineOptions.PrintHelp();
                return 2;
            }

            if (options.ShowHelp)
            {
                CommandLineOptions.PrintHelp();
                return 0;
            }

            try
            {
                var settings = RunnerSettings.LoadFromAppConfig();
                if (options.Offline) settings.Offline = true;
                if (options.ApplyCrmChanges) settings.CrmDryRun = false;
                if (options.MaxParallel.HasValue) settings.MaxParallelAgents = options.MaxParallel.Value;

                var catalog = AgentCatalog.Load(Path.Combine(settings.WorkspaceRoot, settings.AgentsFolder));
                var registry = ToolRegistry.CreateDefault();

                if (options.ListAgents)
                {
                    PrintAgents(catalog, registry);
                    return 0;
                }

                var agents = SelectAgents(catalog, options.AgentIds);
                var talep = TalepDocument.Load(settings.WorkspaceRoot, options.TalepPath);

                Console.WriteLine("Çalışma alanı : " + settings.WorkspaceRoot);
                Console.WriteLine("Talep         : " + talep.RelativePath + " (" + talep.TalepNo + ")");
                Console.WriteLine("Mod           : " + options.Mode + ", en fazla paralel: " + settings.MaxParallelAgents);
                Console.WriteLine("Ajanlar       : " + string.Join(", ", agents.Select(a => a.Id)));
                Console.WriteLine("CRM           : " + (settings.Offline ? "çevrimdışı" : (settings.CrmDryRun ? "DryRun (CRM'de değişiklik yapılmaz)" : "DEĞİŞİKLİKLER UYGULANACAK")));
                Console.WriteLine();

                // Kimlik bilgisi sırası: ANTHROPIC_API_KEY → ANTHROPIC_AUTH_TOKEN → 'ant auth login' profili.
                var client = new AnthropicClient();
                var runner = new AgentRunner(client, settings, registry);
                var orchestrator = new AgentOrchestrator(runner, catalog, settings);

                using (var cts = new CancellationTokenSource())
                {
                    Console.CancelKeyPress += (s, e) =>
                    {
                        e.Cancel = true;
                        Console.WriteLine("İptal isteniyor (ajanlar mevcut adımı bitirince duracak)...");
                        cts.Cancel();
                    };

                    var results = await orchestrator.RunAsync(agents, talep, options.Mode, cts.Token);

                    RunSummaryWriter.PrintToConsole(results);
                    var summary = RunSummaryWriter.WriteMarkdown(settings, orchestrator.RunId, talep, results);
                    Console.WriteLine("Özet: " + summary);

                    return results.All(r => r.Succeeded) ? 0 : 1;
                }
            }
            catch (Exception ex)
            {
                WriteError(ex.Message);
                return 3;
            }
        }

        internal static IReadOnlyList<AgentDefinition> SelectAgents(AgentCatalog catalog, IList<string> ids)
        {
            if (ids.Count == 0) return catalog.Agents;

            // Aynı ajan iki kez verilirse (ör. "plugin-gelistirici,Plugin-Gelistirici") iki kopyası aynı anda
            // aynı günlük dosyasını açmaya ve aynı klasörlere yazmaya çalışır; her ajan yalnızca bir kez çalışır.
            var selected = new List<AgentDefinition>();
            foreach (var id in ids)
            {
                var agent = catalog.Find(id) ?? throw new ArgumentException("Ajan bulunamadı: " + id + " (--liste ile mevcut ajanları görün)");
                if (!selected.Contains(agent))
                    selected.Add(agent);
            }
            return selected;
        }

        private static void PrintAgents(AgentCatalog catalog, ToolRegistry registry)
        {
            foreach (var a in catalog.Agents)
            {
                Console.WriteLine(a.Id + "  —  " + a.DisplayName + "  (aşama " + a.Stage + ", " + a.Model + ", efor " + a.Effort + ")");
                Console.WriteLine("    " + a.Description);
                Console.WriteLine("    Araçlar : " + string.Join(", ", a.Tools.Select(t => registry.Contains(t) ? t : t + "(?)")));
                Console.WriteLine("    CRM     : " + (string.IsNullOrWhiteSpace(a.Access.CrmConnection) ? "yok" : a.Access.CrmConnection)
                                  + " | metadata:" + a.Access.Crm.ReadMetadata + " sorgu:" + a.Access.Crm.QueryData
                                  + " (en fazla " + a.Access.Crm.MaxRecords + ") çözüm-yönetimi:" + a.Access.Crm.ManageSolutions
                                  + " dışa-aktarma:" + a.Access.Crm.ExportSolutions);
                Console.WriteLine("    Okuma   : " + string.Join(", ", a.Access.FileSystem.Read));
                Console.WriteLine("    Yazma   : " + string.Join(", ", a.Access.FileSystem.Write));
                Console.WriteLine();
            }
        }

        private static void WriteError(string message)
        {
            var old = Console.ForegroundColor;
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Error.WriteLine("HATA: " + message);
            Console.ForegroundColor = old;
        }
    }

    internal sealed class CommandLineOptions
    {
        public string TalepPath { get; private set; }
        public List<string> AgentIds { get; } = new List<string>();
        public RunMode Mode { get; private set; } = RunMode.Parallel;
        public bool Offline { get; private set; }
        public bool ApplyCrmChanges { get; private set; }
        public int? MaxParallel { get; private set; }
        public bool ListAgents { get; private set; }
        public bool ShowHelp { get; private set; }

        public static CommandLineOptions Parse(string[] args)
        {
            var o = new CommandLineOptions();
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                switch (arg.ToLowerInvariant())
                {
                    case "--talep":
                    case "-t":
                        o.TalepPath = Next(args, ref i, arg);
                        break;
                    case "--ajanlar":
                    case "-a":
                        var ids = Next(args, ref i, arg).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                                                        .Select(s => s.Trim())
                                                        .Where(s => s.Length > 0)
                                                        .ToList();
                        // Boş liste sessizce "tüm ajanlar" anlamına gelmesin.
                        if (ids.Count == 0)
                            throw new ArgumentException(arg + " en az bir ajan kimliği içermelidir.");
                        o.AgentIds.AddRange(ids);
                        break;
                    case "--mod":
                    case "-m":
                        var mode = Next(args, ref i, arg).ToLowerInvariant();
                        if (mode == "paralel" || mode == "parallel") o.Mode = RunMode.Parallel;
                        else if (mode == "pipeline" || mode == "asamali") o.Mode = RunMode.Pipeline;
                        else throw new ArgumentException("Geçersiz mod: " + mode + " (paralel | pipeline)");
                        break;
                    case "--paralel":
                        if (!int.TryParse(Next(args, ref i, arg), out var p) || p < 1)
                            throw new ArgumentException("--paralel pozitif bir sayı olmalıdır.");
                        o.MaxParallel = p;
                        break;
                    case "--cevrimdisi":
                    case "--offline":
                        o.Offline = true;
                        break;
                    case "--uygula":
                        o.ApplyCrmChanges = true;
                        break;
                    case "--liste":
                    case "-l":
                        o.ListAgents = true;
                        break;
                    case "--yardim":
                    case "--help":
                    case "-h":
                    case "/?":
                        o.ShowHelp = true;
                        break;
                    default:
                        throw new ArgumentException("Bilinmeyen parametre: " + arg);
                }
            }

            if (!o.ShowHelp && !o.ListAgents && string.IsNullOrWhiteSpace(o.TalepPath))
                throw new ArgumentException("--talep parametresi zorunludur.");
            return o;
        }

        private static string Next(string[] args, ref int i, string name)
        {
            if (i + 1 >= args.Length) throw new ArgumentException(name + " için değer eksik.");
            return args[++i];
        }

        public static void PrintHelp()
        {
            Console.WriteLine(@"
CrmAgents.Runner - Dynamics CRM paralel ajan çalıştırıcısı

Kullanım:
  CrmAgents.Runner.exe --talep <dosya> [seçenekler]

Seçenekler:
  -t, --talep <dosya>      Talep dosyası (çalışma alanı köküne göre), örn. talepler\TLP-2026-001.md
  -a, --ajanlar <liste>    Yalnızca bu ajanları çalıştır (virgülle), örn. talep-analiz,plugin-gelistirici
  -m, --mod <mod>          paralel (varsayılan): tüm ajanlar aynı anda
                           pipeline: aşama sırasıyla (analiz → plugin+workflow → çözüm paketi)
      --paralel <n>        Aynı anda en fazla n ajan
      --cevrimdisi         CRM'e bağlanma; ajanlar yalnızca dosyalarla çalışır
      --uygula             CRM DryRun'ı kapat (çözüm oluşturma/bileşen ekleme gerçekten yapılır)
  -l, --liste              Ajanları, araçlarını ve erişim profillerini listele
  -h, --yardim             Bu yardım

Örnekler:
  CrmAgents.Runner.exe --liste
  CrmAgents.Runner.exe --talep talepler\TLP-2026-001.md
  CrmAgents.Runner.exe --talep talepler\TLP-2026-001.md --mod pipeline
  CrmAgents.Runner.exe --talep talepler\TLP-2026-001.md --ajanlar plugin-gelistirici,workflow-gelistirici --cevrimdisi
");
        }
    }
}
