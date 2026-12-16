using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CrmAgents.Core.Orchestration
{
    /// <summary>İş biriminden gelen talep (requirement) dosyası.</summary>
    public sealed class TalepDocument
    {
        private static readonly Regex TalepNoPattern = new Regex(@"\b(TLP-\d{4}-\d{3,})\b", RegexOptions.IgnoreCase);

        public string RelativePath { get; private set; }
        public string TalepNo { get; private set; }
        public string Content { get; private set; }

        public static TalepDocument Load(string workspaceRoot, string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("Talep dosyası belirtilmedi (--talep).");

            // Mutlak yollar da normalleştirilir: aksi halde "D:\Kok\..\Baska\talep.md" kök önekiyle başladığı için
            // çalışma alanı içinde sanılır (Path.Combine mutlak yolu olduğu gibi döndürür).
            var full = Path.GetFullPath(Path.Combine(workspaceRoot, path));
            if (!File.Exists(full))
                throw new FileNotFoundException("Talep dosyası bulunamadı: " + full, full);

            var root = Path.GetFullPath(workspaceRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Talep dosyası çalışma alanı içinde olmalıdır (ajanlar yalnızca çalışma alanını okuyabilir): " + full);

            var content = File.ReadAllText(full, Encoding.UTF8);
            var match = TalepNoPattern.Match(Path.GetFileName(full) + " " + content);

            return new TalepDocument
            {
                RelativePath = full.Substring(root.Length).Replace('\\', '/'),
                Content = content,
                TalepNo = match.Success ? match.Groups[1].Value.ToUpperInvariant() : Path.GetFileNameWithoutExtension(full),
            };
        }
    }
}
