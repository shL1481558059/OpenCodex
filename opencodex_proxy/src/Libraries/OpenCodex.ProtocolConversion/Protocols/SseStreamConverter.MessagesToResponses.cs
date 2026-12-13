using System.Text;
using System.Text.Json;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Streaming;

namespace OpenCodex.ProtocolConversion;

public static partial class SseStreamConverter
{
    /// <summary>兼容行入口保留原缺省参数；来源解析后共用唯一 Messages→Responses Frames 内核。</summary>
    public static async IAsyncEnumerable<string> MessagesToResponsesEvents(
        IAsyncEnumerable<string> upstreamLines,
        string? model,
        ConvertedStreamResult result,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var line in MessagesToResponsesEvents(
            upstreamLines,
            model,
            result,
            SkipToolNames: null,
            SkipResponseCreated: false,
            InitialSequenceNumber: 0,
            InitialOutputIndex: 0,
            cancellationToken))
        {
            yield return line;
        }
    }

    public static async IAsyncEnumerable<string> MessagesToResponsesEvents(
        IAsyncEnumerable<string> upstreamLines,
        string? model,
        ConvertedStreamResult result,
        IReadOnlySet<string>? SkipToolNames,
        bool SkipResponseCreated,
        int InitialSequenceNumber,
        int InitialOutputIndex,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var line in MessagesToResponsesEvents(ParseEvents(upstreamLines, cancellationToken), model, result, SkipToolNames, SkipResponseCreated, InitialSequenceNumber, InitialOutputIndex, cancellationToken)) yield return line;
    }

    internal static async IAsyncEnumerable<string> MessagesToResponsesEvents(
        IAsyncEnumerable<SseEvent> upstreamEvents,
        string? model,
        ConvertedStreamResult result,
        IReadOnlySet<string>? SkipToolNames,
        bool SkipResponseCreated,
        int InitialSequenceNumber,
        int InitialOutputIndex,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var frame in MessagesToResponsesFrames(upstreamEvents, model, result, SkipToolNames, SkipResponseCreated, InitialSequenceNumber, InitialOutputIndex, cancellationToken)) yield return frame.WireText;
    }

    /// <summary>
    /// 类型 block 状态持有来源元数据/缓冲，Responses 出站复用 emitter 的序号与索引。
    /// 来源重复 start、thinking/MCP 和完成规则保持，不同来源行为不机械统一。
    /// </summary>
    internal static async IAsyncEnumerable<SseFrame> MessagesToResponsesFrames(
        IAsyncEnumerable<SseEvent> upstreamEvents,
        string? model,
        ConvertedStreamResult result,
        IReadOnlySet<string>? SkipToolNames,
        bool SkipResponseCreated,
        int InitialSequenceNumber,
        int InitialOutputIndex,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var responseId = $"resp_{Guid.NewGuid():N}";
        var messageItemId = $"msg_{Guid.NewGuid():N}";
        var createdAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var responseModel = model;
        var textParts = result.CreateTextParts();
        var reasoningParts = result.CreateTextParts();
        var blockStates = new SortedDictionary<int, CanonicalStreamBlockState>();
        var inputPartsOrder = new List<(int Index, CanonicalStreamBlockState State)>();
        var stopReason = "stop";
        var usage = new Dictionary<string, object?>(StringComparer.Ordinal);
        var reasoningItemId = $"rs_{Guid.NewGuid():N}";
        var emitter = new ResponsesOutboundEmitter(InitialSequenceNumber, InitialOutputIndex);
        var toolCallMappings = result.ToolCallMappings;
        var upstreamResponseAccumulator = result.SharedCapture?.Accumulator as MessagesStreamResponseAccumulator ?? new MessagesStreamResponseAccumulator(
            new StreamCaptureBudget(int.MaxValue, int.MaxValue));

        ToolStreamState EnsureToolState(CanonicalStreamBlockState blockState)
        {
            var state = blockState.ResponsesState ??= new ToolStreamState();
            state.OutputIndex ??= emitter.AllocateOutputIndex();
            state.ItemId ??= $"fc_{Guid.NewGuid():N}";
            return state;
        }

        // 提前启动上游HTTP请求，避免延迟
        await using var enumerator = upstreamEvents.GetAsyncEnumerator(cancellationToken);

        if (!SkipResponseCreated)
        {
            yield return emitter.Emit(
                "response.created",
                new Dictionary<string, object?>
                {
                    ["response"] = new Dictionary<string, object?>
                    {
                        ["id"] = responseId,
                        ["object"] = "response",
                        ["created_at"] = createdAt,
                        ["status"] = "in_progress",
                        ["model"] = responseModel,
                        ["output"] = new List<object?>()
                    }
                });
            yield return emitter.Emit(
                "response.in_progress",
                new Dictionary<string, object?>
                {
                    ["response"] = new Dictionary<string, object?>
                    {
                        ["id"] = responseId,
                        ["object"] = "response",
                        ["created_at"] = createdAt,
                        ["status"] = "in_progress",
                        ["model"] = responseModel,
                        ["output"] = new List<object?>()
                    }
                });
        }

        while (await enumerator.MoveNextAsync())
        {
            var sseEvent = enumerator.Current;
            if(result.SharedCapture is null) upstreamResponseAccumulator.Accept(sseEvent);
            if (!TryAsObject(sseEvent.Data, out var payload))
            {
                continue;
            }

            var eventType = StringValue(payload, "type", sseEvent.EventName);
            if (eventType == "error")
            {
                var downstreamFailedResponse = new Dictionary<string, object?>
                {
                    ["id"] = responseId,
                    ["object"] = "response",
                    ["created_at"] = createdAt,
                    ["status"] = "failed",
                    ["model"] = responseModel,
                    ["error"] = GetValue(payload, "error") ?? new Dictionary<string, object?>(payload, StringComparer.Ordinal),
                    ["output"] = new List<object?>()
                };
                result.UpstreamResponse = upstreamResponseAccumulator.BuildResponse() ?? payload;
                result.UpstreamCompleted = upstreamResponseAccumulator.IsComplete;
                yield return emitter.Emit("response.failed", new Dictionary<string, object?>
                {
                    ["response"] = downstreamFailedResponse
                });
                yield break;
            }

            if (eventType == "message_start")
            {
                if (TryAsObject(GetValue(payload, "message"), out var message))
                {
                    responseModel = model ?? StringValue(message, "model", responseModel);
                    if (TryAsObject(GetValue(message, "usage"), out var messageUsage))
                    {
                        usage = messageUsage;
                    }
                }

                continue;
            }

            if (eventType == "content_block_start")
            {
                var index = ToInt(GetValue(payload, "index"));
                if (TryAsObject(GetValue(payload, "content_block"), out var block))
                {
                    var blockType = StringValue(block, "type", string.Empty);
                    var sourceBlock = new Dictionary<string, object?>(block, StringComparer.Ordinal);
                    if (!blockStates.TryGetValue(index, out var blockState))
                    {
                        blockState = new CanonicalStreamBlockState(sourceBlock);
                        blockStates[index] = blockState;
                    }
                    else blockState.Block = sourceBlock;

                    if (blockType == "text")
                    {
                        var initialText = StringValue(block, "text", string.Empty);
                        if (initialText.Length > 0)
                        {
                            textParts.Add(initialText,result.SharedCapture?.BorrowText(block,"text"));
                        }
                    }
                    else if (blockType == "thinking")
                    {
                        var initialThinking = StringValue(block, "thinking", string.Empty);
                        if (initialThinking.Length > 0)
                        {
                            foreach (var emitted in emitter.EnsureReasoningStarted(reasoningItemId))
                            {
                                yield return emitted;
                            }

                            reasoningParts.Add(initialThinking,result.SharedCapture?.BorrowText(block,"thinking"));
                            yield return emitter.Emit(
                                "response.reasoning_summary_text.delta",
                                new Dictionary<string, object?>
                                {
                                    ["item_id"] = reasoningItemId,
                                    ["output_index"] = emitter.ReasoningOutputIndex,
                                    ["summary_index"] = 0,
                                    ["delta"] = initialThinking
                                });
                        }
                    }
                    else if (blockType == "redacted_thinking")
                    {
                        // Track redacted_thinking blocks for encoding; they appear in
                        // multi-turn history and must be preserved with their signature.
                    }

                    else if (blockType == "tool_use")
                    {
                        var toolName = StringValue(block, "name", string.Empty);
                        if (SkipToolNames?.Contains(toolName) is true)
                        {
                            continue;
                        }

                        var state = EnsureToolState(blockState);
                        var shape = ProtocolConverter.ResolveResponsesToolCallShape(toolName, toolCallMappings);
                        state.CallKind = shape.Kind;
                        state.ArgumentField = shape.ArgumentField;
                        state.ApplyPatchDecoder ??= state.CallKind == ResponsesToolCallKind.CustomTool
                            ? new ApplyPatchJsonDeltaDecoder()
                            : null;
                        state.DecodedInputBuilder ??= state.CallKind == ResponsesToolCallKind.CustomTool
                            ? result.CreateArguments()
                            : null;
                        if (!state.ItemAdded)
                        {
                            state.ItemAdded = true;
                            yield return emitter.Emit(
                                "response.output_item.added",
                                new Dictionary<string, object?>
                                {
                                    ["output_index"] = state.OutputIndex,
                                    ["item"] = ProtocolConverter.ResponsesToolCallStartedItem(
                                        GetValue(block, "id"),
                                        toolName,
                                        state.ItemId ?? $"fc_{Guid.NewGuid():N}",
                                        toolCallMappings)
                                });
                        }
                    }
                    else if (blockType == "mcp_tool_use")
                    {
                        var state = EnsureToolState(blockState);
                        state.ItemAdded = true;
                        yield return emitter.Emit(
                            "response.output_item.added",
                            new Dictionary<string, object?>
                            {
                                ["output_index"] = state.OutputIndex,
                                ["item"] = new Dictionary<string, object?>
                                {
                                    ["id"] = GetValue(block, "id") ?? state.ItemId,
                                    ["type"] = "mcp_call",
                                    ["status"] = "in_progress",
                                    ["name"] = GetValue(block, "name"),
                                    ["server_label"] = GetValue(block, "server_name"),
                                    ["arguments"] = JsonSerializer.Serialize(GetValue(block, "input") ?? new Dictionary<string, object?>(), JsonOptions)
                                }
                            });
                    }
                }

                continue;
            }

            if (eventType == "content_block_delta")
            {
                var index = ToInt(GetValue(payload, "index"));
                if (!TryAsObject(GetValue(payload, "delta"), out var delta))
                {
                    continue;
                }

                if (!blockStates.TryGetValue(index, out var blockState))
                {
                    blockState = new CanonicalStreamBlockState(new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["type"] = "text",
                        ["text"] = string.Empty
                    });
                    blockStates[index] = blockState;
                }
                var block = blockState.Block;

                var deltaType = StringValue(delta, "type", string.Empty);
                var blockType = StringValue(block, "type", string.Empty);
                if (deltaType == "thinking_delta"
                    || (blockType == "thinking" && deltaType == "text_delta"))
                {
                    var thinking = StringValue(delta, "thinking", string.Empty);
                    if (thinking.Length == 0)
                    {
                        thinking = StringValue(delta, "text", string.Empty);
                    }

                    if (thinking.Length == 0)
                    {
                        continue;
                    }

                    foreach (var line in emitter.EnsureReasoningStarted(reasoningItemId))
                    {
                        yield return line;
                    }

                    reasoningParts.Add(thinking,result.SharedCapture?.BorrowText(
                        delta, deltaType == "thinking_delta" ? "thinking" : "text"));
                    yield return emitter.Emit(
                        "response.reasoning_summary_text.delta",
                        new Dictionary<string, object?>
                        {
                            ["item_id"] = reasoningItemId,
                            ["output_index"] = emitter.ReasoningOutputIndex,
                            ["summary_index"] = 0,
                            ["delta"] = thinking
                        });
                }
                else if (deltaType == "text_delta")
                {
                    var text = StringValue(delta, "text", string.Empty);
                    if (text.Length == 0)
                    {
                        continue;
                    }

                    foreach (var line in emitter.EnsureMessageStarted(messageItemId, includeAnnotations: false))
                    {
                        yield return line;
                    }

                    textParts.Add(text,result.SharedCapture?.BorrowText(delta,"text"));
                    yield return emitter.Emit(
                        "response.output_text.delta",
                        new Dictionary<string, object?>
                        {
                            ["item_id"] = messageItemId,
                            ["output_index"] = emitter.MessageOutputIndex,
                            ["content_index"] = 0,
                            ["delta"] = text
                        });
                }
                else if (deltaType == "input_json_delta")
                {
                    if (blockState.InputJsonParts is null)
                    {
                        blockState.InputJsonParts = result.CreateTextParts();
                        inputPartsOrder.Add((index, blockState));
                    }
                    var parts = blockState.InputJsonParts;

                    var partialJson = StringValue(delta, "partial_json", string.Empty);
                    parts.Add(partialJson,result.SharedCapture?.BorrowText(delta,"partial_json"));

                    if (blockType == "mcp_tool_use")
                    {
                        continue;
                    }

                    // Stream the delta as a function_call_arguments.delta event.
                    if (partialJson.Length > 0)
                    {
                        if (SkipToolNames?.Contains(StringValue(block, "name", string.Empty)) is true)
                        {
                            continue;
                        }

                        if (ProtocolConverter.UsesCustomInputEnvelope(GetValue(block, "name"), toolCallMappings))
                        {
                            // Validate the complete JSON envelope before exposing executable custom input.
                            continue;
                        }

                        var state = EnsureToolState(blockState);
                        if (state.CallKind == ResponsesToolCallKind.CustomTool)
                        {
                            var decodedDelta = state.ApplyPatchDecoder?.Append(partialJson) ?? string.Empty;
                            if (decodedDelta.Length == 0)
                            {
                                continue;
                            }

                            state.DecodedInputBuilder?.Append(decodedDelta);
                            yield return emitter.Emit(
                                "response.custom_tool_call_input.delta",
                                new Dictionary<string, object?>
                                {
                                    ["item_id"] = state.ItemId,
                                    ["output_index"] = state.OutputIndex,
                                    ["delta"] = decodedDelta
                                });
                            continue;
                        }

                        if (state.CallKind == ResponsesToolCallKind.NativeTool
                            && ProtocolConverter.IsWebSearchName(StringValue(block, "name", string.Empty)))
                        {
                            // web_search uses its own lifecycle events outside argument deltas.
                            continue;
                        }

                        var deltaEvent = state.ArgumentField == "input"
                            ? "response.custom_tool_call_input.delta"
                            : "response.function_call_arguments.delta";
                        yield return emitter.Emit(
                            deltaEvent,
                            new Dictionary<string, object?>
                            {
                                ["item_id"] = state.ItemId,
                                ["output_index"] = state.OutputIndex,
                                ["delta"] = partialJson
                            });
                    }
                }

                continue;
            }

            if (eventType == "message_delta")
            {
                if (TryAsObject(GetValue(payload, "delta"), out var delta))
                {
                    var reason = StringValue(delta, "stop_reason", string.Empty);
                    if (reason.Length > 0)
                    {
                        stopReason = reason;
                    }
                }

                if (TryAsObject(GetValue(payload, "usage"), out var deltaUsage))
                {
                    foreach (var (key, value) in deltaUsage)
                    {
                        usage[key] = value;
                    }
                }

                continue;
            }

            if (eventType == "message_stop")
            {
                break;
            }
        }

        result.UpstreamCompleted = upstreamResponseAccumulator.IsComplete;
        if (!result.UpstreamCompleted)
        {
            throw new UpstreamException("upstream stream ended before its terminal event");
        }

        var decodedCustomInputs = new Dictionary<int, string>();
        foreach (var (index, blockState) in blockStates)
        {
            var block = blockState.Block;
            var name = StringValue(block, "name", string.Empty);
            if (StringValue(block, "type", string.Empty) != "tool_use"
                || SkipToolNames?.Contains(name) is true
                || !ProtocolConverter.UsesCustomInputEnvelope(name, toolCallMappings))
            {
                continue;
            }

            if (!result.UpstreamCompleted || stopReason is not ("tool_use" or "end_turn" or "stop_sequence"))
            {
                throw new UpstreamException("The upstream stream ended without completing the custom tool arguments.");
            }

            var arguments = blockState.InputJsonParts is { } fragments
                ? fragments.ToString()
                : GetValue(block, "input");
            decodedCustomInputs[index] = ProtocolConverter.DecodeCustomToolArguments(arguments);
        }

        result.UpstreamResponse = upstreamResponseAccumulator.BuildResponse();

        foreach (var (index, blockState) in inputPartsOrder)
        {
            if (decodedCustomInputs.ContainsKey(index))
            {
                continue;
            }

            var block = blockState.Block;
            var parts = blockState.InputJsonParts!;

            if (blockState.ResponsesState is { CallKind: ResponsesToolCallKind.CustomTool } state)
            {
                block["input"] = new Dictionary<string, object?>
                {
                    ["patch"] = state.DecodedInputBuilder?.ToString() ?? string.Empty
                };
            }
            else
            {
                block["input"] = ParseJsonObject(parts.ToString());
            }
        }

        var output = new List<object?>();
        var combinedReasoning = reasoningParts.ToString();
        var combinedText = textParts.ToString();
        if (result.TextFormat is { Type: "json_schema" } && combinedText.Length > 0)
        {
            combinedText = WrapTextForJsonSchema(combinedText, result.TextFormat);
        }
        if (combinedReasoning.Length > 0)
        {
            var reasoningItem = new Dictionary<string, object?>
            {
                ["id"] = reasoningItemId,
                ["type"] = "reasoning",
                ["status"] = "completed",
                ["summary"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "summary_text",
                        ["text"] = combinedReasoning
                    }
                }
            };
            var encryptedThinking = BuildThinkingEncryptedContent(
                (List<object?>)result.UpstreamResponse!["content"]!);
            if (!string.IsNullOrEmpty(encryptedThinking))
            {
                reasoningItem["encrypted_content"] = encryptedThinking;
            }
            output.Add(reasoningItem);
            yield return emitter.Emit(
                "response.reasoning_summary_text.done",
                new Dictionary<string, object?>
                {
                    ["item_id"] = reasoningItemId,
                    ["output_index"] = emitter.ReasoningOutputIndex,
                    ["summary_index"] = 0,
                    ["text"] = combinedReasoning
                });
            yield return emitter.Emit(
                "response.reasoning_summary_part.done",
                new Dictionary<string, object?>
                {
                    ["item_id"] = reasoningItemId,
                    ["output_index"] = emitter.ReasoningOutputIndex,
                    ["summary_index"] = 0,
                    ["part"] = new Dictionary<string, object?>
                    {
                        ["type"] = "summary_text",
                        ["text"] = combinedReasoning
                    }
                });
            yield return emitter.Emit(
                "response.output_item.done",
                new Dictionary<string, object?>
                {
                    ["output_index"] = emitter.ReasoningOutputIndex,
                    ["item"] = reasoningItem
                });
        }

        if (combinedText.Length > 0)
        {
            foreach (var line in emitter.EnsureMessageStarted(messageItemId, includeAnnotations: false))
            {
                yield return line;
            }

            var outputText = new Dictionary<string, object?>
            {
                ["type"] = "output_text",
                ["text"] = combinedText
            };
            var messageItem = new Dictionary<string, object?>
            {
                ["id"] = messageItemId,
                ["type"] = "message",
                ["status"] = "completed",
                ["role"] = "assistant",
                ["content"] = new List<object?> { outputText }
            };
            output.Add(messageItem);
            yield return emitter.Emit(
                "response.output_text.done",
                new Dictionary<string, object?>
                {
                    ["item_id"] = messageItemId,
                    ["output_index"] = emitter.MessageOutputIndex,
                    ["content_index"] = 0,
                    ["text"] = combinedText
                });
            yield return emitter.Emit(
                "response.content_part.done",
                new Dictionary<string, object?>
                {
                    ["item_id"] = messageItemId,
                    ["output_index"] = emitter.MessageOutputIndex,
                    ["content_index"] = 0,
                    ["part"] = outputText
                });
            yield return emitter.Emit(
                "response.output_item.done",
                new Dictionary<string, object?>
                {
                    ["output_index"] = emitter.MessageOutputIndex,
                    ["item"] = messageItem
                });
        }

        // Finalize tool_use items: emit done events and build output items.
        foreach (var (index, blockState) in blockStates)
        {
            var block = blockState.Block;
            if (StringValue(block, "type", string.Empty) != "tool_use")
            {
                continue;
            }

            var callId = GetValue(block, "id") ?? $"call_{Guid.NewGuid():N}";
            var name = GetValue(block, "name");
            var toolName = name?.ToString() ?? string.Empty;
            if (SkipToolNames?.Contains(toolName) is true)
            {
                continue;
            }

            var state = blockState.ResponsesState ?? EnsureToolState(blockState);
            var itemId = state.ItemId ?? $"fc_{Guid.NewGuid():N}";
            var outputIndex = state.OutputIndex ?? emitter.AllocateOutputIndex();
            var hasCustomEnvelope = decodedCustomInputs.TryGetValue(index, out var customInput);
            var arguments = hasCustomEnvelope
                ? customInput
                : JsonSerializer.Serialize(GetValue(block, "input") ?? new Dictionary<string, object?>(), JsonOptions);
            var functionItem = ProtocolConverter.ResponsesToolCallItemFromToolCall(
                callId,
                name,
                arguments,
                itemId: itemId,
                mappings: toolCallMappings);
            if (functionItem.TryGetValue("type", out var functionItemType)
                && string.Equals(functionItemType?.ToString(), "function_call", StringComparison.Ordinal))
            {
                yield return emitter.Emit(
                    "response.function_call_arguments.done",
                    new Dictionary<string, object?>
                    {
                        ["item_id"] = itemId,
                        ["output_index"] = outputIndex,
                        ["arguments"] = functionItem.TryGetValue("arguments", out var itemArguments)
                            ? itemArguments
                            : arguments
                    });
            }
            else if (functionItem.TryGetValue("type", out functionItemType)
                && string.Equals(functionItemType?.ToString(), "custom_tool_call", StringComparison.Ordinal))
            {
                if (hasCustomEnvelope)
                {
                    yield return emitter.Emit(
                        "response.custom_tool_call_input.delta",
                        new Dictionary<string, object?>
                        {
                            ["item_id"] = itemId,
                            ["output_index"] = outputIndex,
                            ["delta"] = customInput
                        });
                }

                yield return emitter.Emit(
                    "response.custom_tool_call_input.done",
                    new Dictionary<string, object?>
                    {
                        ["item_id"] = itemId,
                        ["output_index"] = outputIndex,
                        ["input"] = functionItem.TryGetValue("input", out var itemInput)
                            ? itemInput
                            : state.DecodedInputBuilder?.ToString() ?? string.Empty
                    });
            }
            else if (state.CallKind == ResponsesToolCallKind.NativeTool
                && !ProtocolConverter.IsWebSearchName(toolName))
            {
                var doneEvent = state.ArgumentField == "input"
                    ? "response.custom_tool_call_input.done"
                    : "response.function_call_arguments.done";
                yield return emitter.Emit(
                    doneEvent,
                    new Dictionary<string, object?>
                    {
                        ["item_id"] = itemId,
                        ["output_index"] = outputIndex,
                        [state.ArgumentField] = string.Equals(functionItemType?.ToString(), "tool_search_call", StringComparison.Ordinal)
                            ? (functionItem.TryGetValue("arguments", out var nativeArgs) ? nativeArgs : arguments)
                            : (functionItem.TryGetValue(state.ArgumentField, out var itemValue)
                                ? itemValue
                                : arguments)
                    });
            }
            yield return emitter.Emit(
                "response.output_item.done",
                new Dictionary<string, object?>
                {
                    ["output_index"] = outputIndex,
                    ["item"] = functionItem
                });
            output.Add(functionItem);
        }

        foreach (var (index, blockState) in blockStates)
        {
            var block = blockState.Block;
            if (StringValue(block, "type", string.Empty) != "mcp_tool_use")
            {
                continue;
            }

            var callId = GetValue(block, "id") ?? $"mcp_{Guid.NewGuid():N}";
            var state = blockState.ResponsesState ?? EnsureToolState(blockState);
            var outputIndex = state.OutputIndex ?? emitter.AllocateOutputIndex();
            var resultBlock = blockStates.Values.Select(entry => entry.Block).FirstOrDefault(candidate =>
                StringValue(candidate, "type", string.Empty) == "mcp_tool_result"
                && Equals(GetValue(candidate, "tool_use_id"), callId));
            var mcpCall = new Dictionary<string, object?>
            {
                ["id"] = callId,
                ["type"] = "mcp_call",
                ["status"] = "completed",
                ["name"] = GetValue(block, "name"),
                ["server_label"] = GetValue(block, "server_name") ?? string.Empty,
                ["arguments"] = JsonSerializer.Serialize(GetValue(block, "input") ?? new Dictionary<string, object?>(), JsonOptions)
            };
            if (resultBlock is not null)
            {
                var resultContent = GetValue(resultBlock, "content");
                var resultText = TryAsList(resultContent, out var resultParts)
                    ? string.Concat(resultParts.Select(part => TryAsObject(part, out var resultPart)
                        ? StringValue(resultPart, "text", string.Empty)
                        : Convert.ToString(part) ?? string.Empty))
                    : Convert.ToString(resultContent) ?? string.Empty;
                var isError = GetValue(resultBlock, "is_error") is true
                    || bool.TryParse(Convert.ToString(GetValue(resultBlock, "is_error")), out var parsedError) && parsedError;
                if (isError)
                {
                    mcpCall["error"] = resultText;
                    mcpCall["status"] = "failed";
                }
                else
                {
                    mcpCall["output"] = resultText;
                }
            }

            output.Add(mcpCall);
            yield return emitter.Emit(
                "response.output_item.done",
                new Dictionary<string, object?>
                {
                    ["output_index"] = outputIndex,
                    ["item"] = mcpCall
                });
        }

        var incomplete = stopReason == "max_tokens";

        var terminalEvent = incomplete ? "response.incomplete" : "response.completed";
        yield return SseFrame.FromOwnedJson(
            new Dictionary<string, object?>
            {
                ["type"] = terminalEvent,
                ["sequence_number"] = emitter.SequenceNumber,
                ["response"] = new Dictionary<string, object?>
                {
                    ["id"] = responseId,
                    ["object"] = "response",
                    ["created_at"] = createdAt,
                    ["status"] = incomplete ? "incomplete" : "completed",
                    ["model"] = responseModel,
                    ["output"] = output,
                    ["usage"] = MessagesUsageToResponsesUsage(usage),
                    ["end_turn"] = true,
                    ["parallel_tool_calls"] = true,
                    ["error"] = null,
                    ["truncation"] = "disabled",
                    ["incomplete_details"] = incomplete
                        ? new Dictionary<string, object?> { ["reason"] = "max_output_tokens" }
                        : null
                }
            },
            terminalEvent);
    }

    private static string BuildThinkingEncryptedContent(
        IEnumerable<object?> contentBlocks)
    {
        var thinkingBlocks = contentBlocks.OfType<Dictionary<string, object?>>()
            .Where(block =>
            {
                var t = StringValue(block, "type", string.Empty);
                return t == "thinking" || t == "redacted_thinking";
            })
            .Select(block =>
            {
                var cleaned = new Dictionary<string, object?>(StringComparer.Ordinal);
                if (block.TryGetValue("type", out var type)) cleaned["type"] = type;
                if (block.TryGetValue("thinking", out var thinking)) cleaned["thinking"] = thinking;
                if (block.TryGetValue("data", out var data)) cleaned["data"] = data;
                if (block.TryGetValue("signature", out var signature)) cleaned["signature"] = signature;
                return (object?)cleaned;
            })
            .ToList();

        if (thinkingBlocks.Count > 0 && thinkingBlocks.Any(b => (b as Dictionary<string, object?>)?.ContainsKey("signature") == true))
        {
            return ProtocolConverter.EncodeAnthropicThinkingBlocks(thinkingBlocks);
        }

        return string.Empty;
    }
}
