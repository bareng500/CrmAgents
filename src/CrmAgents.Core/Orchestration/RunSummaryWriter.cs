using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CrmAgents.Core.Agents;
using CrmAgents.Core.Configuration;

namespace CrmAgents.Core.Orchestration
{
    /// <summary>Çalışma sonunda konsola özet tablo basar ve ciktilar/ altına Markdown özet yazar.</summary>
    public static class RunSummaryWriter
    {
        public static void PrintToConsole(IReadOnlyList<AgentRunResult> results)
        {
            Console.WriteLine();
            Console.WriteLine("================ ÖZET ================");
            foreach (var r in results)
            {
                var old = Console.ForegroundColor;
                Console.ForegroundColor = r.Succeeded ? ConsoleColor.Green : ConsoleColor.Red;
                Console.Write(r.Succeeded ? "  [OK]   " : "  [HATA] ");
                Console.ForegroundColor = old;
                Console.WriteLine("{0,-22} {1,-16} tur:{2,-3} dosya:{3,-3} token(g/ç):{4}/{5}  {6}",
                    r.Agent.Id, r.Status, r.Turns, r.WrittenFiles.Count, r.InputTokens, r.OutputTokens, FormatDuration(r.Duration));
                if (!string.IsNullOrWhiteSpace(r.ErrorMessage))
                    Console.WriteLine("         " + r.ErrorMessage);
            }
            Console.WriteLine("=====================================");
        }

        public static string WriteMarkdown(RunnerSettings settings, string runId, TalepDocument talep, IReadOnlyList<AgentRunResult> results)
        {
            var folder = Path.Combine(settings.WorkspaceRoot, "ciktilar");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "ozet_" + talep.TalepNo + "_" + runId + ".md");

            var sb = new StringBuilder();
            sb.AppendLine("# Ajan çalışma özeti — " + talep.TalepNo);
            sb.AppendLine();
            sb.AppendLine("- Çalışma: `" + runId + "`");
            sb.AppendLine("- Talep: `" + talep.RelativePath + "`");
            sb.AppendLine("- CRM DryRun: " + (settings.CrmDryRun ? "açık" : "kapalı") + ", çevrimdışı: " + (settings.Offline ? "evet" : "hayır"));
            sb.AppendLine();
            sb.AppendLine("| Ajan | Durum | Tur | Araç çağrısı | Girdi token | Çıktı token | Önbellekten okunan | Süre |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|");
            foreach (var r in results)
            {
                sb.AppendLine(string.Format("| {0} | {1} | {2} | {3} | {4} | {5} | {6} | {7} |",
                    r.Agent.DisplayName, r.Status, r.Turns, r.ToolCalls, r.InputTokens, r.OutputTokens, r.CacheReadTokens, FormatDuration(r.Duration)));
            }

            foreach (var r in results)
            {
                sb.AppendLine();
                sb.AppendLine("## " + r.Agent.DisplayName + " (`" + r.Agent.Id + "`)");
                sb.AppendLine();
                if (r.WrittenFiles.Any())
                {
                    sb.AppendLine("**Yazılan dosyalar:**");
                    foreach (var f in r.WrittenFiles) sb.AppendLine("- `" + f + "`");
                    sb.AppendLine();
                }
                if (!string.IsNullOrWhiteSpace(r.ErrorMessage))
                {
                    sb.AppendLine("> **Hata:** " + r.ErrorMessage);
                    sb.AppendLine();
                }
                if (!string.IsNullOrWhiteSpace(r.FinalReport))
                {
                    sb.AppendLine(r.FinalReport);
                    sb.AppendLine();
                }
                if (r.LogFile != null)
                    sb.AppendLine("_Ayrıntılı günlük: `" + MakeRelative(settings.WorkspaceRoot, r.LogFile) + "`_");
            }

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            return path;
        }

        /// <summary>
        /// Süreyi "dd:ss", bir saati aşarsa "s:dd:ss" biçiminde yazar. (Yalnızca "mm\:ss" biçimi saatleri yutuyordu:
        /// 1 saat 5 dakika "05:00" görünüyordu.)
        /// </summary>
        public static string FormatDuration(TimeSpan duration)
        {
            if (duration < TimeSpan.Zero) duration = TimeSpan.Zero;
            var minutesSeconds = duration.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
            return duration.TotalHours >= 1
                ? ((int)duration.TotalHours).ToString(CultureInfo.InvariantCulture) + ":" + minutesSeconds
                : minutesSeconds;
        }

        private static string MakeRelative(string root, string path)
        {
            var r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return path.StartsWith(r, StringComparison.OrdinalIgnoreCase) ? path.Substring(r.Length).Replace('\\', '/') : path;
        }
    }
}
