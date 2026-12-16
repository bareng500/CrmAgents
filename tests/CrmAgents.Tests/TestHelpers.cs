using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CrmAgents.Core.Access;
using CrmAgents.Core.Agents;
using CrmAgents.Core.Configuration;
using CrmAgents.Core.Tools;

namespace CrmAgents.Tests
{
    /// <summary>
    /// Her test için %TEMP% altında boş bir çalışma alanı (kökte CrmAgents.sln bulunan klasör).
    /// Dispose edildiğinde silinir.
    /// </summary>
    internal sealed class TempWorkspace : IDisposable
    {
        public TempWorkspace()
        {
            Root = Path.Combine(Path.GetTempPath(), "CrmAgentsTests", Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(Root);
            File.WriteAllText(Path.Combine(Root, RunnerSettings.SolutionFileName), string.Empty);
        }

        public string Root { get; }

        public string Full(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

        public string Write(string relative, string content = "")
        {
            var full = Full(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, content, new UTF8Encoding(false));
            return full;
        }

        public string Read(string relative) => File.ReadAllText(Full(relative), Encoding.UTF8);

        public bool Exists(string relative) => File.Exists(Full(relative));

        public RunnerSettings Settings(int maxParallel = 4) => new RunnerSettings
        {
            WorkspaceRoot = Root,
            Offline = true,
            MaxParallelAgents = maxParallel,
        };

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); }
            catch (IOException) { /* açık kalmış bir günlük dosyası testi düşürmesin */ }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static class TestAgents
    {
        /// <summary>Katalogdan yüklenmiş gibi varsayılanları uygulanmış bir ajan tanımı.</summary>
        public static AgentDefinition Create(
            string id = "test-ajan",
            IEnumerable<string> read = null,
            IEnumerable<string> write = null,
            int stage = 1,
            Action<CrmAccess> crm = null,
            params string[] tools)
        {
            var agent = new AgentDefinition
            {
                Id = id,
                Stage = stage,
                Tools = tools.ToList(),
                Access = new AccessProfile
                {
                    FileSystem = new FileSystemAccess
                    {
                        Read = (read ?? Enumerable.Empty<string>()).ToList(),
                        Write = (write ?? Enumerable.Empty<string>()).ToList(),
                    },
                },
            };
            crm?.Invoke(agent.Access.Crm);
            agent.ApplyDefaults(new AgentDefaults());
            return agent;
        }

        public static ToolArgs Args(string json)
            => new ToolArgs(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json));

        public static ToolArgs Args(object anonymous)
            => Args(JsonSerializer.Serialize(anonymous));
    }

    /// <summary>Araç testleri için gerçek AccessGuard + AgentLogger ile kurulmuş araç bağlamı.</summary>
    internal sealed class ToolTestContext : IDisposable
    {
        public ToolTestContext(TempWorkspace workspace, AgentDefinition agent)
        {
            Settings = workspace.Settings();
            Guard = new AccessGuard(agent, Settings);
            Log = new AgentLogger(agent, Settings, "test");
            Result = new AgentRunResult(agent);
            Context = new ToolContext(agent, Guard, crm: null, Settings, Log, Result);
        }

        public RunnerSettings Settings { get; }
        public AccessGuard Guard { get; }
        public AgentLogger Log { get; }
        public AgentRunResult Result { get; }
        public ToolContext Context { get; }

        public void Dispose() => Log.Dispose();
    }
}
