using System.Text;
using System.Text.Json;
using OpenCodex.ProtocolConversion.Errors;
using OpenCodex.ProtocolConversion.Streaming;

namespace OpenCodex.ProtocolConversion;

public static partial class SseStreamConverter
{
    /// <summary>兼容行入口保留原缺省参数；解析后由唯一 Chat→Responses Frames 内核转换。</summary>
    public static async IAsyncEnumerable<string> ChatToResponsesEvents(
        IAsyncEnumerable<string> upstreamLines,
        string? model,
        ConvertedStreamResult result,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var line in ChatToResponsesEvents(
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

    public static async IAsyncEnumerable<string> ChatToResponsesEvents(
        IAsyncEnumerable<string> upstreamLines,
        string? model,
        ConvertedStreamResult result,
        IReadOnlySet<string>? SkipToolNames,
        bool SkipResponseCreated,
        int InitialSequenceNumber,
        int InitialOutputIndex,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var line in ChatToResponsesEvents(ParseEvents(upstreamLines, cancellationToken), model, result, SkipToolNames, SkipResponseCreated, InitialSequenceNumber, InitialOutputIndex, cancellationToken)) yield return line;
    }

    internal static async IAsyncEnumerable<string> ChatToResponsesEvents(
        IAsyncEnumerable<SseEvent> upstreamEvents,
        string? model,
        ConvertedStreamResult result,
        IReadOnlySet<string>? SkipToolNames,
        bool SkipResponseCreated,
        int InitialSequenceNumber,
        int InitialOutputIndex,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var frame in ChatToResponsesFrames(upstreamEvents, model, result, SkipToolNames, SkipResponseCreated, InitialSequenceNumber, InitialOutputIndex, cancellationToken)) yield return frame.WireText;
    }

    /// <summary>
    /// 来源工具事实和捕获状态由类型对象持有；Responses 序号/索引由共享 emitter 分配。
    /// 保留来源完成、原参数片段及容错，出站不另维护一套转换内核。
    /// </summary>
    internal static async IAsyncEnumerable<SseFrame> ChatToResponsesFrames(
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
        var usage = new Dictionary<string, object?>(StringComparer.Ordinal);
        var finishReason = "stop";
        var reasoningParts = result.CreateTextParts();
        var reasoningItemId = $"rs_{Guid.NewGuid():N}";
        var emitter = new ResponsesOutboundEmitter(InitialSequenceNumber, InitialOutputIndex);
        var toolCalls = new SortedDictionary<int, ToolCallAggregate>();
        var outputByIndex = new SortedDictionary<int, Dictionary<string, object?>>();
        var toolCallMappings = result.ToolCallMappings;
        var knownToolNames = new HashSet<string>(StringComparer.Ordinal);
        if (SkipToolNames is not null) knownToolNames.UnionWith(SkipToolNames);
        if (toolCallMappings is not null)
        {
            knownToolNames.UnionWith(toolCallMappings.Keys);
            foreach (var mapping in toolCallMappings.Values)
                if (ProtocolConverter.TryGetResponsesToolCallMapping(mapping.ResponsesName, toolCallMappings, out _))
                    knownToolNames.Add(mapping.ResponsesName);
        }
        var upstreamResponseAccumulator = result.SharedCapture?.Accumulator as ChatStreamResponseAccumulator ?? new ChatStreamResponseAccumulator(
            new StreamCaptureBudget(int.MaxValue, int.MaxValue), knownToolNames);

        ToolStreamState EnsureToolStreamState(ToolCallAggregate aggregate)
        {
            var state = aggregate.ResponsesState ??= new ToolStreamState();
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
            if (sseEvent.Data is string dataText && dataText == "[DONE]")
            {
                break;
            }

            if (sseEvent.Data is not Dictionary<string, object?> payload)
            {
                continue;
            }

            if (TryAsObject(GetValue(payload, "error"), out var error))
            {
                var downstreamFailedResponse = new Dictionary<string, object?>
                {
                    ["id"] = responseId,
                    ["object"] = "response",
                    ["created_at"] = createdAt,
                    ["status"] = "failed",
                    ["model"] = responseModel,
                    ["error"] = new Dictionary<string, object?>(error, StringComparer.Ordinal),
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

            responseModel = model ?? StringValue(payload, "model", responseModel);
            if (TryAsObject(GetValue(payload, "usage"), out var usageObject))
            {
                usage = usageObject;
            }

            if (!TryAsList(GetValue(payload, "choices"), out var choices))
            {
                continue;
            }

            foreach (var choiceValue in choices)
            {
                if (!TryAsObject(choiceValue, out var choice))
                {
                    continue;
                }

                finishReason = StringValue(choice, "finish_reason", finishReason);
                if (!TryAsObject(GetValue(choice, "delta"), out var delta))
                {
                    continue;
                }

                var text = StringValue(delta, "content", string.Empty);
                if (text.Length > 0)
                {
                    foreach (var line in emitter.EnsureMessageStarted(messageItemId, includeAnnotations: true))
                    {
                        yield return line;
                    }

                    textParts.Add(text,result.SharedCapture?.BorrowText(delta,"content"));
                    yield return emitter.Emit(
                        "response.output_text.delta",
                        new Dictionary<string, object?>
                        {
                            ["item_id"] = messageItemId,
                            ["output_index"] = emitter.MessageOutputIndex,
                            ["content_index"] = 0,
                            ["delta"] = text,
                            ["logprobs"] = new List<object?>()
                        });
                }

                var refusal = StringValue(delta, "refusal", string.Empty);
                if (refusal.Length > 0)
                {
                    foreach (var line in emitter.EnsureMessageStarted(messageItemId, includeAnnotations: true))
                    {
                        yield return line;
                    }

                    textParts.Add(refusal,result.SharedCapture?.BorrowText(delta,"refusal"));
                    yield return emitter.Emit(
                        "response.output_text.delta",
                        new Dictionary<string, object?>
                        {
                            ["item_id"] = messageItemId,
                            ["output_index"] = emitter.MessageOutputIndex,
                            ["content_index"] = 0,
                            ["delta"] = refusal,
                            ["logprobs"] = new List<object?>()
                        });
                }

                var reasoningText = ChatReasoningText.Extract(delta);
                if (reasoningText.Length > 0)
                {
                    foreach (var line in emitter.EnsureReasoningStarted(reasoningItemId))
                    {
                        yield return line;
                    }

                    reasoningParts.Add(reasoningText,result.SharedCapture?.BorrowText(delta,"$reasoning"));
                    yield return emitter.Emit(
                        "response.reasoning_summary_text.delta",
                        new Dictionary<string, object?>
                        {
                            ["item_id"] = reasoningItemId,
                            ["output_index"] = emitter.ReasoningOutputIndex,
                            ["summary_index"] = 0,
                            ["delta"] = reasoningText
                        });
                }

                if (!TryAsList(GetValue(delta, "tool_calls"), out var rawToolCalls))
                {
                    continue;
                }

                foreach (var rawToolCall in rawToolCalls)
                {
                    if (!TryAsObject(rawToolCall, out var toolCall))
                    {
                        continue;
                    }

                    var index = ToInt(GetValue(toolCall, "index"));
                    if (!toolCalls.TryGetValue(index, out var aggregate))
                    {
                        aggregate = new ToolCallAggregate(result);
                        toolCalls[index] = aggregate;
                    }

                    var id = StringValue(toolCall, "id", string.Empty);
                    if (id.Length > 0)
                    {
                        aggregate.Id = id;
                    }

                    var type = StringValue(toolCall, "type", string.Empty);
                    if (type.Length > 0)
                    {
                        aggregate.Type = type;
                    }

                    var argumentOffset = aggregate.ArgumentsLength;
                    var argumentFragment = string.Empty;
                    if (TryAsObject(GetValue(toolCall, "function"), out var function))
                    {
                        var name = StringValue(function, "name", string.Empty);
                        if (name.Length > 0)
                        {
                            var combined = (aggregate.Name ?? string.Empty) + name;
                            aggregate.Name = knownToolNames.Any(candidate =>
                                candidate.StartsWith(combined, StringComparison.Ordinal)) ? combined : name;
                        }

                        var arguments = StringValue(function, "arguments", string.Empty);
                        argumentFragment = arguments;
                        if (arguments.Length > 0)
                        {
                            aggregate.AppendArguments(arguments,result.SharedCapture?.BorrowText(function,"arguments"));
                        }
                    }
                    else if (TryAsObject(GetValue(toolCall, "custom"), out var custom))
                    {
                        aggregate.Type = "custom";
                        var name = StringValue(custom, "name", string.Empty);
                        if (name.Length > 0)
                        {
                            var combined = (aggregate.Name ?? string.Empty) + name;
                            aggregate.Name = knownToolNames.Any(candidate =>
                                candidate.StartsWith(combined, StringComparison.Ordinal)) ? combined : name;
                        }

                        var input = StringValue(custom, "input", string.Empty);
                        argumentFragment = input;
                        if (input.Length > 0)
                        {
                            aggregate.AppendArguments(input,result.SharedCapture?.BorrowText(custom,"input"));
                        }
                    }

                    if (string.IsNullOrEmpty(aggregate.Id) || string.IsNullOrEmpty(aggregate.Name))
                    {
                        continue;
                    }

                    if (SkipToolNames?.Any(candidate => candidate.StartsWith(aggregate.Name, StringComparison.Ordinal)) is true)
                    {
                        continue;
                    }

                    // A name may arrive in fragments. Wait until it resolves to one declared identity
                    // that is not also a proper prefix of a longer declared name.
                    if (toolCallMappings is not null
                        && !ProtocolConverter.TryGetResponsesToolCallMapping(aggregate.Name, toolCallMappings, out _))
                    {
                        continue;
                    }

                    if (ProtocolConverter.ShouldWaitForLongerDeclaredToolName(
                        aggregate.Name ?? string.Empty,
                        knownToolNames,
                        aggregate.ArgumentsLength > 0))
                    {
                        continue;
                    }

                    var state = EnsureToolStreamState(aggregate);
                    var shape = ProtocolConverter.ResolveResponsesToolCallShape(aggregate.Name, toolCallMappings);
                    if (aggregate.Type == "custom" && toolCallMappings is not null && shape.ItemType != "custom_tool_call")
                        throw new UpstreamException("Upstream custom call conflicts with the declared tool type.");
                    state.CallKind = aggregate.Type == "custom" ? ResponsesToolCallKind.CustomTool : shape.Kind;
                    state.ArgumentField = aggregate.Type == "custom" ? "input" : shape.ArgumentField;
                    var usesCustomInputEnvelope = aggregate.Type == "function"
                        && ProtocolConverter.UsesCustomInputEnvelope(aggregate.Name, toolCallMappings);
                    var requiresCustomInputDecoding = state.CallKind == ResponsesToolCallKind.CustomTool
                        || usesCustomInputEnvelope;
                    state.ApplyPatchDecoder ??= requiresCustomInputDecoding
                        ? new ApplyPatchJsonDeltaDecoder()
                        : null;
                    state.DecodedInputBuilder ??= requiresCustomInputDecoding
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
                                ["item"] = aggregate.Type == "custom" && toolCallMappings is null
                                    ? new Dictionary<string, object?>
                                    {
                                        ["id"] = state.ItemId ?? $"ct_{Guid.NewGuid():N}",
                                        ["type"] = "custom_tool_call",
                                        ["status"] = "in_progress",
                                        ["call_id"] = aggregate.Id,
                                        ["name"] = aggregate.Name,
                                        ["input"] = string.Empty
                                    }
                                    : ProtocolConverter.ResponsesToolCallStartedItem(
                                        aggregate.Id,
                                        aggregate.Name,
                                        state.ItemId ?? $"fc_{Guid.NewGuid():N}",
                                        toolCallMappings)
                            });
                    }

                    if (aggregate.ArgumentsLength <= state.StreamedArgumentsLength)
                    {
                        continue;
                    }

                    // Replay storage only when identity resolution deferred earlier fragments.
                    var pendingArguments = state.StreamedArgumentsLength == argumentOffset
                        ? argumentFragment
                        : aggregate.ArgumentsSuffix(state.StreamedArgumentsLength);
                    if (aggregate.Type == "custom")
                    {
                        var customDelta = pendingArguments;
                        state.StreamedArgumentsLength = aggregate.ArgumentsLength;
                        state.DecodedInputBuilder?.Append(customDelta);
                        yield return emitter.Emit(
                            "response.custom_tool_call_input.delta",
                            new Dictionary<string, object?>
                            {
                                ["item_id"] = state.ItemId,
                                ["output_index"] = state.OutputIndex,
                                ["delta"] = customDelta
                            });
                        continue;
                    }

                    // Decode incrementally; the complete envelope is validated before the terminal events.
                    if (state.CallKind == ResponsesToolCallKind.CustomTool
                        || usesCustomInputEnvelope)
                    {
                        var decodedDelta = state.ApplyPatchDecoder?.Append(
                            pendingArguments) ?? string.Empty;
                        state.StreamedArgumentsLength = aggregate.ArgumentsLength;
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

                    if (state.CallKind == ResponsesToolCallKind.NativeTool)
                    {
                        // web_search has its own lifecycle events (searching/completed) handled elsewhere
                        if (ProtocolConverter.IsWebSearchName(aggregate.Name))
                        {
                            state.StreamedArgumentsLength = aggregate.ArgumentsLength;
                            continue;
                        }

                        var nativeDelta = pendingArguments;
                        state.StreamedArgumentsLength = aggregate.ArgumentsLength;
                        var deltaEvent = state.ArgumentField == "input"
                            ? "response.custom_tool_call_input.delta"
                            : "response.function_call_arguments.delta";
                        yield return emitter.Emit(
                            deltaEvent,
                            new Dictionary<string, object?>
                            {
                                ["item_id"] = state.ItemId,
                                ["output_index"] = state.OutputIndex,
                                ["delta"] = nativeDelta
                            });
                        continue;
                    }

                    var deltaText = pendingArguments;
                    state.StreamedArgumentsLength = aggregate.ArgumentsLength;
                    yield return emitter.Emit(
                        "response.function_call_arguments.delta",
                        new Dictionary<string, object?>
                        {
                            ["item_id"] = state.ItemId,
                            ["output_index"] = state.OutputIndex,
                            ["delta"] = deltaText
                        });
                }
            }
        }

        var combinedText = textParts.ToString();
        if (result.TextFormat is { Type: "json_schema" } && combinedText.Length > 0)
        {
            combinedText = WrapTextForJsonSchema(combinedText, result.TextFormat);
        }
        var combinedReasoning = reasoningParts.ToString();
        foreach (var (index, aggregate) in toolCalls.ToList())
        {
            var callId = string.IsNullOrEmpty(aggregate.Id) ? $"call_{Guid.NewGuid():N}" : aggregate.Id;
            var arguments = aggregate.ArgumentsLength > 0 ? aggregate.Arguments : aggregate.Type == "custom" ? string.Empty : "{}";
            aggregate.Id = callId;
            aggregate.Arguments = arguments;
            toolCalls[index] = aggregate;
        }

        result.UpstreamResponse = upstreamResponseAccumulator.BuildResponse()
            ?? BuildEmptyChatCompletion(responseModel, createdAt, finishReason, usage);
        result.UpstreamCompleted = upstreamResponseAccumulator.IsComplete;
        if (!result.UpstreamCompleted)
        {
            throw new UpstreamException("upstream stream ended before its terminal event");
        }

        var decodedCustomInputs = new Dictionary<int, string>();
        foreach (var (index, aggregate) in toolCalls)
        {
            if (!string.IsNullOrEmpty(aggregate.Name) && SkipToolNames?.Contains(aggregate.Name) is not true)
            {
                var shape = ProtocolConverter.ResolveResponsesToolCallShape(aggregate.Name, toolCallMappings);
                if (aggregate.Type == "custom" && toolCallMappings is not null && shape.ItemType != "custom_tool_call")
                    throw new UpstreamException("Upstream custom call conflicts with the declared tool type.");
            }
            if (aggregate.Type != "function"
                || string.IsNullOrEmpty(aggregate.Id)
                || string.IsNullOrEmpty(aggregate.Name)
                || SkipToolNames?.Contains(aggregate.Name) is true
                || !ProtocolConverter.UsesCustomInputEnvelope(aggregate.Name, toolCallMappings))
            {
                continue;
            }

            if (!result.UpstreamCompleted || finishReason is not ("stop" or "tool_calls" or "function_call"))
            {
                throw new UpstreamException("The upstream stream ended without completing the custom tool arguments.");
            }

            decodedCustomInputs[index] = ProtocolConverter.DecodeCustomToolArguments(aggregate.Arguments);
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
                },
            };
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
            outputByIndex[emitter.ReasoningOutputIndex ?? emitter.AllocateOutputIndex()] = reasoningItem;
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
            var outputText = new Dictionary<string, object?>
            {
                ["type"] = "output_text",
                ["text"] = combinedText,
                ["annotations"] = new List<object?>()
            };
            var messageItem = new Dictionary<string, object?>
            {
                ["id"] = messageItemId,
                ["type"] = "message",
                ["status"] = "completed",
                ["role"] = "assistant",
                ["content"] = new List<object?> { outputText }
            };
            yield return emitter.Emit(
                "response.output_text.done",
                new Dictionary<string, object?>
                {
                    ["item_id"] = messageItemId,
                    ["output_index"] = emitter.MessageOutputIndex,
                    ["content_index"] = 0,
                    ["text"] = combinedText,
                    ["logprobs"] = new List<object?>()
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
            outputByIndex[emitter.MessageOutputIndex ?? emitter.AllocateOutputIndex()] = messageItem;
            yield return emitter.Emit(
                "response.output_item.done",
                new Dictionary<string, object?>
                {
                    ["output_index"] = emitter.MessageOutputIndex,
                    ["item"] = messageItem
                });
        }

        foreach (var (index, aggregate) in toolCalls)
        {
            if (string.IsNullOrEmpty(aggregate.Id) || string.IsNullOrEmpty(aggregate.Name))
            {
                continue;
            }

            if (SkipToolNames?.Contains(aggregate.Name) is true)
            {
                continue;
            }

            var state = aggregate.ResponsesState ?? EnsureToolStreamState(aggregate);
            var itemId = state.ItemId ?? $"fc_{Guid.NewGuid():N}";
            var outputIndex = state.OutputIndex ?? emitter.AllocateOutputIndex();
            var hasCustomEnvelope = decodedCustomInputs.TryGetValue(index, out var customInput);
            var functionItem = aggregate.Type == "custom" && toolCallMappings is null
                ? new Dictionary<string, object?>
                {
                    ["id"] = itemId,
                    ["type"] = "custom_tool_call",
                    ["status"] = "completed",
                    ["call_id"] = aggregate.Id,
                    ["name"] = aggregate.Name,
                    ["input"] = aggregate.Arguments
                }
                : ProtocolConverter.ResponsesToolCallItemFromToolCall(
                    aggregate.Id,
                    aggregate.Name,
                    hasCustomEnvelope ? customInput : aggregate.Arguments,
                    itemId: itemId,
                    mappings: toolCallMappings);
            var functionItemType = functionItem.TryGetValue("type", out var itemType)
                ? itemType?.ToString()
                : null;
            if (!state.ItemAdded && !string.IsNullOrEmpty(functionItemType))
            {
                yield return emitter.Emit(
                    "response.output_item.added",
                    new Dictionary<string, object?>
                    {
                        ["output_index"] = outputIndex,
                        ["item"] = aggregate.Type == "custom" && toolCallMappings is null
                            ? new Dictionary<string, object?>
                            {
                                ["id"] = itemId,
                                ["type"] = "custom_tool_call",
                                ["status"] = "in_progress",
                                ["call_id"] = aggregate.Id,
                                ["name"] = aggregate.Name,
                                ["input"] = string.Empty
                            }
                            : ProtocolConverter.ResponsesToolCallStartedItem(
                                aggregate.Id,
                                aggregate.Name,
                                itemId,
                                toolCallMappings)
                    });
            }

            outputByIndex[outputIndex] = functionItem;
            if (functionItemType == "function_call")
            {
                yield return emitter.Emit(
                    "response.function_call_arguments.done",
                    new Dictionary<string, object?>
                    {
                        ["item_id"] = itemId,
                        ["output_index"] = outputIndex,
                        ["arguments"] = functionItem.TryGetValue("arguments", out var itemArguments)
                            ? itemArguments
                            : aggregate.Arguments
                    });
            }
            else if (functionItemType == "custom_tool_call")
            {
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
            else if (state.CallKind == ResponsesToolCallKind.NativeTool)
            {
                if (ProtocolConverter.IsWebSearchName(aggregate.Name))
                {
                    // web_search has its own lifecycle events handled elsewhere
                }
                else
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
                            [state.ArgumentField] = functionItemType == "tool_search_call"
                                ? aggregate.Arguments
                                : functionItem.TryGetValue(state.ArgumentField, out var itemValue)
                                    ? itemValue
                                    : aggregate.Arguments
                        });
                }
            }

            yield return emitter.Emit(
                "response.output_item.done",
                new Dictionary<string, object?>
                {
                    ["output_index"] = outputIndex,
                    ["item"] = functionItem
                });
        }

        yield return SseFrame.FromOwnedJson(
            new Dictionary<string, object?>
            {
                ["type"] = "response.completed",
                ["sequence_number"] = emitter.SequenceNumber,
                ["response"] = new Dictionary<string, object?>
                {
                    ["id"] = responseId,
                    ["object"] = "response",
                    ["created_at"] = createdAt,
                    ["status"] = finishReason == "length" ? "incomplete" : "completed",
                    ["model"] = responseModel,
                    ["output"] = outputByIndex.Values.Cast<object?>().ToList(),
                    ["usage"] = ChatUsageToResponsesUsage(usage),
                    ["end_turn"] = true
                    ,["incomplete_details"] = finishReason == "length"
                        ? new Dictionary<string, object?> { ["reason"] = "max_output_tokens" }
                        : null
                    ,["parallel_tool_calls"] = true,
                    ["error"] = null,
                    ["truncation"] = "disabled"
                }
            },
            "response.completed");
    }

    private static Dictionary<string, object?> BuildEmptyChatCompletion(
        string? model,
        long createdAt,
        string finishReason,
        Dictionary<string, object?> usage)
    {
        return new Dictionary<string, object?>
        {
            ["id"] = $"chatcmpl_{Guid.NewGuid():N}",
            ["object"] = "chat.completion",
            ["created"] = createdAt,
            ["model"] = model,
            ["choices"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["index"] = 0,
                    ["message"] = new Dictionary<string, object?>
                    {
                        ["role"] = "assistant",
                        ["content"] = string.Empty,
                        ["tool_calls"] = new List<object?>()
                    },
                    ["finish_reason"] = finishReason
                }
            },
            ["usage"] = usage
        };
    }
}
