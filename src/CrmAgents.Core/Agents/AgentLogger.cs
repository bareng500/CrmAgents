using System;
using System.IO;
using System.Text;
using CrmAgents.Core.Configuration;

namespace CrmAgents.Core.Agents
{
    /// <summary>
    /// Paralel çalışan ajanların konsol çıktısını renkli ve önekli yazar; ayrıca her ajan için
    /// ciktilar/loglar altına Markdown biçiminde ayrıntılı bir çalışma günlüğü tutar.
    /// </summary>
    public sealed class AgentLogger : IDisposable
    {
        private static readonly object ConsoleLock = new object();
        private readonly AgentDefinition _agent;
        private readonly ConsoleColor _color;
        private readonly StreamWriter _file;

        public AgentLogger(AgentDefinition agent, RunnerSettings settings, string runId)
        {
            _agent = agent;
            _color = ParseColor(agent.ConsoleColor);

            var folder = Path.Combine(settings.WorkspaceRoot, settings.LogFolder);
            Directory.CreateDirectory(folder);
            FilePath = Path.Combine(folder, runId + "_" + agent.Id + ".md");
            _file = new StreamWriter(FilePath, false, new UTF8Encoding(false)) { AutoFlush = true };
            _file.WriteLine("# " + agent.DisplayName + " (" + agent.Id + ") - çalışma günlüğü");
            _file.WriteLine();
            _file.WriteLine("- Model: `" + agent.Model + "`, efor: `" + agent.Effort + "`");
            _file.WriteLine("- Başlangıç: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            _file.WriteLine();
        }

        public string FilePath { get; }

        public void Info(string message)
        {
            WriteConsole(message, _color);
            WriteFile(message);
        }

        public void Warn(string message)
        {
            WriteConsole("UYARI: " + message, ConsoleColor.Yellow);
            WriteFile("> **UYARI:** " + message);
        }

        public void Error(string message)
        {
            WriteConsole("HATA: " + message, ConsoleColor.Red);
            WriteFile("> **HATA:** " + message);
        }

        /// <summary>Yalnızca günlük dosyasına yazar (uzun içerikler için).</summary>
        public void Detail(string title, string body)
        {
            WriteFile("<details><summary>" + title + "</summary>" + Environment.NewLine + Environment.NewLine
                      + "```" + Environment.NewLine + Truncate(body, 20000) + Environment.NewLine + "```" + Environment.NewLine
                      + "</details>" + Environment.NewLine);
        }

        public void Section(string title)
        {
            WriteFile(Environment.NewLine + "## " + title + Environment.NewLine);
        }

        public static string Truncate(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max) return text;
            return text.Substring(0, max) + "… [" + (text.Length - max) + " karakter kısaltıldı]";
        }

        private void WriteConsole(string message, ConsoleColor color)
        {
            lock (ConsoleLock)
            {
                var old = Console.ForegroundColor;
                Console.ForegroundColor = color;
                Console.Write("[" + DateTime.Now.ToString("HH:mm:ss") + "][" + _agent.Id + "] ");
                Console.ForegroundColor = old;
                Console.WriteLine(message);
            }
        }

        private void WriteFile(string message)
        {
            lock (_file)
            {
                _file.WriteLine(message);
            }
        }

        private static ConsoleColor ParseColor(string value)
            => Enum.TryParse(value, true, out ConsoleColor c) ? c : ConsoleColor.Cyan;

        public void Dispose()
        {
            lock (_file)
            {
                _file.WriteLine();
                _file.WriteLine("- Bitiş: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                _file.Dispose();
            }
        }
    }
}
