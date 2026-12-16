using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CrmAgents.Core.Tools
{
    /// <summary>list_files: çalışma alanındaki okunabilir bir klasörü listeler.</summary>
    public sealed class ListFilesTool : IAgentTool
    {
        private const int MaxEntries = 400;
        private static readonly string[] SkippedFolders = { "bin", "obj", ".vs", ".git", "packages", "node_modules" };

        public string Name => "list_files";
        public string Description =>
            "Çalışma alanındaki bir klasörün içeriğini listeler (köke göre göreli yol). " +
            "Yol verilmezse bu ajanın okuyabildiği ve yazabildiği klasörleri döndürür. bin/obj gibi derleme klasörleri atlanır.";
        public ToolPermission Permission => ToolPermission.FileSystem;
        public ToolSchema Schema { get; } = new ToolSchema()
            .String("path", "Listelenecek klasör, örn. 'talepler' veya 'src/Crm.Plugins'. Boş bırakılırsa erişilebilir klasörler listelenir.")
            .Boolean("recursive", "Alt klasörler de listelensin mi (varsayılan false).");

        public Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken)
        {
            var guard = context.Guard;
            var path = args.GetString("path", required: false);

            if (string.IsNullOrWhiteSpace(path))
            {
                var sb = new StringBuilder();
                sb.AppendLine("Okunabilir klasörler: " + string.Join(", ", guard.ReadableFolders));
                sb.AppendLine("Yazılabilir klasörler: " + string.Join(", ", guard.WritableFolders));
                return Task.FromResult(sb.ToString());
            }

            var full = guard.ResolveForRead(path);
            if (!Directory.Exists(full))
                throw new ToolException("Klasör bulunamadı: " + path);

            var recursive = args.GetBool("recursive", false);
            var output = new StringBuilder();
            var count = 0;

            foreach (var entry in Enumerate(full, recursive))
            {
                // Ajana kapalı dosyalar (App.config, .env, anahtarlar) listede de gösterilmez.
                if (!guard.CanRead(entry)) continue;

                if (++count > MaxEntries)
                {
                    output.AppendLine("… (liste " + MaxEntries + " girdide kesildi; daha dar bir klasör seç)");
                    break;
                }

                if (Directory.Exists(entry))
                    output.AppendLine("[klasör] " + guard.ToRelative(entry) + "/");
                else
                    output.AppendLine(guard.ToRelative(entry) + "  (" + new FileInfo(entry).Length + " bayt)");
            }

            return Task.FromResult(count == 0 ? "(boş klasör)" : output.ToString());
        }

        private static System.Collections.Generic.IEnumerable<string> Enumerate(string folder, bool recursive)
        {
            foreach (var dir in Directory.GetDirectories(folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                if (SkippedFolders.Contains(Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase)) continue;
                yield return dir;
                if (recursive)
                    foreach (var child in Enumerate(dir, true))
                        yield return child;
            }
            foreach (var file in Directory.GetFiles(folder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                yield return file;
        }
    }

    /// <summary>read_file: metin dosyası okur.</summary>
    public sealed class ReadFileTool : IAgentTool
    {
        private const int MaxChars = 200000;

        public string Name => "read_file";
        public string Description => "Çalışma alanındaki bir metin dosyasını okur (köke göre göreli yol).";
        public ToolPermission Permission => ToolPermission.FileSystem;
        public ToolSchema Schema { get; } = new ToolSchema()
            .String("path", "Okunacak dosya, örn. 'talepler/TLP-2026-001.md'.", required: true);

        public Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken)
        {
            var path = args.GetString("path");
            var full = context.Guard.ResolveForRead(path);
            if (!File.Exists(full))
                throw new ToolException("Dosya bulunamadı: " + path);

            var text = File.ReadAllText(full, Encoding.UTF8);
            if (text.Length > MaxChars)
                text = text.Substring(0, MaxChars) + Environment.NewLine + "… [dosya " + MaxChars + " karakterde kesildi]";
            return Task.FromResult(text);
        }
    }

    /// <summary>write_file: yalnızca erişim profilindeki yazılabilir klasörlere dosya yazar.</summary>
    public sealed class WriteFileTool : IAgentTool
    {
        public string Name => "write_file";
        public string Description =>
            "Bir dosyayı oluşturur veya üzerine yazar (UTF-8). Yalnızca bu ajanın yazılabilir klasörlerine yazılabilir; " +
            "gerekli alt klasörler otomatik oluşturulur. Uzun içerikleri parçalar halinde yazmak için append=true kullan.";
        public ToolPermission Permission => ToolPermission.FileSystem;
        public ToolSchema Schema { get; } = new ToolSchema()
            .String("path", "Yazılacak dosya, örn. 'src/Crm.Plugins/Plugins/AccountVergiNoPlugin.cs'.", required: true)
            .String("content", "Dosya içeriğinin tamamı (veya append=true ise eklenecek parça).", required: true)
            .Boolean("append", "true ise içerik dosyanın sonuna eklenir (varsayılan false).");

        public Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken)
        {
            var path = args.GetString("path");
            var content = args.GetString("content") ?? string.Empty;
            var append = args.GetBool("append", false);

            var full = context.Guard.ResolveForWrite(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full));

            var encoding = new UTF8Encoding(false);
            if (append) File.AppendAllText(full, content, encoding);
            else File.WriteAllText(full, content, encoding);

            var relative = context.Guard.ToRelative(full);
            context.RecordWrite(relative);
            context.Log.Info((append ? "Eklendi: " : "Yazıldı: ") + relative);

            return Task.FromResult((append ? "Eklendi: " : "Yazıldı: ") + relative + " (" + new FileInfo(full).Length + " bayt)");
        }
    }
}
