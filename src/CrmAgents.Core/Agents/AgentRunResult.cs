using System;
using System.Collections.Generic;

namespace CrmAgents.Core.Agents
{
    public enum AgentRunStatus
    {
        NotStarted,
        Completed,
        TurnLimitReached,
        Refused,
        Cancelled,
        Failed,
    }

    public sealed class AgentRunResult
    {
        public AgentRunResult(AgentDefinition agent)
        {
            Agent = agent;
        }

        public AgentDefinition Agent { get; }
        public AgentRunStatus Status { get; set; } = AgentRunStatus.NotStarted;

        /// <summary>Ajanın son mesajındaki metin (bitiş raporu).</summary>
        public string FinalReport { get; set; }

        public string ErrorMessage { get; set; }
        public int Turns { get; set; }
        public int ToolCalls { get; set; }
        public long InputTokens { get; set; }
        public long OutputTokens { get; set; }
        public long CacheReadTokens { get; set; }
        public long CacheWriteTokens { get; set; }
        public TimeSpan Duration { get; set; }
        public string LogFile { get; set; }

        /// <summary>Ajanın yazdığı dosyalar (köke göre).</summary>
        public List<string> WrittenFiles { get; } = new List<string>();

        public bool Succeeded => Status == AgentRunStatus.Completed;
    }
}
