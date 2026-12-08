using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CrmAgents.Core.Access;
using CrmAgents.Core.Agents;
using CrmAgents.Core.Configuration;
using CrmAgents.Core.Crm;

namespace CrmAgents.Core.Tools
{
    /// <summary>
    /// Bir aracın çalışması için gereken yetki. Ajanın erişim profili bu yetkiyi vermiyorsa
    /// araç ajana hiç tanıtılmaz; çalışma anında da ayrıca kontrol edilir.
    /// </summary>
    public enum ToolPermission
    {
        FileSystem,
        CrmReadMetadata,
        CrmQueryData,
        CrmManageSolutions,
        CrmExportSolutions,
    }

    /// <summary>Claude'a sunulan bir araç (tool use).</summary>
    public interface IAgentTool
    {
        string Name { get; }
        string Description { get; }
        ToolSchema Schema { get; }
        ToolPermission Permission { get; }
        Task<string> ExecuteAsync(ToolContext context, ToolArgs args, CancellationToken cancellationToken);
    }

    /// <summary>Ajana hata olarak (is_error) döndürülecek, beklenen araç hataları.</summary>
    public sealed class ToolException : Exception
    {
        public ToolException(string message) : base(message) { }
        public ToolException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>Araç çalışırken erişebildiği her şey.</summary>
    public sealed class ToolContext
    {
        public ToolContext(AgentDefinition agent, AccessGuard guard, CrmGateway crm, RunnerSettings settings, AgentLogger log, AgentRunResult result)
        {
            Agent = agent;
            Guard = guard;
            Crm = crm;
            Settings = settings;
            Log = log;
            Result = result;
        }

        public AgentDefinition Agent { get; }
        public AccessGuard Guard { get; }
        public CrmGateway Crm { get; }
        public RunnerSettings Settings { get; }
        public AgentLogger Log { get; }
        public AgentRunResult Result { get; }

        public CrmGateway RequireCrm()
        {
            if (Crm == null)
                throw new ToolException("Bu ajan için CRM bağlantısı yok (çevrimdışı mod veya erişim profilinde 'crmBaglantisi' tanımlı değil). Talepteki bilgilerle devam et ve varsayımlarını raporla.");
            return Crm;
        }

        public void RecordWrite(string relativePath)
        {
            lock (Result.WrittenFiles)
            {
                if (!Result.WrittenFiles.Contains(relativePath, StringComparer.OrdinalIgnoreCase))
                    Result.WrittenFiles.Add(relativePath);
            }
        }
    }

    /// <summary>Araç girdi şeması (JSON Schema "properties" + "required").</summary>
    public sealed class ToolSchema
    {
        public Dictionary<string, object> Properties { get; } = new Dictionary<string, object>();
        public List<string> Required { get; } = new List<string>();

        public ToolSchema String(string name, string description, bool required = false)
            => Add(name, new { type = "string", description }, required);

        public ToolSchema Boolean(string name, string description, bool required = false)
            => Add(name, new { type = "boolean", description }, required);

        public ToolSchema Integer(string name, string description, bool required = false)
            => Add(name, new { type = "integer", description }, required);

        public ToolSchema Enum(string name, string description, string[] values, bool required = false)
            => Add(name, new { type = "string", description, @enum = values }, required);

        private ToolSchema Add(string name, object definition, bool required)
        {
            Properties[name] = definition;
            if (required) Required.Add(name);
            return this;
        }

        public Dictionary<string, JsonElement> PropertiesAsJson()
            => Properties.ToDictionary(p => p.Key, p => JsonSerializer.SerializeToElement(p.Value));
    }

    /// <summary>Claude'un gönderdiği tool_use girdisini güvenli biçimde okur.</summary>
    public sealed class ToolArgs
    {
        private readonly IReadOnlyDictionary<string, JsonElement> _input;

        public ToolArgs(IReadOnlyDictionary<string, JsonElement> input)
        {
            _input = input ?? new Dictionary<string, JsonElement>();
        }

        public string ToJson()
        {
            try { return JsonSerializer.Serialize(_input); }
            catch { return "{}"; }
        }

        public string GetString(string name, bool required = true)
        {
            if (_input.TryGetValue(name, out var el))
            {
                switch (el.ValueKind)
                {
                    case JsonValueKind.String: return el.GetString();
                    case JsonValueKind.Null: break;
                    default: return el.GetRawText();
                }
            }
            if (required) throw new ToolException("'" + name + "' parametresi zorunludur.");
            return null;
        }

        public bool GetBool(string name, bool defaultValue)
        {
            if (!_input.TryGetValue(name, out var el)) return defaultValue;
            switch (el.ValueKind)
            {
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.String when bool.TryParse(el.GetString(), out var b): return b;
                default: return defaultValue;
            }
        }

        public int GetInt(string name, int defaultValue, bool required = false)
        {
            if (_input.TryGetValue(name, out var el))
            {
                if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var i)) return i;
                if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s)) return s;
            }
            if (required) throw new ToolException("'" + name + "' parametresi zorunludur ve tam sayı olmalıdır.");
            return defaultValue;
        }

        public Guid? GetGuid(string name)
        {
            var s = GetString(name, required: false);
            if (string.IsNullOrWhiteSpace(s)) return null;
            if (Guid.TryParse(s.Trim('{', '}', ' '), out var g)) return g;
            throw new ToolException("'" + name + "' geçerli bir GUID değil: " + s);
        }
    }
}
