using System;
using System.Collections.Generic;
using System.Linq;
using CrmAgents.Core.Access;
using CrmAgents.Core.Agents;

namespace CrmAgents.Core.Tools
{
    /// <summary>
    /// Tüm araçların kaydı. Her ajana yalnızca ajanlar.json'da listelenen VE erişim profilinin
    /// izin verdiği araçlar sunulur.
    /// </summary>
    public sealed class ToolRegistry
    {
        private readonly Dictionary<string, IAgentTool> _tools;

        public ToolRegistry(IEnumerable<IAgentTool> tools)
        {
            _tools = tools.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
        }

        public static ToolRegistry CreateDefault()
        {
            return new ToolRegistry(new IAgentTool[]
            {
                // Dosya sistemi (çalışma alanı ile sınırlı)
                new ListFilesTool(),
                new ReadFileTool(),
                new WriteFileTool(),

                // CRM metadata (salt okunur)
                new CrmListEntitiesTool(),
                new CrmGetEntityMetadataTool(),

                // CRM veri sorgulama (salt okunur)
                new CrmFetchXmlQueryTool(),
                new CrmListPluginStepsTool(),
                new CrmListProcessesTool(),
                new CrmListSolutionsTool(),
                new CrmGetSolutionComponentsTool(),

                // CRM çözüm yönetimi (yazma - DryRun ile korunur)
                new CrmCreateSolutionTool(),
                new CrmAddSolutionComponentTool(),

                // CRM çözüm dışa aktarma
                new CrmExportSolutionTool(),
            });
        }

        public IReadOnlyCollection<IAgentTool> All => _tools.Values;

        public bool Contains(string name) => _tools.ContainsKey(name);

        public List<IAgentTool> ResolveFor(AgentDefinition agent, AccessGuard guard, bool crmAvailable, AgentLogger log)
        {
            var result = new List<IAgentTool>();
            foreach (var name in agent.Tools.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!_tools.TryGetValue(name, out var tool))
                {
                    log.Warn("Bilinmeyen araç atlandı: " + name);
                    continue;
                }

                if (tool.Permission != ToolPermission.FileSystem && !crmAvailable)
                {
                    log.Info("CRM bağlantısı olmadığı için araç verilmedi: " + name);
                    continue;
                }

                if (!guard.HasPermission(tool.Permission))
                {
                    log.Warn("Erişim profili izin vermediği için araç verilmedi: " + name + " (gerekli yetki: " + tool.Permission + ")");
                    continue;
                }

                result.Add(tool);
            }
            return result;
        }
    }
}
