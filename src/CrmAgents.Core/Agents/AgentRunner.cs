using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using CrmAgents.Core.Access;
using CrmAgents.Core.Configuration;
using CrmAgents.Core.Crm;
using CrmAgents.Core.Tools;

namespace CrmAgents.Core.Agents
{
    /// <summary>
    /// Tek bir ajanı Claude Messages API (tool use) ile uçtan uca çalıştırır:
    /// istek → tool_use blokları → araçları çalıştır → tool_result → ... → end_turn.
    /// Her ajan kendi mesaj geçmişini, CRM bağlantısını ve erişim korumasını taşır; bu sayede
    /// birden fazla ajan aynı anda (paralel) güvenle çalışabilir.
    /// </summary>
    public sealed class AgentRunner : IAgentRunner
    {
        private const string ServerSideFallbackBeta = "server-side-fallback-2026-07-01";

        private readonly AnthropicClient _client;
        private readonly RunnerSettings _settings;
        private readonly ToolRegistry _registry;

        public AgentRunner(AnthropicClient client, RunnerSettings settings, ToolRegistry registry)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        public async Task<AgentRunResult> RunAsync(
            AgentDefinition agent,
            string systemPrompt,
            string taskMessage,
            string runId,
            CancellationToken cancellationToken)
        {
            var result = new AgentRunResult(agent);
            var stopwatch = Stopwatch.StartNew();

            using (var log = new AgentLogger(agent, _settings, runId))
            using (var crm = CrmGateway.Create(agent.Access, _settings, log))
            {
                result.LogFile = log.FilePath;
                try
                {
                    var guard = new AccessGuard(agent, _settings);
                    var tools = _registry.ResolveFor(agent, guard, crm != null, log);
                    var context = new ToolContext(agent, guard, crm, _settings, log, result);

                    log.Info("Başladı. Araçlar: " + string.Join(", ", tools.Select(t => t.Name)));
                    log.Section("Görev");
                    log.Detail("Görev mesajı", taskMessage);

                    await RunLoopAsync(agent, systemPrompt, taskMessage, tools, context, result, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    result.Status = AgentRunStatus.Cancelled;
                    log.Warn("İptal edildi.");
                }
                catch (AnthropicRateLimitException ex)
                {
                    Fail(result, log, "Claude API hız sınırı aşıldı (SDK yeniden denemeleri tükendi): " + ex.Message);
                }
                catch (AnthropicUnauthorizedException ex)
                {
                    Fail(result, log, "Claude API kimlik doğrulaması başarısız. 'ant auth login' çalıştırın veya ANTHROPIC_API_KEY ortam değişkenini ayarlayın. " + ex.Message);
                }
                catch (AnthropicBadRequestException ex)
                {
                    Fail(result, log, "Claude API isteği geçersiz: " + ex.Message);
                }
                catch (AnthropicApiException ex)
                {
                    Fail(result, log, "Claude API hatası: " + ex.Message);
                }
                catch (Exception ex)
                {
                    Fail(result, log, ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    stopwatch.Stop();
                    result.Duration = stopwatch.Elapsed;
                    log.Info(string.Format(
                        "Bitti: {0} | tur: {1} | araç çağrısı: {2} | token (girdi/çıktı/önbellek okuma): {3}/{4}/{5} | süre: {6}",
                        result.Status, result.Turns, result.ToolCalls,
                        result.InputTokens, result.OutputTokens, result.CacheReadTokens,
                        Orchestration.RunSummaryWriter.FormatDuration(result.Duration)));
                }
            }

            return result;
        }

        private async Task RunLoopAsync(
            AgentDefinition agent,
            string systemPrompt,
            string taskMessage,
            List<IAgentTool> tools,
            ToolContext context,
            AgentRunResult result,
            CancellationToken cancellationToken)
        {
            var log = context.Log;
            var toolsByName = tools.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);

            // Araç tanımları ve sistem promptu ajan boyunca sabittir: önbellek (prompt caching) önekini korur.
            var toolDefinitions = new List<BetaToolUnion>();
            foreach (var tool in tools)
            {
                toolDefinitions.Add(new BetaTool
                {
                    Name = tool.Name,
                    Description = tool.Description,
                    InputSchema = new()
                    {
                        Properties = tool.Schema.PropertiesAsJson(),
                        Required = tool.Schema.Required.ToList(),
                    },
                });
            }

            var messages = new List<BetaMessageParam>
            {
                new BetaUserMessageParam { Content = taskMessage },
            };

            for (var turn = 1; ; turn++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (turn > agent.MaxTurns)
                {
                    result.Status = AgentRunStatus.TurnLimitReached;
                    log.Warn("En fazla tur sayısına (" + agent.MaxTurns + ") ulaşıldı; ajan durduruldu.");
                    return;
                }

                var parameters = BuildRequest(agent, systemPrompt, messages, toolDefinitions);
                BetaMessage response = await _client.Beta.Messages.Create(parameters, cancellationToken).ConfigureAwait(false);

                result.Turns = turn;
                AccumulateUsage(result, response);

                // Yanıt içeriğini bir sonraki istekte AYNEN geri göndermek için param bloklarına çevir.
                // (thinking imzaları ve fallback sınır blokları korunmalıdır.)
                var assistantContent = new List<BetaContentBlockParam>();
                var toolUses = new List<BetaToolUseBlock>();
                var text = new StringBuilder();

                foreach (var block in response.Content)
                {
                    if (block.TryPickText(out var textBlock))
                    {
                        assistantContent.Add(new BetaTextBlockParam { Text = textBlock.Text });
                        text.AppendLine(textBlock.Text);
                    }
                    else if (block.TryPickThinking(out var thinking))
                    {
                        assistantContent.Add(new BetaThinkingBlockParam
                        {
                            Thinking = thinking.Thinking,
                            Signature = thinking.Signature,
                        });
                    }
                    else if (block.TryPickRedactedThinking(out var redacted))
                    {
                        assistantContent.Add(new BetaRedactedThinkingBlockParam { Data = redacted.Data });
                    }
                    else if (block.TryPickFallback(out var fallback))
                    {
                        // Sunucu tarafı yedek model devreye girdi: sınır bloğu yerinde kalmalı.
                        assistantContent.Add(new BetaFallbackBlockParam
                        {
                            From = new BetaFallbackInfoParam { Model = fallback.From.Model },
                            To = new BetaFallbackInfoParam { Model = fallback.To.Model },
                            // Sunucu bu alanı yok sayar; yanıttaki değer olduğu gibi geri gönderilir.
                            Trigger = fallback.Trigger == null
                                ? (JsonElement?)null
                                : JsonSerializer.SerializeToElement(fallback.Trigger),
                        });
                        log.Warn("İstek güvenlik sınıflandırıcısı tarafından reddedildi; yedek model devraldı.");
                    }
                    else if (block.TryPickToolUse(out var toolUse))
                    {
                        assistantContent.Add(new BetaToolUseBlockParam
                        {
                            ID = toolUse.ID,
                            Name = toolUse.Name,
                            Input = toolUse.Input,
                        });
                        toolUses.Add(toolUse);
                    }
                }

                if (text.Length > 0)
                {
                    log.Section("Tur " + turn + " - model mesajı");
                    log.Detail("Metin", text.ToString());
                }

                var stopReason = response.StopReason;

                if (stopReason == "refusal")
                {
                    result.Status = AgentRunStatus.Refused;
                    result.ErrorMessage = "Model isteği reddetti" + (response.StopDetails != null ? ": " + response.StopDetails.Explanation : ".");
                    log.Error(result.ErrorMessage);
                    return;
                }

                if (toolUses.Count == 0)
                {
                    if (stopReason == "max_tokens")
                    {
                        // Metin yarıda kesildi: geçmişe ekle ve devam etmesini iste.
                        messages.Add(new BetaAssistantMessageParam { Content = assistantContent });
                        messages.Add(new BetaUserMessageParam
                        {
                            Content = "Yanıtın çıktı sınırında kesildi. Kaldığın yerden devam et; uzun dosyaları write_file ile parça parça (append=true) yaz.",
                        });
                        log.Warn("Yanıt max_tokens sınırında kesildi; devam isteniyor.");
                        continue;
                    }

                    result.Status = AgentRunStatus.Completed;
                    result.FinalReport = text.ToString().Trim();
                    return;
                }

                messages.Add(new BetaAssistantMessageParam { Content = assistantContent });

                // Her tool_use için tam olarak bir tool_result; hepsi TEK bir user mesajında döner.
                var toolResults = new List<BetaContentBlockParam>();
                var truncated = stopReason == "max_tokens";

                foreach (var toolUse in toolUses)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    result.ToolCalls++;

                    if (truncated)
                    {
                        toolResults.Add(ErrorResult(toolUse.ID,
                            "Araç çağrısı çıktı sınırında kesildi ve çalıştırılmadı. İçeriği daha küçük parçalara bölerek tekrar çağır (write_file için append=true kullan)."));
                        continue;
                    }

                    toolResults.Add(await ExecuteToolAsync(toolsByName, toolUse, context, cancellationToken).ConfigureAwait(false));
                }

                messages.Add(new BetaUserMessageParam { Content = toolResults });
            }
        }

        private static MessageCreateParams BuildRequest(
            AgentDefinition agent,
            string systemPrompt,
            List<BetaMessageParam> messages,
            List<BetaToolUnion> tools)
        {
            var parameters = new MessageCreateParams
            {
                Model = agent.Model,
                MaxTokens = agent.MaxTokens ?? 16000,
                System = new List<BetaTextBlockParam> { new BetaTextBlockParam { Text = systemPrompt } },
                Messages = messages.ToList(),
                Tools = tools,
                // Claude Opus 5.5'te düşünme (adaptive thinking) her zaman açıktır; derinliği efor belirler.
                OutputConfig = new BetaOutputConfig { Effort = MapEffort(agent.Effort) },
                // Otomatik prompt önbellekleme: araçlar + sistem promptu + büyüyen geçmiş her turda yeniden kullanılır.
                CacheControl = new BetaCacheControlEphemeral(),
            };

            if (agent.RefusalFallback == true)
            {
                // Güvenlik sınıflandırıcısı bir isteği reddederse sunucu, kategoriye uygun yedek modelle yeniden dener.
                parameters = parameters with
                {
                    Betas = [ServerSideFallbackBeta],
                    Fallbacks = new Default(),
                };
            }

            return parameters;
        }

        private static async Task<BetaContentBlockParam> ExecuteToolAsync(
            Dictionary<string, IAgentTool> toolsByName,
            BetaToolUseBlock toolUse,
            ToolContext context,
            CancellationToken cancellationToken)
        {
            var log = context.Log;
            var args = new ToolArgs(toolUse.Input);

            if (!toolsByName.TryGetValue(toolUse.Name, out var tool))
            {
                log.Warn("Model tanımsız bir araç çağırdı: " + toolUse.Name);
                return ErrorResult(toolUse.ID, "'" + toolUse.Name + "' adlı bir araç yok veya bu ajana verilmedi.");
            }

            log.Info("→ " + tool.Name + " " + AgentLogger.Truncate(args.ToJson(), 160));
            log.Detail("Araç girdisi: " + tool.Name, args.ToJson());

            try
            {
                context.Guard.Demand(tool.Permission);
                var output = await tool.ExecuteAsync(context, args, cancellationToken).ConfigureAwait(false);
                log.Detail("Araç çıktısı: " + tool.Name, output);
                return new BetaToolResultBlockParam { ToolUseID = toolUse.ID, Content = output ?? string.Empty };
            }
            catch (ToolException ex)
            {
                log.Warn(tool.Name + " hata döndürdü: " + ex.Message);
                return ErrorResult(toolUse.ID, ex.Message);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                log.Error(tool.Name + " beklenmeyen hata: " + ex);
                return ErrorResult(toolUse.ID, "Araç beklenmeyen bir hata verdi: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static BetaContentBlockParam ErrorResult(string toolUseId, string message)
            => new BetaToolResultBlockParam { ToolUseID = toolUseId, Content = message, IsError = true };

        private static Effort MapEffort(string value)
        {
            switch ((value ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "low": return Effort.Low;
                case "medium": return Effort.Medium;
                case "max": return Effort.Max;
                default: return Effort.High;
            }
        }

        private static void AccumulateUsage(AgentRunResult result, BetaMessage response)
        {
            var usage = response.Usage;
            if (usage == null) return;
            result.InputTokens += N(usage.InputTokens);
            result.OutputTokens += N(usage.OutputTokens);
            result.CacheReadTokens += N(usage.CacheReadInputTokens);
            result.CacheWriteTokens += N(usage.CacheCreationInputTokens);
        }

        private static long N(long? value) => value ?? 0;

        private static void Fail(AgentRunResult result, AgentLogger log, string message)
        {
            result.Status = AgentRunStatus.Failed;
            result.ErrorMessage = message;
            log.Error(message);
        }
    }
}
