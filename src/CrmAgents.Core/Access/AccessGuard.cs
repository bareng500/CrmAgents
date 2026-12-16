using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CrmAgents.Core.Agents;
using CrmAgents.Core.Configuration;
using CrmAgents.Core.Tools;

namespace CrmAgents.Core.Access
{
    /// <summary>
    /// Ajanın erişim profilini uygular:
    ///  - Dosya yollarını çalışma alanı köküne sabitler (.. ile dışarı çıkılamaz),
    ///  - Okuma/yazma yalnızca profilde listelenen klasörlerde yapılabilir,
    ///  - Gizli bilgi içerebilecek dosyalar hiçbir ajana açılmaz,
    ///  - CRM yetkilerini (metadata, sorgu, çözüm yönetimi, dışa aktarma) denetler.
    /// </summary>
    public sealed class AccessGuard
    {
        // Hiçbir ajanın okuyamayacağı / yazamayacağı dosyalar (bağlantı bilgisi, anahtar vb.)
        private static readonly string[] DeniedFileNames = { "app.config", "web.config", "connectionstrings.config", ".env" };
        private static readonly string[] DeniedExtensions = { ".snk", ".pfx", ".p12", ".pem", ".key", ".user", ".publishsettings" };

        // Okunabilse de hiçbir ajanın değiştiremeyeceği dosya türleri (proje/çözüm yapısı)
        private static readonly string[] ReadOnlyExtensions = { ".csproj", ".sln", ".props", ".targets", ".config", ".exe", ".dll" };

        private readonly AgentDefinition _agent;
        private readonly string _root;
        private readonly string _agentsFolder;
        private readonly List<string> _readRoots;
        private readonly List<string> _writeRoots;

        public AccessGuard(AgentDefinition agent, RunnerSettings settings)
        {
            _agent = agent;
            _root = Path.GetFullPath(settings.WorkspaceRoot).TrimEnd(Path.DirectorySeparatorChar);
            _agentsFolder = Combine(settings.AgentsFolder);

            var fs = agent.Access.FileSystem;
            _writeRoots = (fs.Write ?? new List<string>()).Select(Combine).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _readRoots = (fs.Read ?? new List<string>()).Select(Combine)
                .Concat(_writeRoots)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public string Root => _root;

        public IEnumerable<string> ReadableFolders => _readRoots.Select(ToRelative);
        public IEnumerable<string> WritableFolders => _writeRoots.Select(ToRelative);

        public string ResolveForRead(string relativePath)
        {
            var full = Combine(relativePath);
            EnsureNotDenied(full);
            if (!IsUnder(full, _readRoots))
                throw new ToolException("Okuma izni yok: '" + relativePath + "'. Okunabilir klasörler: " + string.Join(", ", ReadableFolders));
            return full;
        }

        public string ResolveForWrite(string relativePath)
        {
            var full = Combine(relativePath);
            EnsureNotDenied(full);

            if (IsUnder(full, new[] { _agentsFolder }))
                throw new ToolException("Ajan tanımları (ajanlar/) ajanlar tarafından değiştirilemez.");

            var ext = Path.GetExtension(full);
            if (ReadOnlyExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                throw new ToolException("'" + ext + "' uzantılı dosyalar ajanlar tarafından değiştirilemez (proje yapısı korunur).");

            if (!IsUnder(full, _writeRoots))
                throw new ToolException("Yazma izni yok: '" + relativePath + "'. Yazılabilir klasörler: " + string.Join(", ", WritableFolders));
            return full;
        }

        public bool CanRead(string fullPath) => IsUnder(fullPath, _readRoots) && !IsDenied(fullPath);

        public string ToRelative(string fullPath)
        {
            if (string.Equals(fullPath, _root, StringComparison.OrdinalIgnoreCase)) return ".";
            if (fullPath.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return fullPath.Substring(_root.Length + 1).Replace('\\', '/');
            return fullPath;
        }

        public bool HasPermission(ToolPermission permission)
        {
            var crm = _agent.Access.Crm;
            switch (permission)
            {
                case ToolPermission.FileSystem: return true;
                case ToolPermission.CrmReadMetadata: return crm.ReadMetadata;
                case ToolPermission.CrmQueryData: return crm.QueryData;
                case ToolPermission.CrmManageSolutions: return crm.ManageSolutions;
                case ToolPermission.CrmExportSolutions: return crm.ExportSolutions;
                default: return false;
            }
        }

        public void Demand(ToolPermission permission)
        {
            if (!HasPermission(permission))
                throw new ToolException("Bu ajanın erişim profili '" + permission + "' yetkisini vermiyor.");
        }

        public int MaxRecords => Math.Max(1, _agent.Access.Crm.MaxRecords);

        private string Combine(string relativePath)
        {
            var rel = (relativePath ?? string.Empty).Trim().Replace('/', Path.DirectorySeparatorChar);
            if (rel.Length == 0 || rel == ".") return _root;

            string full;
            try
            {
                if (Path.IsPathRooted(rel))
                    throw new ToolException("Mutlak yol kullanılamaz; çalışma alanı köküne göre göreli yol ver: " + relativePath);

                full = Path.GetFullPath(Path.Combine(_root, rel)).TrimEnd(Path.DirectorySeparatorChar);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                // Geçersiz karakter, "dosya.md:akış" (NTFS alternatif veri akışı) veya çok uzun yol:
                // ajana anlaşılır bir araç hatası dönsün, beklenmeyen hata olarak günlüğe düşmesin.
                throw new ToolException("Geçersiz dosya yolu: '" + relativePath + "' (" + ex.Message + ")", ex);
            }

            if (!IsUnder(full, new[] { _root }))
                throw new ToolException("Çalışma alanı dışına çıkılamaz: " + relativePath);
            return full;
        }

        private static bool IsUnder(string fullPath, IEnumerable<string> roots)
            => roots.Any(r => string.Equals(fullPath, r, StringComparison.OrdinalIgnoreCase)
                              || fullPath.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

        private static bool IsDenied(string fullPath)
        {
            var name = Path.GetFileName(fullPath);
            return DeniedFileNames.Contains(name, StringComparer.OrdinalIgnoreCase)
                   || name.StartsWith(".env.", StringComparison.OrdinalIgnoreCase)   // .env.local, .env.production ...
                   || name.EndsWith(".exe.config", StringComparison.OrdinalIgnoreCase)
                   || DeniedExtensions.Contains(Path.GetExtension(fullPath), StringComparer.OrdinalIgnoreCase);
        }

        private static void EnsureNotDenied(string fullPath)
        {
            if (IsDenied(fullPath))
                throw new ToolException("Bu dosya gizli bilgi içerebileceği için ajanlara kapalıdır: " + Path.GetFileName(fullPath));
        }
    }
}
