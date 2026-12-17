using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenCodex.Core.Domain;
using OpenCodex.Core.ExternalIntegrations;
using OpenCodex.ProtocolConversion;
using OpenCodex.Core.Services.Proxy;
using OpenCodex.Core.Services.WebSearch;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.Data;
using OpenCodex.CoreBase.Domain.WebSearch;
using OpenCodex.Data;
using Xunit;

namespace OpenCodex.Api.Tests;

public sealed partial class ProxyCompatibilityTests : IClassFixture<OpenCodexApiFactory>
{
    private readonly HttpClient _client;

    public ProxyCompatibilityTests(OpenCodexApiFactory factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    [Fact]
    public async Task ResponsesProxy_DropToolTypes_StripsImageGenerationToolsOnly()
    {
        using var factory = new ProxyCompatibilityApiFactory(ResponsesTextResponse("done"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });
        var cookie = await LoginAndReadSessionCookie(client);
        var config = await SendJsonWithCookie(
            client,
            HttpMethod.Post,
            "/channels",
            cookie,
            new
            {
                id = "responses",
                name = "Responses",
                type = "responses",
                baseurl = "https://example.test/v1",
                apikey = "secret",
                auth_mode = "config",
                timeout_seconds = 30,
                retry_count = 0,
                capacity = 3,
                enabled = true,
                models = new[]
                {
                    new { model = "public-model", upstream_model = "upstream-model", supports_image = false }
                },
                compat = new
                {
                    drop_tool_types = new[] { "image_generation", "image_generation_call" }
                }
            });
        Assert.Equal(HttpStatusCode.OK, config.StatusCode);

        var createdKey = await SendJsonWithCookie(
            client,
            HttpMethod.Post,
            "/api-keys",
            cookie,
            new { owner_username = "admin", name = "cli-drop-tools" });
        Assert.Equal(HttpStatusCode.Created, createdKey.StatusCode);
        var apiKey = await ReadStringProperty(createdKey, "Data", "key", "key");

        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/responses")
        {
            Content = JsonContent.Create(new
            {
                model = "public-model",
                input = "draw then search",
                tools = new object[]
                {
                    new { type = "web_search" },
                    new { type = "image_generation", size = "1024x1024" },
                    new { type = "image_generation_call", quality = "low" },
                    new
                    {
                        type = "function",
                        name = "keep_tool",
                        parameters = new { type = "object", properties = new { } }
                    }
                },
                tool_choice = new { type = "image_generation" },
                include = new[] { "message.output_text", "image_generation_call.results", "reasoning.summary" },
                temperature = 0.2
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var upstreamRequest = Assert.Single(factory.Upstream.Requests);
        Assert.False(upstreamRequest.ContainsKey("tool_choice"));
        Assert.Equal(0.2, Assert.IsType<double>(upstreamRequest["temperature"]));

        var tools = Assert.IsType<List<object?>>(upstreamRequest["tools"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item))
            .ToArray();
        Assert.Equal(["web_search", "function"], tools.Select(tool => tool["type"]?.ToString() ?? string.Empty).ToArray());
        Assert.Equal("keep_tool", tools[1]["name"]);

        var include = Assert.IsType<List<object?>>(upstreamRequest["include"]);
        Assert.Equal(["message.output_text", "reasoning.summary"], include.Select(item => item?.ToString() ?? string.Empty).ToArray());
    }

    [Fact]
    public async Task ResponsesProxy_ForceParams_ArePreservedAfterChatConversion()
    {
        using var factory = new ProxyCompatibilityApiFactory(ChatTextResponse("done"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });
        var cookie = await LoginAndReadSessionCookie(client);
        var config = await SendJsonWithCookie(
            client,
            HttpMethod.Post,
            "/channels",
            cookie,
            new
            {
                id = "chat",
                name = "Chat",
                type = "chat",
                baseurl = "https://example.test/v1",
                apikey = "secret",
                auth_mode = "config",
                timeout_seconds = 30,
                retry_count = 0,
                capacity = 3,
                enabled = true,
                models = new[]
                {
                    new { model = "public-model", upstream_model = "upstream-model", supports_image = false }
                },
                compat = new
                {
                    force_params = new Dictionary<string, object?>
                    {
                        ["model"] = "forced-model",
                        ["custom_upstream_flag"] = true,
                        ["max_output_tokens"] = 128,
                        ["reasoning"] = new Dictionary<string, object?> { ["effort"] = "high" },
                        ["providerOptions"] = new Dictionary<string, object?>
                        {
                            ["gateway"] = new Dictionary<string, object?> { ["only"] = new[] { "deepseek" } }
                        }
                    }
                }
            });
        Assert.Equal(HttpStatusCode.OK, config.StatusCode);

        var createdKey = await SendJsonWithCookie(
            client,
            HttpMethod.Post,
            "/api-keys",
            cookie,
            new { owner_username = "admin", name = "cli-force-params" });
        Assert.Equal(HttpStatusCode.Created, createdKey.StatusCode);
        var apiKey = await ReadStringProperty(createdKey, "Data", "key", "key");

        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/responses")
        {
            Content = JsonContent.Create(new
            {
                model = "public-model",
                input = "hello"
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var upstreamRequest = Assert.Single(factory.Upstream.Requests);
        Assert.Equal("upstream-model", upstreamRequest["model"]);
        Assert.True(Assert.IsType<bool>(upstreamRequest["custom_upstream_flag"]));
        Assert.Equal(
            "high",
            Assert.IsType<Dictionary<string, object?>>(upstreamRequest["reasoning"])["effort"]);
        // force_params 在协议转换后执行，不再参与 Responses -> Chat 的字段映射
        Assert.False(upstreamRequest.ContainsKey("reasoning_effort"));
        Assert.Equal(128L, Convert.ToInt64(upstreamRequest["max_output_tokens"]));
        Assert.False(upstreamRequest.ContainsKey("max_tokens"));
        var providerOptions = Assert.IsType<Dictionary<string, object?>>(upstreamRequest["providerOptions"]);
        var gateway = Assert.IsType<Dictionary<string, object?>>(providerOptions["gateway"]);
        Assert.Equal(["deepseek"], Assert.IsAssignableFrom<IEnumerable<object?>>(gateway["only"]).Select(item => item?.ToString()).ToArray());
    }

    [Fact]
    public async Task ResponsesProxy_DefaultParams_ParticipateInChatConversion()
    {
        using var factory = new ProxyCompatibilityApiFactory(ChatTextResponse("done"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });
        var cookie = await LoginAndReadSessionCookie(client);
        var config = await SendJsonWithCookie(
            client,
            HttpMethod.Post,
            "/channels",
            cookie,
            new
            {
                id = "chat",
                name = "Chat",
                type = "chat",
                baseurl = "https://example.test/v1",
                apikey = "secret",
                auth_mode = "config",
                timeout_seconds = 30,
                retry_count = 0,
                capacity = 3,
                enabled = true,
                models = new[]
                {
                    new { model = "public-model", upstream_model = "upstream-model", supports_image = false }
                },
                compat = new
                {
                    default_params = new Dictionary<string, object?>
                    {
                        ["reasoning"] = new Dictionary<string, object?> { ["effort"] = "high" }
                    }
                }
            });
        Assert.Equal(HttpStatusCode.OK, config.StatusCode);

        var createdKey = await SendJsonWithCookie(
            client,
            HttpMethod.Post,
            "/api-keys",
            cookie,
            new { owner_username = "admin", name = "cli-default-params" });
        Assert.Equal(HttpStatusCode.Created, createdKey.StatusCode);
        var apiKey = await ReadStringProperty(createdKey, "Data", "key", "key");

        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/responses")
        {
            Content = JsonContent.Create(new
            {
                model = "public-model",
                input = "hello"
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var upstreamRequest = Assert.Single(factory.Upstream.Requests);
        Assert.Equal("high", upstreamRequest["reasoning_effort"]);
        Assert.False(upstreamRequest.ContainsKey("reasoning"));
    }

    [Fact]
    public async Task ChatProxy_ForceParams_ApplyToSameProtocol()
    {
        using var factory = new ProxyCompatibilityApiFactory(ChatTextResponse("done"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });
        var cookie = await LoginAndReadSessionCookie(client);
        var config = await SendJsonWithCookie(
            client,
            HttpMethod.Post,
            "/channels",
            cookie,
            new
            {
                id = "chat",
                name = "Chat",
                type = "chat",
                baseurl = "https://example.test/v1",
                apikey = "secret",
                auth_mode = "config",
                timeout_seconds = 30,
                retry_count = 0,
                capacity = 3,
                enabled = true,
                models = new[]
                {
                    new { model = "public-model", upstream_model = "upstream-model", supports_image = false }
                },
                compat = new
                {
                    force_params = new Dictionary<string, object?>
                    {
                        ["custom_upstream_flag"] = true
                    }
                }
            });
        Assert.Equal(HttpStatusCode.OK, config.StatusCode);

        var createdKey = await SendJsonWithCookie(
            client,
            HttpMethod.Post,
            "/api-keys",
            cookie,
            new { owner_username = "admin", name = "cli-chat-force-params" });
        Assert.Equal(HttpStatusCode.Created, createdKey.StatusCode);
        var apiKey = await ReadStringProperty(createdKey, "Data", "key", "key");

        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions")
        {
            Content = JsonContent.Create(new
            {
                model = "public-model",
                messages = new[] { new { role = "user", content = "hello" } }
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var upstreamRequest = Assert.Single(factory.Upstream.Requests);
        Assert.True(Assert.IsType<bool>(upstreamRequest["custom_upstream_flag"]));
    }

    [Fact]
    public void ChannelCompatRequestRewriter_DropToolTypes_RemovesEmptyToolsIncludeAndStringToolChoice()
    {
        var payload = new Dictionary<string, object?>
        {
            ["tools"] = new List<object?>
            {
                new Dictionary<string, object?> { ["type"] = "image_generation" }
            },
            ["tool_choice"] = "image_generation_call",
            ["include"] = new List<object?> { "image_generation.results" },
            ["temperature"] = 0.2
        };
        var compat = new Dictionary<string, object?>
        {
            ["drop_tool_types"] = new List<object?> { "image_generation", "image_generation_call" }
        };

        var result = ChannelCompatRequestRewriter.Apply(payload, compat).Payload;

        Assert.False(result.ContainsKey("tools"));
        Assert.False(result.ContainsKey("tool_choice"));
        Assert.False(result.ContainsKey("include"));
        Assert.Equal(0.2, Assert.IsType<double>(result["temperature"]));
        Assert.True(payload.ContainsKey("tools"));
        Assert.True(payload.ContainsKey("tool_choice"));
        Assert.True(payload.ContainsKey("include"));
    }

    [Fact]
    public void ConvertRequest_ResponsesDeveloperFollowUpPreservesPrefixByDefault()
    {
        var payload = ResponsesDeveloperFollowUpRequest();

        var converted = ProtocolConverter.ConvertRequest(
            payload, ProtocolConverter.Responses, ProtocolConverter.Chat, "upstream");

        var messages = Assert.IsType<List<object?>>(converted["messages"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item))
            .ToList();
        Assert.Equal(3, messages.Count);
        Assert.Equal("system", messages[0]["role"]);
        Assert.Equal("base system", messages[0]["content"]);
        Assert.Equal("user", messages[1]["role"]);
        Assert.Equal("existing conversation", messages[1]["content"]);
        Assert.Equal("developer", messages[2]["role"]);
        Assert.Equal("follow-up direction", messages[2]["content"]);
        Assert.Equal("stable-cache-key", converted["prompt_cache_key"]);
        Assert.False(converted.ContainsKey("_ocxp_map_developer_to_system"));
    }

    [Fact]
    public void ConvertRequest_ResponsesDeveloperFallbackMapsToSystemWhenConfigured()
    {
        var payload = ResponsesDeveloperFollowUpRequest();
        var rewritten = ChannelCompatRequestRewriter.Apply(
            payload,
            new Dictionary<string, object?> { ["map_developer_to_system"] = true });

        Assert.True(rewritten.Payload.ContainsKey("_ocxp_map_developer_to_system"));

        var converted = ProtocolConverter.ConvertRequest(
            rewritten.Payload, ProtocolConverter.Responses, ProtocolConverter.Chat, "upstream");

        var messages = Assert.IsType<List<object?>>(converted["messages"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item))
            .ToList();
        Assert.Equal(2, messages.Count);
        Assert.Equal("system", messages[0]["role"]);
        Assert.Equal("base system\n\nfollow-up direction", messages[0]["content"]);
        Assert.Equal("user", messages[1]["role"]);
        Assert.False(converted.ContainsKey("_ocxp_map_developer_to_system"));
    }

    [Fact]
    public void ConvertRequest_ResponsesToMessagesKeepsSystemFallbackByDefault()
    {
        var payload = ResponsesDeveloperFollowUpRequest();

        var converted = ProtocolConverter.ConvertRequest(
            payload, ProtocolConverter.Responses, ProtocolConverter.Messages, "upstream");

        Assert.Equal("base system\n\nfollow-up direction", converted["system"]);
        var messages = Assert.IsType<List<object?>>(converted["messages"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item))
            .ToList();
        Assert.Single(messages);
        Assert.Equal("user", messages[0]["role"]);
        var content = Assert.IsType<List<object?>>(messages[0]["content"]);
        Assert.Equal("existing conversation",
            Assert.IsType<Dictionary<string, object?>>(Assert.Single(content))["text"]);
    }

    [Fact]
    public void ConvertRequest_ResponsesToResponsesKeepsNativeDeveloperRole()
    {
        var payload = ResponsesDeveloperFollowUpRequest();
        var compat = new Dictionary<string, object?> { ["map_developer_to_system"] = true };

        var converted = ProtocolConverter.ConvertRequest(
            payload, ProtocolConverter.Responses, ProtocolConverter.Responses, "upstream", compat);

        var input = Assert.IsType<List<object?>>(converted["input"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item))
            .ToList();
        var developer = Assert.Single(input, item => item.GetValueOrDefault("role") as string == "developer");
        var developerContent = Assert.IsType<List<object?>>(developer["content"]);
        Assert.Equal("input_text", Assert.IsType<Dictionary<string, object?>>(Assert.Single(developerContent))["type"]);
        Assert.Equal("follow-up direction",
            Assert.IsType<Dictionary<string, object?>>(Assert.Single(developerContent))["text"]);
    }

    [Fact]
    public void ConvertRequest_SameProtocolPreservesDeveloperRoleByDefault()
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = "local",
            ["messages"] = new List<object?>
            {
                new Dictionary<string, object?> { ["role"] = "developer", ["content"] = "guidance" }
            }
        };

        var converted = ProtocolConverter.ConvertRequest(
            payload, ProtocolConverter.Chat, ProtocolConverter.Chat, "upstream");

        var message = Assert.IsType<Dictionary<string, object?>>(
            Assert.Single(Assert.IsType<List<object?>>(converted["messages"])));
        Assert.Equal("developer", message["role"]);
    }

    [Fact]
    public void ConvertRequest_SameProtocolFallbackDoesNotForwardInternalMarker()
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = "local",
            ["messages"] = new List<object?>
            {
                new Dictionary<string, object?> { ["role"] = "developer", ["content"] = "guidance" }
            }
        };
        var rewritten = ChannelCompatRequestRewriter.Apply(
            payload,
            new Dictionary<string, object?> { ["map_developer_to_system"] = true });

        var converted = ProtocolConverter.ConvertRequest(
            rewritten.Payload, ProtocolConverter.Chat, ProtocolConverter.Chat, "upstream");

        Assert.False(converted.ContainsKey("_ocxp_map_developer_to_system"));
        var message = Assert.IsType<Dictionary<string, object?>>(
            Assert.Single(Assert.IsType<List<object?>>(converted["messages"])));
        Assert.Equal("system", message["role"]);
    }

    private static Dictionary<string, object?> ResponsesDeveloperFollowUpRequest() => new()
    {
        ["model"] = "local",
        ["instructions"] = "base system",
        ["prompt_cache_key"] = "stable-cache-key",
        ["input"] = new List<object?>
        {
            new Dictionary<string, object?>
            {
                ["type"] = "message",
                ["role"] = "user",
                ["content"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["type"] = "input_text", ["text"] = "existing conversation" }
                }
            },
            new Dictionary<string, object?>
            {
                ["type"] = "message",
                ["role"] = "developer",
                ["content"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["type"] = "input_text", ["text"] = "follow-up direction" }
                }
            }
        }
    };

    [Fact]
    public void ChannelCompatRequestRewriter_DropToolTypes_RemovesResponsesInputTools()
    {
        var payload = new Dictionary<string, object?>
        {
            ["input"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "additional_tools",
                    ["tools"] = new List<object?>
                    {
                        new Dictionary<string, object?> { ["type"] = "namespace", ["name"] = "functions" },
                        new Dictionary<string, object?> { ["type"] = "tool_search", ["execution"] = "client" }
                    }
                },
                new Dictionary<string, object?>
                {
                    ["type"] = "tool_search_output",
                    ["call_id"] = "call_search",
                    ["tools"] = new List<object?>
                    {
                        new Dictionary<string, object?> { ["type"] = "namespace", ["name"] = "mcp" },
                        new Dictionary<string, object?> { ["type"] = "tool_search", ["execution"] = "client" }
                    }
                },
                new Dictionary<string, object?>
                {
                    ["type"] = "additional_tools",
                    ["tools"] = new List<object?>
                    {
                        new Dictionary<string, object?> { ["type"] = "tool_search", ["execution"] = "client" }
                    }
                },
                new Dictionary<string, object?> { ["type"] = "message", ["role"] = "user" }
            }
        };
        var compat = new Dictionary<string, object?>
        {
            ["drop_tool_types"] = new List<object?> { "tool_search" }
        };

        var result = ChannelCompatRequestRewriter.Apply(payload, compat).Payload;

        var input = Assert.IsType<List<object?>>(result["input"]);
        var additionalTools = Assert.IsType<Dictionary<string, object?>>(input[0]);
        var additionalToolTypes = Assert.IsType<List<object?>>(additionalTools["tools"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item)["type"]?.ToString())
            .ToArray();
        Assert.Equal(["namespace"], additionalToolTypes);

        var searchOutput = Assert.IsType<Dictionary<string, object?>>(input[1]);
        var searchOutputToolTypes = Assert.IsType<List<object?>>(searchOutput["tools"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item)["type"]?.ToString())
            .ToArray();
        Assert.Equal(["namespace"], searchOutputToolTypes);

        var removeOnlyTools = Assert.IsType<Dictionary<string, object?>>(input[2]);
        Assert.False(removeOnlyTools.ContainsKey("tools"));

        var originalAdditionalTools = Assert.IsType<Dictionary<string, object?>>(
            Assert.IsType<List<object?>>(payload["input"])[0]);
        Assert.Equal(2, Assert.IsType<List<object?>>(originalAdditionalTools["tools"]).Count);
    }

    [Fact]
    public void WebSearchRequestPolicy_DisabledMode_RemovesWebSearchOnly()
    {
        var payload = new Dictionary<string, object?>
        {
            ["tools"] = new List<object?>
            {
                new Dictionary<string, object?> { ["type"] = "web_search" },
                new Dictionary<string, object?>
                {
                    ["type"] = "function",
                    ["name"] = "keep_tool",
                    ["parameters"] = new Dictionary<string, object?>()
                }
            },
            ["tool_choice"] = new Dictionary<string, object?> { ["type"] = "web_search" },
            ["include"] = new List<object?> { "web_search_call.action.sources", "message.output_text" }
        };

        var result = WebSearchRequestPolicy.ApplyMode(payload, WebSearchModes.Disabled);

        Assert.False(result.ContainsKey("tool_choice"));
        var tools = Assert.IsType<List<object?>>(result["tools"]);
        var tool = Assert.IsType<Dictionary<string, object?>>(Assert.Single(tools));
        Assert.Equal("keep_tool", tool["name"]);
        var include = Assert.IsType<List<object?>>(result["include"]);
        Assert.Equal(["message.output_text"], include.Select(item => item?.ToString() ?? string.Empty).ToArray());
        Assert.Equal(2, Assert.IsType<List<object?>>(payload["tools"]).Count);
    }

    [Fact]
    public async Task WebSearchImport_PersistsDefaultKeyUsageLimitInReadback()
    {
        using var factory = new OpenCodexApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });
        var cookie = await LoginAndReadSessionCookie(client);

        var importResponse = await SendJsonWithCookie(
            client,
            HttpMethod.Post,
            "/web-search/import",
            cookie,
            new
            {
                mode = "simulate",
                key_usage_limit = 456,
                keys = new[]
                {
                    new
                    {
                        provider = "tavily",
                        key = "tvly-limit-check-456",
                        enabled = true,
                        usage_count = 3,
                        usage_limit = 80
                    }
                }
            });
        Assert.Equal(HttpStatusCode.OK, importResponse.StatusCode);

        using (var importDocument = await JsonDocument.ParseAsync(await importResponse.Content.ReadAsStreamAsync()))
        {
            var data = importDocument.RootElement.GetProperty("Data");
            Assert.Equal("simulate", data.GetProperty("mode").GetString());
            Assert.True(data.GetProperty("strict").GetBoolean());
            Assert.Equal(456, data.GetProperty("default_key_usage_limit").GetInt32());
            var importedKey = data.GetProperty("keys").EnumerateArray().Single();
            Assert.Equal(80, importedKey.GetProperty("usage_limit").GetInt32());
            Assert.Equal(3, importedKey.GetProperty("usage_count").GetInt32());
        }

        using var readRequest = new HttpRequestMessage(HttpMethod.Get, "/web-search");
        readRequest.Headers.Add("Cookie", cookie);
        var readResponse = await client.SendAsync(readRequest);
        Assert.Equal(HttpStatusCode.OK, readResponse.StatusCode);

        using var readDocument = await JsonDocument.ParseAsync(await readResponse.Content.ReadAsStreamAsync());
        var readData = readDocument.RootElement.GetProperty("Data");
        Assert.Equal("simulate", readData.GetProperty("mode").GetString());
        Assert.True(readData.GetProperty("strict").GetBoolean());
        Assert.Equal(456, readData.GetProperty("default_key_usage_limit").GetInt32());
        var readKey = readData.GetProperty("keys").EnumerateArray().Single();
        Assert.Equal(80, readKey.GetProperty("usage_limit").GetInt32());
        Assert.Equal(3, readKey.GetProperty("usage_count").GetInt32());
    }

    [Fact]
    public async Task WebSearchConfig_PersistsStrictFalseThroughSaveAndImport()
    {
        using var factory = new OpenCodexApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });
        var cookie = await LoginAndReadSessionCookie(client);

        var saveResponse = await SendJsonWithCookie(
            client,
            HttpMethod.Post,
            "/web-search",
            cookie,
            new
            {
                mode = "simulate",
                strict = false,
                keys = Array.Empty<object>()
            });
        Assert.Equal(HttpStatusCode.OK, saveResponse.StatusCode);
        using (var saveDocument = await JsonDocument.ParseAsync(await saveResponse.Content.ReadAsStreamAsync()))
        {
            Assert.False(saveDocument.RootElement.GetProperty("Data").GetProperty("strict").GetBoolean());
        }

        using var readAfterSave = new HttpRequestMessage(HttpMethod.Get, "/web-search");
        readAfterSave.Headers.Add("Cookie", cookie);
        var readAfterSaveResponse = await client.SendAsync(readAfterSave);
        Assert.Equal(HttpStatusCode.OK, readAfterSaveResponse.StatusCode);
        using (var readDocument = await JsonDocument.ParseAsync(await readAfterSaveResponse.Content.ReadAsStreamAsync()))
        {
            var data = readDocument.RootElement.GetProperty("Data");
            Assert.Equal("simulate", data.GetProperty("mode").GetString());
            Assert.False(data.GetProperty("strict").GetBoolean());
        }

        var importResponse = await SendJsonWithCookie(
            client,
            HttpMethod.Post,
            "/web-search/import",
            cookie,
            new
            {
                mode = "convert",
                strict = false,
                keys = Array.Empty<object>()
            });
        Assert.Equal(HttpStatusCode.OK, importResponse.StatusCode);
        using (var importDocument = await JsonDocument.ParseAsync(await importResponse.Content.ReadAsStreamAsync()))
        {
            var data = importDocument.RootElement.GetProperty("Data");
            Assert.Equal("convert", data.GetProperty("mode").GetString());
            Assert.False(data.GetProperty("strict").GetBoolean());
        }

        using var readAfterImport = new HttpRequestMessage(HttpMethod.Get, "/web-search");
        readAfterImport.Headers.Add("Cookie", cookie);
        var readAfterImportResponse = await client.SendAsync(readAfterImport);
        Assert.Equal(HttpStatusCode.OK, readAfterImportResponse.StatusCode);
        using var finalDocument = await JsonDocument.ParseAsync(await readAfterImportResponse.Content.ReadAsStreamAsync());
        Assert.False(finalDocument.RootElement.GetProperty("Data").GetProperty("strict").GetBoolean());
    }

    [Fact]
    public async Task ListModelsAsync_NormalizesArrayRootResponses()
    {
        var handler = new StaticJsonHandler(
            """
            [
              { "id": "model-a" },
              { "id": "model-b" }
            ]
            """);
        var upstream = new HttpUpstreamClient(new HttpClient(handler));

        var result = await upstream.ListModelsAsync(
            new Dictionary<string, object?>
            {
                ["type"] = "chat",
                ["baseurl"] = "https://example.test/v1",
                ["auth_mode"] = "none",
                ["retry_count"] = 0
            },
            30,
            CancellationToken.None);

        Assert.Equal("https://example.test/v1/models", handler.RequestUri?.ToString());
        var data = Assert.IsType<List<object?>>(result["data"]);
        Assert.Equal(["model-a", "model-b"], data
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item)["id"]?.ToString() ?? string.Empty)
            .ToArray());
    }

    [Theory]
    [InlineData("https://example.test", "https://example.test/v1/chat/completions")]
    [InlineData("https://example.test/v1", "https://example.test/v1/chat/completions")]
    [InlineData("https://ark.cn-beijing.volces.com/api/coding/v3/", "https://ark.cn-beijing.volces.com/api/coding/v3/chat/completions")]
    public async Task PostJsonAsync_TrailingSlashTreatsBaseUrlAsCompleteApiRoot(
        string baseUrl,
        string expectedUri)
    {
        var handler = new StaticJsonHandler("""{ "id": "ok" }""");
        var upstream = new HttpUpstreamClient(new HttpClient(handler));

        _ = await upstream.PostJsonAsync(
            new Dictionary<string, object?>
            {
                ["type"] = "chat",
                ["baseurl"] = baseUrl,
                ["auth_mode"] = "none",
                ["retry_count"] = 0
            },
            new Dictionary<string, object?>
            {
                ["model"] = "test-model"
            },
            30,
            CancellationToken.None);

        Assert.Equal(expectedUri, handler.RequestUri?.ToString());
    }

    [Theory]
    [InlineData("responses", "Codex Desktop/0.138.0-alpha.7 (Mac OS 13.7.8; arm64) unknown (Codex Desktop; 26.608.12217)")]
    [InlineData("chat", "Codex Desktop/0.138.0-alpha.7 (Mac OS 13.7.8; arm64) unknown (Codex Desktop; 26.608.12217)")]
    [InlineData("messages", "claude-cli/2.1.145 (external, claude-vscode)")]
    public async Task PostJsonAsync_UsesChannelSpecificUserAgent(string channelType, string expectedUserAgent)
    {
        var handler = new StaticJsonHandler("""{ "data": [] }""");
        var upstream = new HttpUpstreamClient(new HttpClient(handler));

        _ = await upstream.PostJsonAsync(
            new Dictionary<string, object?>
            {
                ["type"] = channelType,
                ["baseurl"] = "https://example.test/v1",
                ["auth_mode"] = "none",
                ["retry_count"] = 0
            },
            new Dictionary<string, object?>
            {
                ["model"] = "test-model"
            },
            30,
            CancellationToken.None);

        Assert.Equal(expectedUserAgent, handler.UserAgent);
    }

    [Fact]
    public void ConvertRequest_ResponsesPlanModeTagInDeveloperInput_AppendsPlanInstruction()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["instructions"] = "base system",
                ["input"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["role"] = "developer",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "input_text",
                                ["text"] = "Use <proposed_plan> for official plans."
                            }
                        }
                    },
                    new Dictionary<string, object?>
                    {
                        ["role"] = "user",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "input_text",
                                ["text"] = "plan it"
                            }
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "upstream");

        var messages = Assert.IsType<List<object?>>(request["messages"]);
        var system = Assert.IsType<Dictionary<string, object?>>(messages[0]);
        Assert.Equal("system", system["role"]);
        var systemContent = Assert.IsType<string>(system["content"]);
        Assert.Contains("base system", systemContent);
        Assert.Contains("You are currently in Codex Plan Mode.", systemContent);
        Assert.Contains("</proposed_plan>", systemContent);

        var developer = Assert.IsType<Dictionary<string, object?>>(messages[1]);
        Assert.Equal("developer", developer["role"]);
        Assert.Equal("Use <proposed_plan> for official plans.", developer["content"]);

        var user = Assert.IsType<Dictionary<string, object?>>(messages[2]);
        Assert.Equal("user", user["role"]);
        Assert.Equal("plan it", user["content"]);
    }

    [Fact]
    public void ConvertRequest_ResponsesPlanModeTagInUserInput_DoesNotAppendPlanInstruction()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["instructions"] = "base system",
                ["input"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["role"] = "user",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "input_text",
                                ["text"] = "What does <proposed_plan> mean?"
                            }
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "upstream");

        var messages = Assert.IsType<List<object?>>(request["messages"]);
        var system = Assert.IsType<Dictionary<string, object?>>(messages[0]);
        var systemContent = Assert.IsType<string>(system["content"]);
        Assert.Contains("base system", systemContent);
        Assert.DoesNotContain("You are currently in Codex Plan Mode.", systemContent);
        Assert.DoesNotContain("The client will not recognize the plan", systemContent);
    }

    [Theory]
    [InlineData("original", "high")]
    [InlineData("high", "high")]
    public void ConvertRequest_ResponsesInputImage_ConvertsToChatImageUrlContent(
        string sourceDetail,
        string expectedDetail)
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["role"] = "user",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "input_text",
                                ["text"] = "看看这张图"
                            },
                            new Dictionary<string, object?>
                            {
                                ["type"] = "input_image",
                                ["image_url"] = "data:image/png;base64,AAAA",
                                ["detail"] = sourceDetail
                            }
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "upstream");

        var messages = Assert.IsType<List<object?>>(request["messages"]);
        var user = Assert.IsType<Dictionary<string, object?>>(messages[^1]);
        Assert.Equal("user", user["role"]);

        var content = Assert.IsType<List<object?>>(user["content"]);
        var textPart = Assert.IsType<Dictionary<string, object?>>(content[0]);
        Assert.Equal("text", textPart["type"]);
        Assert.Equal("看看这张图", textPart["text"]);

        var imagePart = Assert.IsType<Dictionary<string, object?>>(content[1]);
        Assert.Equal("image_url", imagePart["type"]);

        var imageUrl = Assert.IsType<Dictionary<string, object?>>(imagePart["image_url"]);
        Assert.Equal("data:image/png;base64,AAAA", imageUrl["url"]);
        Assert.Equal(expectedDetail, imageUrl["detail"]);

        var serialized = JsonSerializer.Serialize(content);
        Assert.DoesNotContain("input_image", serialized);
    }

    [Fact]
    public void ConvertRequest_ResponsesToResponses_PreservesToolChoiceWithoutTools()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "ping",
                ["tools"] = new List<object?>(),
                ["tool_choice"] = "auto"
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Responses,
            "upstream");

        Assert.Empty(Assert.IsType<List<object?>>(request["tools"]));
        Assert.Equal("auto", request["tool_choice"]);
    }

    [Fact]
    public void ConvertRequest_ResponsesToResponses_PreservesToolSchema()
    {
        var parameters = new Dictionary<string, object?>
        {
            ["type"] = "object",
            ["properties"] = new Dictionary<string, object?>
            {
                ["value"] = new Dictionary<string, object?> { ["$ref"] = "#/$defs/Value" }
            },
            ["$defs"] = new Dictionary<string, object?>
            {
                ["Value"] = new Dictionary<string, object?> { ["type"] = "string" }
            }
        };
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "ping",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function",
                        ["name"] = "lookup",
                        ["parameters"] = parameters
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Responses,
            "upstream");

        var tool = Assert.IsType<Dictionary<string, object?>>(Assert.Single(Assert.IsType<List<object?>>(request["tools"])));
        Assert.Equal(JsonSerializer.Serialize(parameters), JsonSerializer.Serialize(tool["parameters"]));
    }

    [Fact]
    public void ConvertRequest_ResponsesToolSchemaWithoutRequired_AddsEmptyRequiredForChat()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "ping",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function",
                        ["name"] = "list_mcp_resources",
                        ["description"] = "List MCP resources.",
                        ["parameters"] = new Dictionary<string, object?>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object?>
                            {
                                ["cursor"] = new Dictionary<string, object?>
                                {
                                    ["type"] = "string"
                                }
                            }
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "upstream");

        var tools = Assert.IsType<List<object?>>(request["tools"]);
        var tool = Assert.IsType<Dictionary<string, object?>>(Assert.Single(tools));
        var function = Assert.IsType<Dictionary<string, object?>>(tool["function"]);
        var parameters = Assert.IsType<Dictionary<string, object?>>(function["parameters"]);
        Assert.True(parameters.ContainsKey("required"));
        Assert.Empty(Assert.IsType<List<object?>>(parameters["required"]));
    }

    [Fact]
    public void ConvertRequest_ResponsesToolSchemaWithDefs_ExpandsRefsForChat()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "ping",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function",
                        ["name"] = "automation_update",
                        ["description"] = "Update automations.",
                        ["parameters"] = new Dictionary<string, object?>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object?>(),
                            ["oneOf"] = new List<object?>
                            {
                                new Dictionary<string, object?>
                                {
                                    ["$ref"] = "#/$defs/view"
                                },
                                new Dictionary<string, object?>
                                {
                                    ["$ref"] = "#/$defs/create"
                                }
                            },
                            ["$defs"] = new Dictionary<string, object?>
                            {
                                ["view"] = new Dictionary<string, object?>
                                {
                                    ["type"] = "object",
                                    ["properties"] = new Dictionary<string, object?>
                                    {
                                        ["id"] = new Dictionary<string, object?>
                                        {
                                            ["$ref"] = "#/$defs/stringId"
                                        }
                                    },
                                    ["required"] = new List<object?> { "id" }
                                },
                                ["create"] = new Dictionary<string, object?>
                                {
                                    ["type"] = "object",
                                    ["properties"] = new Dictionary<string, object?>
                                    {
                                        ["name"] = new Dictionary<string, object?>
                                        {
                                            ["type"] = "string"
                                        }
                                    },
                                    ["required"] = new List<object?> { "name" }
                                },
                                ["stringId"] = new Dictionary<string, object?>
                                {
                                    ["type"] = "string"
                                }
                            }
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "upstream");

        var tools = Assert.IsType<List<object?>>(request["tools"]);
        var tool = Assert.IsType<Dictionary<string, object?>>(Assert.Single(tools));
        var function = Assert.IsType<Dictionary<string, object?>>(tool["function"]);
        var parameters = Assert.IsType<Dictionary<string, object?>>(function["parameters"]);
        Assert.DoesNotContain("$ref", JsonSerializer.Serialize(parameters));
        Assert.DoesNotContain("$defs", JsonSerializer.Serialize(parameters));

        var oneOf = Assert.IsType<List<object?>>(parameters["oneOf"]);
        Assert.Equal(2, oneOf.Count);

        var viewBranch = Assert.IsType<Dictionary<string, object?>>(oneOf[0]);
        var viewProps = Assert.IsType<Dictionary<string, object?>>(viewBranch["properties"]);
        Assert.Equal(
            "string",
            Assert.IsType<Dictionary<string, object?>>(viewProps["id"])["type"]);
    }

    [Fact]
    public void ConvertRequest_ResponsesToolSchemaWithEmptyStringEnum_SanitizesForChat()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "ping",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function",
                        ["name"] = "format_text",
                        ["description"] = "Format text.",
                        ["parameters"] = new Dictionary<string, object?>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object?>
                            {
                                ["formatting"] = new Dictionary<string, object?>
                                {
                                    ["type"] = "object",
                                    ["properties"] = new Dictionary<string, object?>
                                    {
                                        ["link"] = new Dictionary<string, object?>
                                        {
                                            ["anyOf"] = new List<object?>
                                            {
                                                new Dictionary<string, object?>
                                                {
                                                    ["type"] = "string",
                                                    ["enum"] = new List<object?> { string.Empty }
                                                },
                                                new Dictionary<string, object?>
                                                {
                                                    ["type"] = "string"
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "upstream");

        var serialized = JsonSerializer.Serialize(request["tools"]);
        Assert.DoesNotContain("\"enum\":[\"\"]", serialized);
        Assert.Contains("\"link\":{\"type\":\"string\"}", serialized);
    }

    [Fact]
    public void ConvertRequest_ChatToolSchemaWithEmptyStringEnum_SanitizesForChat()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["messages"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["role"] = "user",
                        ["content"] = "ping"
                    }
                },
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function",
                        ["function"] = new Dictionary<string, object?>
                        {
                            ["name"] = "format_text",
                            ["parameters"] = EmptyStringEnumParameters()
                        }
                    }
                }
            },
            ProtocolConverter.Chat,
            ProtocolConverter.Chat,
            "upstream");

        var serialized = JsonSerializer.Serialize(request["tools"]);
        Assert.DoesNotContain("\"enum\":[\"\"]", serialized);
        Assert.Contains("\"link\":{\"type\":\"string\"}", serialized);
    }

    [Fact]
    public void ConvertRequest_ResponsesToolSchemaWithEmptyStringEnum_SanitizesForMessages()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "ping",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function",
                        ["name"] = "format_text",
                        ["parameters"] = EmptyStringEnumParameters()
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "upstream");

        var serialized = JsonSerializer.Serialize(request["tools"]);
        Assert.DoesNotContain("\"enum\":[\"\"]", serialized);
        Assert.Contains("\"link\":{\"type\":\"string\"}", serialized);
    }

    [Fact]
    public void ConvertRequest_ResponsesToMessages_DropsUnsupportedMetadataAndPreservesSharedParams()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["instructions"] = "system prompt",
                ["input"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["role"] = "user",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "input_text",
                                ["text"] = "hello"
                            }
                        }
                    }
                },
                ["include"] = new List<object?> { "reasoning.encrypted_content" },
                ["text"] = new Dictionary<string, object?> { ["verbosity"] = "low" },
                ["service_tier"] = "priority",
                ["client_metadata"] = new Dictionary<string, object?> { ["thread_id"] = "thread_123" },
                ["prompt_cache_key"] = "cache-key",
                ["store"] = true,
                ["stream"] = true,
                ["temperature"] = 0.2,
                ["max_output_tokens"] = 128
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "upstream");

        Assert.Equal("upstream", request["model"]);
        Assert.Equal("system prompt", request["system"]);
        Assert.True(request.ContainsKey("messages"));
        Assert.True(request.ContainsKey("stream"));
        Assert.True(request.ContainsKey("temperature"));
        Assert.Equal(128, request["max_tokens"]);
        Assert.Equal("priority", request["service_tier"]);

        Assert.False(request.ContainsKey("include"));
        Assert.False(request.ContainsKey("reasoning"));
        Assert.False(request.ContainsKey("text"));
        Assert.False(request.ContainsKey("previous_response_id"));
        Assert.False(request.ContainsKey("client_metadata"));
        Assert.False(request.ContainsKey("parallel_tool_calls"));
        Assert.False(request.ContainsKey("prompt_cache_key"));
       Assert.False(request.ContainsKey("store"));
   }

    [Fact]
    public void ConvertRequest_ResponsesAdditionalToolsOnly_ConvertsToolsForMessages()
    {
        // Reproduces gpt-5.6-sol / Codex: tools live in input additional_tools, not top-level tools.
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "additional_tools",
                        ["role"] = "developer",
                        ["tools"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "custom",
                                ["name"] = "exec",
                                ["description"] = "Run JavaScript in a sandbox.",
                                ["format"] = new Dictionary<string, object?>
                                {
                                    ["type"] = "grammar",
                                    ["syntax"] = "lark",
                                    ["definition"] = "start: SOURCE\nSOURCE: /.+/s"
                                }
                            },
                            new Dictionary<string, object?>
                            {
                                ["type"] = "tool_search",
                                ["execution"] = "client",
                                ["description"] = "Search deferred tools.",
                                ["parameters"] = new Dictionary<string, object?>
                                {
                                    ["type"] = "object",
                                    ["properties"] = new Dictionary<string, object?>
                                    {
                                        ["query"] = new Dictionary<string, object?> { ["type"] = "string" }
                                    },
                                    ["required"] = new List<object?> { "query" }
                                }
                            }
                        }
                    },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "message",
                        ["role"] = "user",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "input_text",
                                ["text"] = "hello"
                            }
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "upstream");

        var tools = Assert.IsType<List<object?>>(request["tools"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item))
            .ToArray();
        Assert.Equal(2, tools.Length);

        var exec = Assert.Single(tools, tool => tool["name"]?.ToString() == "exec");
        var execSchema = Assert.IsType<Dictionary<string, object?>>(exec["input_schema"]);
        var execProperties = Assert.IsType<Dictionary<string, object?>>(execSchema["properties"]);
        Assert.True(execProperties.ContainsKey("input"));
        var inputProp = Assert.IsType<Dictionary<string, object?>>(execProperties["input"]);
        var inputDescription = Assert.IsType<string>(inputProp["description"]);
        Assert.Contains("grammar", inputDescription, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("lark", inputDescription, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("start: SOURCE", inputDescription, StringComparison.Ordinal);

        Assert.Contains(tools, tool => tool["name"]?.ToString() == "tool_search");

        var mappings = ProtocolConverter.BuildResponsesToolCallMappings(new Dictionary<string, object?>
        {
            ["input"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "additional_tools",
                    ["tools"] = new List<object?>
                    {
                        new Dictionary<string, object?>
                        {
                            ["type"] = "tool_search",
                            ["execution"] = "client"
                        },
                        new Dictionary<string, object?>
                        {
                            ["type"] = "custom",
                            ["name"] = "exec",
                            ["format"] = new Dictionary<string, object?>
                            {
                                ["type"] = "grammar",
                                ["syntax"] = "lark",
                                ["definition"] = "start: SOURCE"
                            }
                        }
                    }
                }
            }
        });
        Assert.True(mappings.ContainsKey("tool_search"));
        Assert.Equal("tool_search", mappings["tool_search"].NativeType);
        Assert.True(mappings.ContainsKey("exec"));
        Assert.Equal("custom", mappings["exec"].NativeType);
    }

    [Fact]
    public void ConvertResponse_MessagesToolSearchWithRequestMapping_ReturnsNativeToolCall()
    {
        var toolMappings = ProtocolConverter.BuildResponsesToolCallMappings(new Dictionary<string, object?>
        {
            ["tools"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "tool_search",
                    ["execution"] = "client",
                    ["description"] = "Search deferred tools.",
                    ["parameters"] = new Dictionary<string, object?>
                    {
                        ["type"] = "object",
                        ["properties"] = new Dictionary<string, object?>
                        {
                            ["query"] = new Dictionary<string, object?> { ["type"] = "string" }
                        },
                        ["required"] = new List<object?> { "query" }
                    }
                }
            }
        });

        var response = ProtocolConverter.ConvertResponse(
            new Dictionary<string, object?>
            {
                ["id"] = "msg_tool_search",
                ["model"] = "upstream",
                ["role"] = "assistant",
                ["content"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "tool_use",
                        ["id"] = "toolu_search",
                        ["name"] = "tool_search",
                        ["input"] = new Dictionary<string, object?>
                        {
                            ["query"] = "browser",
                            ["limit"] = 3
                        }
                    }
                },
                ["stop_reason"] = "tool_use",
                ["usage"] = new Dictionary<string, object?>
                {
                    ["input_tokens"] = 10,
                    ["output_tokens"] = 5
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "local",
            toolCallMappings: toolMappings);

        var output = Assert.IsType<List<object?>>(response["output"]);
        var item = Assert.IsType<Dictionary<string, object?>>(Assert.Single(output));
        Assert.Equal("tool_search_call", item["type"]);
        Assert.Equal("tool_search", item["name"]);
        Assert.Equal("toolu_search", item["call_id"]);
        Assert.Equal("client", item["execution"]);
        Assert.False(item.ContainsKey("input"));

        using var arguments = JsonDocument.Parse(JsonSerializer.Serialize(item["arguments"]));
        Assert.Equal(JsonValueKind.Object, arguments.RootElement.ValueKind);
        Assert.Equal("browser", arguments.RootElement.GetProperty("query").GetString());
        Assert.Equal(3, arguments.RootElement.GetProperty("limit").GetInt32());
    }

    [Fact]
    public void ConvertRequest_ResponsesToolSearchOutput_ConvertsToChatToolResult()
    {
        // Reproduces: tool_search_output is not recognized by IsResponsesToolOutputLike
        // because its type ends with "_output" (not "_call_output") and is missing from
        // ResponsesToolOutputTypes. This causes the output to become an assistant text
        // message and a "tool output missing" placeholder to be inserted.
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["role"] = "user",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "input_text",
                                ["text"] = "search tools"
                            }
                        }
                    },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "tool_search_call",
                        ["id"] = "tc_1",
                        ["call_id"] = "call_abc",
                        ["status"] = "completed",
                        ["execution"] = "client",
                        ["name"] = "tool_search",
                        ["arguments"] = new Dictionary<string, object?>
                        {
                            ["query"] = "node_repl js"
                        }
                    },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "tool_search_output",
                        ["call_id"] = "call_abc",
                        ["status"] = "completed",
                        ["execution"] = "client",
                        ["tools"] = Array.Empty<object>()
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "upstream");

        var messages = Assert.IsType<List<object?>>(request["messages"]);

        // The tool_search_call must produce an assistant message with tool_calls
        var assistantWithToolCall = messages
            .Select(m => Assert.IsType<Dictionary<string, object?>>(m))
            .FirstOrDefault(m => m.TryGetValue("role", out var r) && r?.ToString() == "assistant"
                && m.ContainsKey("tool_calls"));
        Assert.NotNull(assistantWithToolCall);

        var toolCalls = Assert.IsType<List<object?>>(assistantWithToolCall!["tool_calls"]);
        var toolCall = Assert.IsType<Dictionary<string, object?>>(Assert.Single(toolCalls));
        var function = Assert.IsType<Dictionary<string, object?>>(toolCall["function"]);
        var chatArguments = Assert.IsType<string>(function["arguments"]);
        using (var argumentsDocument = JsonDocument.Parse(chatArguments))
        {
            Assert.Equal(JsonValueKind.Object, argumentsDocument.RootElement.ValueKind);
            Assert.Equal("node_repl js", argumentsDocument.RootElement.GetProperty("query").GetString());
        }

        // The tool_search_output must produce a tool result for call_abc,
        // not a "tool output missing" placeholder.
        var toolResult = messages
            .Select(m => Assert.IsType<Dictionary<string, object?>>(m))
            .FirstOrDefault(m => m.TryGetValue("role", out var r) && r?.ToString() == "tool"
                && m.TryGetValue("tool_call_id", out var id) && id?.ToString() == "call_abc");
        Assert.NotNull(toolResult);

        var content = Assert.IsType<string>(toolResult!["content"]);
        Assert.DoesNotContain("tool output missing", content, StringComparison.Ordinal);
    }

    [Fact]
    public void ConvertRequest_ResponsesToolSearchOutput_ExposesDiscoveredNamespaceToolsToChat()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "tool_search_call",
                        ["call_id"] = "call_search",
                        ["status"] = "completed",
                        ["execution"] = "client",
                        ["arguments"] = new Dictionary<string, object?> { ["query"] = "node_repl js" }
                    },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "tool_search_output",
                        ["call_id"] = "call_search",
                        ["status"] = "completed",
                        ["execution"] = "client",
                        ["tools"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "namespace",
                                ["name"] = "mcp__node_repl",
                                ["description"] = "Node-backed tools.",
                                ["tools"] = new List<object?>
                                {
                                    new Dictionary<string, object?>
                                    {
                                        ["type"] = "function",
                                        ["name"] = "js",
                                        ["description"] = "Execute JavaScript.",
                                        ["parameters"] = new Dictionary<string, object?>
                                        {
                                            ["type"] = "object",
                                            ["properties"] = new Dictionary<string, object?>
                                            {
                                                ["code"] = new Dictionary<string, object?> { ["type"] = "string" }
                                            },
                                            ["required"] = new List<object?> { "code" },
                                            ["additionalProperties"] = false
                                        }
                                    }
                                }
                            }
                        }
                    }
                },
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "tool_search",
                        ["execution"] = "client",
                        ["parameters"] = new Dictionary<string, object?>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object?>
                            {
                                ["query"] = new Dictionary<string, object?> { ["type"] = "string" }
                            },
                            ["required"] = new List<object?> { "query" }
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "upstream");

        var tools = Assert.IsType<List<object?>>(request["tools"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item))
            .ToList();
        var discovered = Assert.Single(tools, tool =>
            Assert.IsType<Dictionary<string, object?>>(tool["function"])["name"]?.ToString() == "js");
        var function = Assert.IsType<Dictionary<string, object?>>(discovered["function"]);
        var parameters = Assert.IsType<Dictionary<string, object?>>(function["parameters"]);
        Assert.Contains("code", Assert.IsType<Dictionary<string, object?>>(parameters["properties"]));

        var messages = Assert.IsType<List<object?>>(request["messages"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item))
            .ToList();
        var toolResult = Assert.Single(messages, message => message["role"]?.ToString() == "tool");
        var content = Assert.IsType<string>(toolResult["content"]);
        using var contentJson = JsonDocument.Parse(content);
        Assert.Equal(JsonValueKind.Array, contentJson.RootElement.ValueKind);
        Assert.Equal("mcp__node_repl", contentJson.RootElement[0].GetProperty("name").GetString());
    }

    [Fact]
    public void ConvertRequest_ResponsesApplyPatchCustomTool_ExpandsForMessages()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "patch this",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "custom",
                        ["name"] = "apply_patch",
                        ["description"] = "Apply a patch."
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "upstream");

        // apply_patch is passed through as a single function tool (no expansion)
        var tools = Assert.IsType<List<object?>>(request["tools"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item))
            .ToArray();
        Assert.Single(tools);
        Assert.Equal("apply_patch", tools[0]["name"]?.ToString());
        Assert.True(tools[0].ContainsKey("input_schema"));
        Assert.False(tools[0].ContainsKey("parameters"));
    }

    [Fact]
    public void ConvertRequest_ResponsesApplyPatchGrammarTool_UsesPatchSchemaForChat()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "patch this",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "custom",
                        ["name"] = "apply_patch",
                        ["description"] = "Use the `apply_patch` tool to edit files. This is a FREEFORM tool, so do not wrap the patch in JSON.",
                        ["format"] = new Dictionary<string, object?>
                        {
                            ["type"] = "grammar",
                            ["syntax"] = "lark",
                            ["definition"] = "start: begin_patch"
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "upstream");

        var tools = Assert.IsType<List<object?>>(request["tools"]);
        var wrapper = Assert.IsType<Dictionary<string, object?>>(Assert.Single(tools));
        Assert.Equal("function", wrapper["type"]);
        var function = Assert.IsType<Dictionary<string, object?>>(wrapper["function"]);
        Assert.Equal("apply_patch", function["name"]);
        var description = Assert.IsType<string>(function["description"]);
        Assert.DoesNotContain("FREEFORM", description, StringComparison.Ordinal);
        Assert.DoesNotContain("do not wrap the patch in JSON", description, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("patch", description, StringComparison.OrdinalIgnoreCase);

        var parameters = Assert.IsType<Dictionary<string, object?>>(function["parameters"]);
        var properties = Assert.IsType<Dictionary<string, object?>>(parameters["properties"]);
        Assert.True(properties.ContainsKey("patch"));
        Assert.False(properties.ContainsKey("input"));

        var required = Assert.IsType<List<object?>>(parameters["required"]);
        Assert.Contains("patch", required);
    }

    [Fact]
    public void ConvertRequest_ResponsesNativeApplyPatchTool_UsesPatchSchemaForChat()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "patch this",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "apply_patch"
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "upstream");

        var tools = Assert.IsType<List<object?>>(request["tools"]);
        var wrapper = Assert.IsType<Dictionary<string, object?>>(Assert.Single(tools));
        Assert.Equal("function", wrapper["type"]);
        var function = Assert.IsType<Dictionary<string, object?>>(wrapper["function"]);
        Assert.Equal("apply_patch", function["name"]);

        var parameters = Assert.IsType<Dictionary<string, object?>>(function["parameters"]);
        var properties = Assert.IsType<Dictionary<string, object?>>(parameters["properties"]);
        var patchProperty = Assert.IsType<Dictionary<string, object?>>(properties["patch"]);
        Assert.Equal("string", patchProperty["type"]);
        var required = Assert.IsType<List<object?>>(parameters["required"]);
        Assert.Equal(["patch"], required.Select(item => Assert.IsType<string>(item)).ToArray());
    }

    [Fact]
    public void ConvertRequest_ResponsesApplyPatchToolChoice_MapsToChatFunctionChoice()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "patch this",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "apply_patch"
                    }
                },
                ["tool_choice"] = new Dictionary<string, object?>
                {
                    ["type"] = "apply_patch"
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "upstream");

        var toolChoice = Assert.IsType<Dictionary<string, object?>>(request["tool_choice"]);
        Assert.Equal("function", toolChoice["type"]);
        var function = Assert.IsType<Dictionary<string, object?>>(toolChoice["function"]);
        Assert.Equal("apply_patch", function["name"]);
    }

    [Fact]
    public void ConvertRequest_ResponsesLegacyApplyPatchFunctionTool_RemainsFunctionForChat()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "patch this",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function",
                        ["name"] = "apply_patch_update_file",
                        ["description"] = "Update a file with structured JSON.",
                        ["parameters"] = new Dictionary<string, object?>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object?>
                            {
                                ["path"] = new Dictionary<string, object?> { ["type"] = "string" }
                            },
                            ["required"] = new List<object?> { "path" }
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "upstream");

        var tools = Assert.IsType<List<object?>>(request["tools"]);
        var wrapper = Assert.IsType<Dictionary<string, object?>>(Assert.Single(tools));
        Assert.Equal("function", wrapper["type"]);
        var function = Assert.IsType<Dictionary<string, object?>>(wrapper["function"]);
        Assert.Equal("apply_patch_update_file", function["name"]);
        var parameters = Assert.IsType<Dictionary<string, object?>>(function["parameters"]);
        var properties = Assert.IsType<Dictionary<string, object?>>(parameters["properties"]);
        Assert.True(properties.ContainsKey("path"));
        Assert.False(properties.ContainsKey("patch"));
    }

    [Fact]
    public void ConvertRequest_ResponsesWebSearchTool_ConvertsForMessages()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "search this",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "web_search",
                        ["description"] = "Search the web."
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "upstream");

        var tool = Assert.IsType<Dictionary<string, object?>>(
            Assert.Single(Assert.IsType<List<object?>>(request["tools"])));
        Assert.Equal("web_search", tool["name"]);
        Assert.Equal("Search the web.", tool["description"]);
        var inputSchema = Assert.IsType<Dictionary<string, object?>>(tool["input_schema"]);
        var properties = Assert.IsType<Dictionary<string, object?>>(inputSchema["properties"]);
        var query = Assert.IsType<Dictionary<string, object?>>(properties["query"]);
        Assert.Equal("string", query["type"]);
    }

    [Fact]
    public void ConvertRequest_ResponsesWebSearchToolChoice_MapsToChatFunctionChoice()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "search this",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "web_search"
                    }
                },
                ["tool_choice"] = new Dictionary<string, object?>
                {
                    ["type"] = "web_search"
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "upstream");

        var toolChoice = Assert.IsType<Dictionary<string, object?>>(request["tool_choice"]);
        Assert.Equal("function", toolChoice["type"]);
        var function = Assert.IsType<Dictionary<string, object?>>(toolChoice["function"]);
        Assert.Equal("web_search", function["name"]);
    }

    [Fact]
    public void ConvertRequest_ResponsesNamespaceTool_FlattensForMessages()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "use tool",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "namespace",
                        ["name"] = "mcp__computer_use",
                        ["tools"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "function",
                                ["name"] = "click",
                                ["parameters"] = new Dictionary<string, object?>
                                {
                                    ["type"] = "object",
                                    ["properties"] = new Dictionary<string, object?>()
                                }
                            },
                            new Dictionary<string, object?>
                            {
                                ["type"] = "function",
                                ["name"] = "type_text",
                                ["parameters"] = new Dictionary<string, object?>
                                {
                                    ["type"] = "object",
                                    ["properties"] = new Dictionary<string, object?>()
                                }
                            }
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "upstream");

        var tools = Assert.IsType<List<object?>>(request["tools"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item))
            .ToArray();
        Assert.Equal(
            ["click", "type_text"],
            tools.Select(tool => tool["name"]?.ToString() ?? string.Empty).ToArray());
    }

    [Fact]
    public void ConvertRequest_ResponsesDeepNamespaceTool_FlattensRecursivelyForMessages()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "use tool",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "namespace",
                        ["name"] = "mcp__computer_use",
                        ["tools"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "namespace",
                                ["name"] = "mouse",
                                ["tools"] = new List<object?>
                                {
                                    new Dictionary<string, object?>
                                    {
                                        ["type"] = "function",
                                        ["name"] = "click",
                                        ["parameters"] = new Dictionary<string, object?>
                                        {
                                            ["type"] = "object",
                                            ["properties"] = new Dictionary<string, object?>()
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "upstream");

        var tools = Assert.IsType<List<object?>>(request["tools"])
            .Select(item => Assert.IsType<Dictionary<string, object?>>(item))
            .ToArray();
        var tool = Assert.Single(tools);
        Assert.Equal("click", tool["name"]);
    }

    [Fact]
    public void ConvertRequest_ResponsesFutureNativeToolWithInputSchema_PreservesSchemaForMessages()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = "browse this",
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "browser_action",
                        ["name"] = "open_tab",
                        ["description"] = "Open a browser tab.",
                        ["input_schema"] = new Dictionary<string, object?>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object?>
                            {
                                ["url"] = new Dictionary<string, object?>
                                {
                                    ["type"] = "string"
                                }
                            },
                            ["required"] = new List<object?> { "url" }
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "upstream");

        var tool = Assert.IsType<Dictionary<string, object?>>(
            Assert.Single(Assert.IsType<List<object?>>(request["tools"])));
        Assert.Equal("open_tab", tool["name"]);
        var inputSchema = Assert.IsType<Dictionary<string, object?>>(tool["input_schema"]);
        var properties = Assert.IsType<Dictionary<string, object?>>(inputSchema["properties"]);
        Assert.True(properties.ContainsKey("url"));
        var required = Assert.IsType<List<object?>>(inputSchema["required"]);
        Assert.Contains("url", required);
    }

    [Fact]
    public void ConvertResponse_MessagesNamespaceToolUse_RestoresNamespaceInResponses()
    {
        var response = ProtocolConverter.ConvertResponse(
            MessagesToolUseResponse(
                "toolu_click",
                "mcp__computer_use__click",
                new Dictionary<string, object?>
                {
                    ["x"] = 12,
                    ["y"] = 34
                }),
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "local");

        var output = Assert.IsType<List<object?>>(response["output"]);
        var item = output
            .Select(entry => entry as Dictionary<string, object?>)
            .FirstOrDefault(entry => (string?)entry?["type"] == "function_call");
        Assert.NotNull(item);
        Assert.Equal("click", item!["name"]);
        Assert.Equal("mcp__computer_use", item["namespace"]);
        Assert.Equal("toolu_click", item["call_id"]);

        var arguments = JsonSerializer.Deserialize<Dictionary<string, int>>(Assert.IsType<string>(item["arguments"]));
        Assert.NotNull(arguments);
        Assert.Equal(12, arguments["x"]);
        Assert.Equal(34, arguments["y"]);
    }

    [Fact]
    public void ConvertResponse_MessagesDeepNamespaceToolUse_RestoresFullNamespaceInResponses()
    {
        var response = ProtocolConverter.ConvertResponse(
            MessagesToolUseResponse(
                "toolu_click",
                "mcp__computer_use__mouse__click",
                new Dictionary<string, object?>
                {
                    ["x"] = 12,
                    ["y"] = 34
                }),
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "local");

        var output = Assert.IsType<List<object?>>(response["output"]);
        var item = output
            .Select(entry => entry as Dictionary<string, object?>)
            .FirstOrDefault(entry => (string?)entry?["type"] == "function_call");
        Assert.NotNull(item);
        Assert.Equal("click", item!["name"]);
        Assert.Equal("mcp__computer_use__mouse", item["namespace"]);
    }

    [Fact]
    public void ConvertResponse_ResponsesFutureNativeToolCall_ConvertsToMessagesToolUse()
    {
        var response = ProtocolConverter.ConvertResponse(
            new Dictionary<string, object?>
            {
                ["id"] = "resp_future_tool",
                ["model"] = "upstream-model",
                ["output"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "browser_action_call",
                        ["call_id"] = "call_browser",
                        ["name"] = "open_tab",
                        ["arguments"] = new Dictionary<string, object?>
                        {
                            ["url"] = "https://example.com"
                        }
                    }
                },
                ["usage"] = new Dictionary<string, object?>
                {
                    ["input_tokens"] = 1,
                    ["output_tokens"] = 1
                }
            },
            ProtocolConverter.Messages,
            ProtocolConverter.Responses,
            "local-model");

        var content = Assert.IsType<List<object?>>(response["content"]);
        var toolUse = Assert.IsType<Dictionary<string, object?>>(Assert.Single(content));
        Assert.Equal("tool_use", toolUse["type"]);
        Assert.Equal("call_browser", toolUse["id"]);
        Assert.Equal("open_tab", toolUse["name"]);
        var input = Assert.IsType<Dictionary<string, object?>>(toolUse["input"]);
        Assert.Equal("https://example.com", input["url"]);
    }

    [Fact]
    public void ConvertRequest_ResponsesFutureNativeToolInputItems_ConvertToMessagesToolCallAndResult()
    {
        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "message",
                        ["role"] = "user",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "input_text",
                                ["text"] = "open this page"
                            }
                        }
                    },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "browser_action_call",
                        ["call_id"] = "call_browser",
                        ["name"] = "open_tab",
                        ["input"] = new Dictionary<string, object?>
                        {
                            ["url"] = "https://example.com"
                        }
                    },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "browser_action_call_output",
                        ["call_id"] = "call_browser",
                        ["output"] = "opened"
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "upstream");

        var messages = Assert.IsType<List<object?>>(request["messages"]);
        Assert.Equal(3, messages.Count);

        var assistant = Assert.IsType<Dictionary<string, object?>>(messages[1]);
        Assert.Equal("assistant", assistant["role"]);
        var assistantContent = Assert.IsType<List<object?>>(assistant["content"]);
        var toolUse = Assert.IsType<Dictionary<string, object?>>(Assert.Single(assistantContent));
        Assert.Equal("tool_use", toolUse["type"]);
        Assert.Equal("call_browser", toolUse["id"]);
        Assert.Equal("open_tab", toolUse["name"]);
        var toolUseInput = Assert.IsType<Dictionary<string, object?>>(toolUse["input"]);
        Assert.Equal("https://example.com", toolUseInput["url"]);

        var toolMessage = Assert.IsType<Dictionary<string, object?>>(messages[2]);
        Assert.Equal("user", toolMessage["role"]);
        var toolResultContent = Assert.IsType<List<object?>>(toolMessage["content"]);
        var toolResult = Assert.IsType<Dictionary<string, object?>>(Assert.Single(toolResultContent));
        Assert.Equal("tool_result", toolResult["type"]);
        Assert.Equal("call_browser", toolResult["tool_use_id"]);
        Assert.Equal("opened", toolResult["content"]);
    }

    [Fact]
    public void ConvertResponse_MessagesLegacyApplyPatchToolUse_PassesThroughAsFunctionCall()
    {
        var response = ProtocolConverter.ConvertResponse(
            MessagesToolUseResponse(
                "toolu_patch",
                "apply_patch_update_file",
                new Dictionary<string, object?>
                {
                    ["path"] = "data.json",
                    ["hunks"] = new List<object?>
                    {
                        new Dictionary<string, object?>
                        {
                            ["lines"] = new List<object?>
                            {
                                new Dictionary<string, object?> { ["op"] = "remove", ["text"] = "old" },
                                new Dictionary<string, object?> { ["op"] = "add", ["text"] = "new" }
                            }
                        }
                    }
                }),
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "local");

        var output = Assert.IsType<List<object?>>(response["output"]);
        var item = output
            .Select(entry => entry as Dictionary<string, object?>)
            .FirstOrDefault(entry => (string?)entry?["type"] == "function_call");
        Assert.NotNull(item);
        Assert.Equal("apply_patch_update_file", item!["name"]);
        Assert.Equal("toolu_patch", item["call_id"]);

        // 历史兼容 apply_patch_* 工具仍按普通 function_call arguments 透传
        var arguments = JsonSerializer.Deserialize<Dictionary<string, object?>>(Assert.IsType<string>(item["arguments"]));
        Assert.NotNull(arguments);
        Assert.Equal("data.json", arguments!["path"]?.ToString());
        Assert.DoesNotContain("cmd", arguments.Keys);
        Assert.DoesNotContain("OPENCODEX_PATCH", Assert.IsType<string>(item["arguments"]));
    }

    [Fact]
    public async Task WebSearchContinuation_MessagesUpstream_RemovesRequiredToolChoiceBeforeFinalAnswer()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-web-search-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using (var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            db.Database.Migrate();
            db.WebSearchSettings.Add(new WebSearchSettings
            {
                Mode = WebSearchModes.Simulate,
                KeyUsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            db.TavilyKeys.Add(new TavilyKey
            {
                Position = 0,
                Provider = "tavily",
                ApiKey = "test-key",
                Enabled = true,
                UsageCount = 0,
                UsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            await db.SaveChangesAsync();
        }

        var upstream = new RecordingUpstreamClient(
            MessagesToolUseResponse(
                "call_web",
                "web_search",
                new Dictionary<string, object?>
                {
                    ["query"] = "OpenAI"
                }),
            MessagesTextResponse("final answer"));
        var wsContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        using var simulator = new WebSearchProxyHarness(
            upstream,
            new SuccessfulWebSearchClient(),
            new EfRepository<WebSearchSettings>(wsContext),
            new EfRepository<TavilyKey>(wsContext));
        var result = await simulator.RunAsync(
            new Dictionary<string, object?>
            {
                ["id"] = "messages",
                ["type"] = ProtocolConverter.Messages
            },
            new Dictionary<string, object?>
            {
                ["model"] = "upstream",
                ["messages"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["role"] = "user",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "text",
                                ["text"] = "search"
                            }
                        }
                    }
                },
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["name"] = "web_search",
                        ["description"] = "Search the web.",
                        ["input_schema"] = new Dictionary<string, object?>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object?>()
                        }
                    }
                },
                ["tool_choice"] = "required"
            },
            new Dictionary<string, object?>
            {
                ["tools"] = new List<object?> { new Dictionary<string, object?> { ["type"] = "web_search" } },
                ["max_tool_calls"] = 2
            },
            "public-model",
            120,
            CancellationToken.None);

        Assert.Equal(2, upstream.Requests.Count);
        Assert.False(upstream.Requests[1].ContainsKey("tool_choice"));

        var secondMessages = Assert.IsType<List<object?>>(upstream.Requests[1]["messages"]);
        Assert.Equal(3, secondMessages.Count);
        var assistantMessage = Assert.IsType<Dictionary<string, object?>>(secondMessages[1]);
        Assert.Equal("assistant", assistantMessage["role"]);
        var assistantContent = Assert.IsType<List<object?>>(assistantMessage["content"]);
        var toolUse = Assert.IsType<Dictionary<string, object?>>(Assert.Single(assistantContent));
        Assert.Equal("tool_use", toolUse["type"]);
        Assert.Equal("call_web", toolUse["id"]);

        var toolResultMessage = Assert.IsType<Dictionary<string, object?>>(secondMessages[2]);
        Assert.Equal("user", toolResultMessage["role"]);
        var toolResultContent = Assert.IsType<List<object?>>(toolResultMessage["content"]);
        var toolResult = Assert.IsType<Dictionary<string, object?>>(Assert.Single(toolResultContent));
        Assert.Equal("tool_result", toolResult["type"]);
        Assert.Equal("call_web", toolResult["tool_use_id"]);

        var output = Assert.IsType<List<object?>>(result.ResponsePayload["output"]);
        Assert.Contains(output, item =>
            item is Dictionary<string, object?> entry && (string?)entry["type"] == "web_search_call");
        Assert.Contains(output, item =>
            item is Dictionary<string, object?> entry && (string?)entry["type"] == "message");
        Assert.DoesNotContain(output, item =>
            item is Dictionary<string, object?> entry && (string?)entry["type"] == "function_call");
    }

    [Fact]
    public async Task WebSearchContinuation_MessagesUpstream_PreservesNamespaceToolAfterSearch()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-web-search-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using (var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            db.Database.Migrate();
            db.WebSearchSettings.Add(new WebSearchSettings
            {
                Mode = WebSearchModes.Simulate,
                KeyUsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            db.TavilyKeys.Add(new TavilyKey
            {
                Position = 0,
                Provider = "tavily",
                ApiKey = "test-key",
                Enabled = true,
                UsageCount = 0,
                UsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            await db.SaveChangesAsync();
        }

        var upstream = new RecordingUpstreamClient(
            MessagesToolUseResponse(
                "call_web",
                "web_search",
                new Dictionary<string, object?>
                {
                    ["query"] = "OpenAI"
                }),
            MessagesToolUseResponse(
                "toolu_click",
                "click",
                new Dictionary<string, object?>
                {
                    ["x"] = 12,
                    ["y"] = 34
                }));
        var wsContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        using var simulator = new WebSearchProxyHarness(
            upstream,
            new SuccessfulWebSearchClient(),
            new EfRepository<WebSearchSettings>(wsContext),
            new EfRepository<TavilyKey>(wsContext));
        var result = await simulator.RunAsync(
            new Dictionary<string, object?>
            {
                ["id"] = "messages",
                ["type"] = ProtocolConverter.Messages
            },
            new Dictionary<string, object?>
            {
                ["model"] = "upstream",
                ["messages"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["role"] = "user",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "text",
                                ["text"] = "search then click"
                            }
                        }
                    }
                },
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["name"] = "web_search",
                        ["description"] = "Search the web.",
                        ["input_schema"] = new Dictionary<string, object?>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object?>()
                        }
                    },
                    new Dictionary<string, object?>
                    {
                        ["name"] = "click",
                        ["description"] = "Click.",
                        ["input_schema"] = new Dictionary<string, object?>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object?>()
                        }
                    }
                },
                ["tool_choice"] = "required"
            },
            new Dictionary<string, object?>
            {
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["type"] = "web_search" },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "namespace",
                        ["name"] = "mcp__computer_use",
                        ["tools"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "function",
                                ["name"] = "click",
                                ["parameters"] = new Dictionary<string, object?>
                                {
                                    ["type"] = "object",
                                    ["properties"] = new Dictionary<string, object?>()
                                }
                            }
                        }
                    }
                },
                ["max_tool_calls"] = 2
            },
            "public-model",
            120,
            CancellationToken.None);

        Assert.Equal(2, upstream.Requests.Count);
        var secondMessages = Assert.IsType<List<object?>>(upstream.Requests[1]["messages"]);
        Assert.Equal(3, secondMessages.Count);

        var output = Assert.IsType<List<object?>>(result.ResponsePayload["output"]);
        Assert.Contains(output, item =>
            item is Dictionary<string, object?> entry && (string?)entry["type"] == "web_search_call");
        var functionCall = output
            .Select(item => item as Dictionary<string, object?>)
            .FirstOrDefault(entry => (string?)entry?["type"] == "function_call");
        Assert.NotNull(functionCall);
        Assert.Equal("click", functionCall!["name"]);
        Assert.Equal("mcp__computer_use", functionCall["namespace"]);
        Assert.DoesNotContain(output, item =>
            item is Dictionary<string, object?> entry
            && (string?)entry["type"] == "function_call"
            && (string?)entry["name"] == "web_search");
    }

    [Fact]
    public void ConvertResponse_ChatLegacyApplyPatchProxy_PassesThroughAsFunctionCall()
    {
        var response = ProtocolConverter.ConvertResponse(
            new Dictionary<string, object?>
            {
                ["id"] = "chatcmpl_patch",
                ["model"] = "upstream",
                ["choices"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["message"] = new Dictionary<string, object?>
                        {
                            ["role"] = "assistant",
                            ["content"] = string.Empty,
                            ["tool_calls"] = new List<object?>
                            {
                                new Dictionary<string, object?>
                                {
                                    ["id"] = "call_patch",
                                    ["type"] = "function",
                                    ["function"] = new Dictionary<string, object?>
                                    {
                                        ["name"] = "apply_patch_update_file",
                                        ["arguments"] = JsonSerializer.Serialize(new
                                        {
                                            path = "data.json",
                                            hunks = new[]
                                            {
                                                new
                                                {
                                                    lines = new object[]
                                                    {
                                                        new { op = "remove", text = "old" },
                                                        new { op = "add", text = "new" }
                                                    }
                                                }
                                            }
                                        })
                                    }
                                }
                            }
                        },
                        ["finish_reason"] = "tool_calls"
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "local");

        var output = Assert.IsType<List<object?>>(response["output"]);
        var item = Assert.IsType<Dictionary<string, object?>>(output[0]);
        Assert.Equal("function_call", item["type"]);
        Assert.Equal("apply_patch_update_file", item["name"]);
        Assert.Equal("call_patch", item["call_id"]);
        var arguments = JsonSerializer.Deserialize<Dictionary<string, object?>>(Assert.IsType<string>(item["arguments"]));
        Assert.NotNull(arguments);
        Assert.Equal("data.json", arguments!["path"]?.ToString());
        Assert.DoesNotContain("cmd", arguments.Keys);
        Assert.DoesNotContain("OPENCODEX_PATCH", Assert.IsType<string>(item["arguments"]));
    }

    [Fact]
    public void ConvertResponse_ChatApplyPatchText_ReturnsCustomToolCall()
    {
        const string patch = """
                             *** Begin Patch
                             *** Add File: cli_patch_probe.txt
                             +OK
                             *** End Patch
                             """;

        var response = ProtocolConverter.ConvertResponse(
            new Dictionary<string, object?>
            {
                ["id"] = "chatcmpl_patch",
                ["model"] = "upstream",
                ["choices"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["message"] = new Dictionary<string, object?>
                        {
                            ["role"] = "assistant",
                            ["content"] = string.Empty,
                            ["tool_calls"] = new List<object?>
                            {
                                new Dictionary<string, object?>
                                {
                                    ["id"] = "call_patch",
                                    ["type"] = "function",
                                    ["function"] = new Dictionary<string, object?>
                                    {
                                        ["name"] = "apply_patch",
                                        ["arguments"] = JsonSerializer.Serialize(new { patch })
                                    }
                                }
                            }
                        },
                        ["finish_reason"] = "tool_calls"
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "local");

        var output = Assert.IsType<List<object?>>(response["output"]);
        var item = Assert.IsType<Dictionary<string, object?>>(output[0]);
        Assert.Equal("custom_tool_call", item["type"]);
        Assert.Equal("apply_patch", item["name"]);
        Assert.Equal("call_patch", item["call_id"]);
        var input = Assert.IsType<string>(item["input"]);
        Assert.StartsWith("*** Begin Patch", input, StringComparison.Ordinal);
        Assert.Contains("*** Add File: cli_patch_probe.txt", input, StringComparison.Ordinal);
        Assert.Contains("+OK", input, StringComparison.Ordinal);
        Assert.False(input.StartsWith("{", StringComparison.Ordinal));
        Assert.DoesNotContain("\"cmd\"", input, StringComparison.Ordinal);
    }

    [Fact]
    public void ConvertResponse_ChatToolSearchWithRequestMapping_ReturnsNativeToolCall()
    {
        var toolMappings = ProtocolConverter.BuildResponsesToolCallMappings(new Dictionary<string, object?>
        {
            ["tools"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "tool_search",
                    ["execution"] = "client",
                    ["description"] = "Search deferred tools.",
                    ["parameters"] = new Dictionary<string, object?>
                    {
                        ["type"] = "object",
                        ["properties"] = new Dictionary<string, object?>
                        {
                            ["query"] = new Dictionary<string, object?>
                            {
                                ["type"] = "string"
                            }
                        },
                        ["required"] = new List<object?> { "query" }
                    }
                }
            }
        });

        var response = ProtocolConverter.ConvertResponse(
            new Dictionary<string, object?>
            {
                ["id"] = "chatcmpl_tool_search",
                ["model"] = "upstream",
                ["choices"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["message"] = new Dictionary<string, object?>
                        {
                            ["role"] = "assistant",
                            ["content"] = string.Empty,
                            ["tool_calls"] = new List<object?>
                            {
                                new Dictionary<string, object?>
                                {
                                    ["id"] = "call_search",
                                    ["type"] = "function",
                                    ["function"] = new Dictionary<string, object?>
                                    {
                                        ["name"] = "tool_search",
                                        ["arguments"] = JsonSerializer.Serialize(new
                                        {
                                            query = "browser",
                                            limit = 3
                                        })
                                    }
                                }
                            }
                        },
                        ["finish_reason"] = "tool_calls"
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "local",
            toolCallMappings: toolMappings);

        var output = Assert.IsType<List<object?>>(response["output"]);
        var item = Assert.IsType<Dictionary<string, object?>>(Assert.Single(output));
        Assert.Equal("tool_search_call", item["type"]);
        Assert.Equal("tool_search", item["name"]);
        Assert.Equal("call_search", item["call_id"]);
        Assert.Equal("client", item["execution"]);
        Assert.False(item.ContainsKey("input"));

        using var arguments = JsonDocument.Parse(JsonSerializer.Serialize(item["arguments"]));
        Assert.Equal(JsonValueKind.Object, arguments.RootElement.ValueKind);
        Assert.Equal("browser", arguments.RootElement.GetProperty("query").GetString());
        Assert.Equal(3, arguments.RootElement.GetProperty("limit").GetInt32());
    }

    [Fact]
    public void ConvertResponse_ChatWebSearchWithRequestMapping_ReturnsWebSearchCall()
    {
        var toolMappings = ProtocolConverter.BuildResponsesToolCallMappings(new Dictionary<string, object?>
        {
            ["tools"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "web_search"
                }
            }
        });

        var response = ProtocolConverter.ConvertResponse(
            new Dictionary<string, object?>
            {
                ["id"] = "chatcmpl_web_search",
                ["model"] = "upstream",
                ["choices"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["message"] = new Dictionary<string, object?>
                        {
                            ["role"] = "assistant",
                            ["content"] = string.Empty,
                            ["tool_calls"] = new List<object?>
                            {
                                new Dictionary<string, object?>
                                {
                                    ["id"] = "call_web",
                                    ["type"] = "function",
                                    ["function"] = new Dictionary<string, object?>
                                    {
                                        ["name"] = "web_search",
                                        ["arguments"] = JsonSerializer.Serialize(new
                                        {
                                            query = "OpenAI"
                                        })
                                    }
                                }
                            }
                        },
                        ["finish_reason"] = "tool_calls"
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "local",
            toolCallMappings: toolMappings);

        var output = Assert.IsType<List<object?>>(response["output"]);
        var item = Assert.IsType<Dictionary<string, object?>>(Assert.Single(output));
        Assert.Equal("web_search_call", item["type"]);
        Assert.Equal("completed", item["status"]);
        Assert.False(item.ContainsKey("name"));
        Assert.False(item.ContainsKey("arguments"));
        Assert.False(item.ContainsKey("input"));
        var action = Assert.IsType<Dictionary<string, object?>>(item["action"]);
        Assert.Equal("search", action["type"]);
        Assert.Equal("OpenAI", action["query"]);
    }


    [Fact]
    public void ConvertResponse_ChatApplyPatchToolCall_ReturnsCustomToolCallInputToClient()
    {
        var response = ProtocolConverter.ConvertResponse(
            new Dictionary<string, object?>
            {
                ["id"] = "chatcmpl_freeform",
                ["model"] = "upstream",
                ["choices"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["message"] = new Dictionary<string, object?>
                        {
                            ["role"] = "assistant",
                            ["content"] = string.Empty,
                            ["tool_calls"] = new List<object?>
                            {
                                new Dictionary<string, object?>
                                {
                                    ["id"] = "call_freeform",
                                    ["type"] = "function",
                                    ["function"] = new Dictionary<string, object?>
                                    {
                                        ["name"] = "apply_patch",
                                        ["arguments"] = JsonSerializer.Serialize(new
                                        {
                                            patch = "*** Begin Patch\n*** Add File: test.txt\n+hello\n*** End Patch"
                                        })
                                    }
                                }
                            }
                        },
                        ["finish_reason"] = "tool_calls"
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Chat,
            "local");

        var output = Assert.IsType<List<object?>>(response["output"]);
        var item = Assert.IsType<Dictionary<string, object?>>(output[0]);
        Assert.Equal("custom_tool_call", item["type"]);
        Assert.Equal("apply_patch", item["name"]);
        var input = Assert.IsType<string>(item["input"]);

        Assert.StartsWith("*** Begin Patch", input, StringComparison.Ordinal);
        Assert.Contains("*** Add File: test.txt", input, StringComparison.Ordinal);
        Assert.Contains("+hello", input, StringComparison.Ordinal);
        Assert.Contains("*** End Patch", input, StringComparison.Ordinal);

        Assert.False(input.StartsWith("{", StringComparison.Ordinal));
        Assert.DoesNotContain("\"patch\"", input, StringComparison.Ordinal);
    }

    [Fact]
    public void ConvertRequest_ResponsesApplyPatchHistory_PreservesMultiTurnToolCallsAndResults()
    {
        const string failedOutput =
            "apply_patch verification failed: Failed to find expected lines in notes.txt:\nold";
        const string successOutput = "Success. Updated the following files:\nM notes.txt";

        var request = ProtocolConverter.ConvertRequest(
            new Dictionary<string, object?>
            {
                ["model"] = "local",
                ["input"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "message",
                        ["role"] = "user",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "input_text",
                                ["text"] = "请修一下 notes.txt"
                            }
                        }
                    },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "custom_tool_call",
                        ["call_id"] = "call_patch_1",
                        ["name"] = "apply_patch",
                        ["input"] = "*** Begin Patch\n*** Update File: notes.txt\n@@\n-old\n+new\n*** End Patch"
                    },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function_call_output",
                        ["call_id"] = "call_patch_1",
                        ["output"] = failedOutput
                    },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function_call",
                        ["call_id"] = "call_patch_2",
                        ["name"] = "apply_patch",
                        ["arguments"] = new Dictionary<string, object?>
                        {
                            ["patch"] = "*** Begin Patch\n*** Update File: notes.txt\n@@\n-old line\n+new line\n*** End Patch"
                        }
                    },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function_call_output",
                        ["call_id"] = "call_patch_2",
                        ["output"] = successOutput
                    },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "message",
                        ["role"] = "assistant",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "output_text",
                                ["text"] = "已经重新尝试并修好了。"
                            }
                        }
                    }
                }
            },
            ProtocolConverter.Responses,
            ProtocolConverter.Messages,
            "upstream");

        var messages = Assert.IsType<List<object?>>(request["messages"]);
        Assert.Equal(6, messages.Count);

        var firstToolCallMessage = Assert.IsType<Dictionary<string, object?>>(messages[1]);
        Assert.Equal("assistant", firstToolCallMessage["role"]);
        var firstAssistantContent = Assert.IsType<List<object?>>(firstToolCallMessage["content"]);
        var firstToolCall = Assert.IsType<Dictionary<string, object?>>(Assert.Single(firstAssistantContent));
        Assert.Equal("tool_use", firstToolCall["type"]);
        Assert.Equal("call_patch_1", firstToolCall["id"]);
        Assert.Equal("apply_patch", firstToolCall["name"]);
        var firstInput = Assert.IsType<Dictionary<string, object?>>(firstToolCall["input"]);
        var firstArguments = JsonSerializer.Serialize(firstInput);
        Assert.Contains("\"patch\":\"*** Begin Patch", firstArguments, StringComparison.Ordinal);
        Assert.DoesNotContain("cmd", firstArguments, StringComparison.Ordinal);
        Assert.DoesNotContain("OPENCODEX_PATCH", firstArguments, StringComparison.Ordinal);

        var firstToolResultMessage = Assert.IsType<Dictionary<string, object?>>(messages[2]);
        Assert.Equal("user", firstToolResultMessage["role"]);
        var firstToolResultContent = Assert.IsType<List<object?>>(firstToolResultMessage["content"]);
        var firstToolResult = Assert.IsType<Dictionary<string, object?>>(Assert.Single(firstToolResultContent));
        Assert.Equal("tool_result", firstToolResult["type"]);
        Assert.Equal("call_patch_1", firstToolResult["tool_use_id"]);
        Assert.Equal(failedOutput, firstToolResult["content"]);

        var secondToolCallMessage = Assert.IsType<Dictionary<string, object?>>(messages[3]);
        Assert.Equal("assistant", secondToolCallMessage["role"]);
        var secondAssistantContent = Assert.IsType<List<object?>>(secondToolCallMessage["content"]);
        var secondToolCall = Assert.IsType<Dictionary<string, object?>>(Assert.Single(secondAssistantContent));
        Assert.Equal("tool_use", secondToolCall["type"]);
        Assert.Equal("call_patch_2", secondToolCall["id"]);
        Assert.Equal("apply_patch", secondToolCall["name"]);
        var secondInput = Assert.IsType<Dictionary<string, object?>>(secondToolCall["input"]);
        var secondArguments = JsonSerializer.Serialize(secondInput);
        Assert.Contains("\"patch\":\"*** Begin Patch", secondArguments, StringComparison.Ordinal);
        Assert.DoesNotContain("cmd", secondArguments, StringComparison.Ordinal);
        Assert.DoesNotContain("OPENCODEX_PATCH", secondArguments, StringComparison.Ordinal);

        var secondToolResultMessage = Assert.IsType<Dictionary<string, object?>>(messages[4]);
        Assert.Equal("user", secondToolResultMessage["role"]);
        var secondToolResultContent = Assert.IsType<List<object?>>(secondToolResultMessage["content"]);
        var secondToolResult = Assert.IsType<Dictionary<string, object?>>(Assert.Single(secondToolResultContent));
        Assert.Equal("tool_result", secondToolResult["type"]);
        Assert.Equal("call_patch_2", secondToolResult["tool_use_id"]);
        Assert.Equal(successOutput, secondToolResult["content"]);

        var finalAssistantMessage = Assert.IsType<Dictionary<string, object?>>(messages[5]);
        Assert.Equal("assistant", finalAssistantMessage["role"]);
        var finalAssistantContent = Assert.IsType<List<object?>>(finalAssistantMessage["content"]);
        var finalText = Assert.IsType<Dictionary<string, object?>>(Assert.Single(finalAssistantContent));
        Assert.Equal("text", finalText["type"]);
        Assert.Equal("已经重新尝试并修好了。", finalText["text"]);
    }

    [Fact]
    public async Task ChatToResponsesEvents_ApplyPatchProxy_StreamsCustomToolCallInput()
    {
        const string patch = "*** Begin Patch\n*** Add File: cli_patch_probe.txt\n+OK\n*** End Patch";
        var firstChunk = new Dictionary<string, object?>
        {
            ["id"] = "chatcmpl_tool",
            ["object"] = "chat.completion.chunk",
            ["created"] = 1,
            ["model"] = "upstream",
            ["choices"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["index"] = 0,
                    ["delta"] = new Dictionary<string, object?>
                    {
                        ["role"] = "assistant",
                        ["tool_calls"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["index"] = 0,
                                ["id"] = "call_patch",
                                ["type"] = "function",
                                ["function"] = new Dictionary<string, object?>
                                {
                                    ["name"] = "apply_patch",
                                    ["arguments"] = JsonSerializer.Serialize(new { patch })
                                }
                            }
                        }
                    },
                    ["finish_reason"] = null
                }
            }
        };
        var lines = ToAsyncLines(
        [
            $"data: {JsonSerializer.Serialize(firstChunk)}\n",
            "\n",
            "data: {\"id\":\"chatcmpl_tool\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"upstream\",\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"tool_calls\"}]}\n",
            "\n",
            "data: [DONE]\n",
            "\n"
        ]);
        var converted = new ConvertedStreamResult();
        var events = new List<string>();
        await foreach (var line in SseStreamConverter.ChatToResponsesEvents(
            lines,
            "local",
            converted,
            CancellationToken.None))
        {
            events.Add(line);
        }

        var body = string.Concat(events);
        Assert.Contains("\"type\":\"custom_tool_call\"", body);
        Assert.Contains("\"name\":\"apply_patch\"", body);
        Assert.Contains("response.custom_tool_call_input.delta", body);
        Assert.DoesNotContain("response.function_call_arguments.delta", body);
        Assert.DoesNotContain("OPENCODEX_PATCH", body);
    }

    [Fact]
    public async Task WebSearchContinuation_RemovesRequiredToolChoiceBeforeFinalAnswer()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-web-search-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using (var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            db.Database.Migrate();
            db.WebSearchSettings.Add(new WebSearchSettings
            {
                Mode = WebSearchModes.Simulate,
                KeyUsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            db.TavilyKeys.Add(new TavilyKey
            {
                Position = 0,
                Provider = "tavily",
                ApiKey = "test-key",
                Enabled = true,
                UsageCount = 0,
                UsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            await db.SaveChangesAsync();
        }

        var upstream = new RecordingUpstreamClient(
            ChatToolResponse("call_web", "web_search", "{\"query\":\"OpenAI\"}"),
            ChatTextResponse("final answer"));
        var wsContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        using var simulator = new WebSearchProxyHarness(
            upstream,
            new SuccessfulWebSearchClient(),
            new EfRepository<WebSearchSettings>(wsContext),
            new EfRepository<TavilyKey>(wsContext));
        var result = await simulator.RunAsync(
            new Dictionary<string, object?>
            {
                ["id"] = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
                ["type"] = ProtocolConverter.Chat
            },
            new Dictionary<string, object?>
            {
                ["model"] = "upstream",
                ["messages"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["role"] = "user", ["content"] = "search" }
                },
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function",
                        ["function"] = new Dictionary<string, object?>
                        {
                            ["name"] = "web_search",
                            ["parameters"] = new Dictionary<string, object?>()
                        }
                    }
                },
                ["tool_choice"] = "required"
            },
            new Dictionary<string, object?>
            {
                ["tools"] = new List<object?> { new Dictionary<string, object?> { ["type"] = "web_search" } },
                ["max_tool_calls"] = 2
            },
            "public-model",
            120,
            CancellationToken.None);

        Assert.Equal(2, upstream.Requests.Count);
        Assert.False(upstream.Requests[1].ContainsKey("tool_choice"));
        var output = Assert.IsType<List<object?>>(result.ResponsePayload["output"]);
        Assert.Contains(output, item => item is Dictionary<string, object?> entry && (string?)entry["type"] == "message");
    }

    [Fact]
    public void WebSearchDisabled_PreservesClientFunctionWithSameName()
    {
        var payload = new Dictionary<string, object?>
        {
            ["tools"] = new List<object?>
            {
                new Dictionary<string, object?> { ["type"] = "web_search" },
                new Dictionary<string, object?>
                {
                    ["type"] = "function",
                    ["name"] = "web_search",
                    ["parameters"] = new Dictionary<string, object?>()
                }
            },
            ["tool_choice"] = new Dictionary<string, object?>
            {
                ["type"] = "function",
                ["name"] = "web_search"
            }
        };

        var result = WebSearchRequestPolicy.ApplyMode(payload, WebSearchModes.Disabled);

        var tools = WebSearchPayload.ListValue(result, "tools");
        Assert.Single(tools);
        Assert.Equal("function", WebSearchPayload.StringValue(Assert.IsType<Dictionary<string, object?>>(tools[0]), "type"));
        Assert.True(result.ContainsKey("tool_choice"));
    }

    [Fact]
    public async Task WebSearchStream_MixedCalls_ExecutesSearchBeforeReturningClientTool()
    {
        var dbPath = await CreateWebSearchTestDbPathAsync();
        await using var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var upstream = new RecordingStreamUpstreamClient(MessagesMultiToolStreamResponse(
            [
                new GeneratedMessagesToolCall(
                    "call_web", "web_search",
                    new Dictionary<string, object?> { ["query"] = "OpenAI" }, "web_search", null),
                new GeneratedMessagesToolCall(
                    "call_read", "read_file",
                    new Dictionary<string, object?> { ["path"] = "README.md" }, "read_file", null)
            ],
            null));
        using var simulator = new WebSearchProxyHarness(
            upstream,
            new SuccessfulWebSearchClient(),
            new EfRepository<WebSearchSettings>(db),
            new EfRepository<TavilyKey>(db));
        var payload = new Dictionary<string, object?>
        {
            ["input"] = "search and read",
            ["tools"] = new List<object?>
            {
                new Dictionary<string, object?> { ["type"] = "web_search" },
                new Dictionary<string, object?>
                {
                    ["type"] = "function",
                    ["name"] = "read_file",
                    ["parameters"] = new Dictionary<string, object?>()
                }
            }
        };
        var streamResult = new WebSearchStreamResult();
        var events = new List<string>();
        await foreach (var line in simulator.RunChatStreamAsync(
            new Dictionary<string, object?> { ["type"] = ProtocolConverter.Messages },
            ProtocolConverter.ConvertRequest(payload, ProtocolConverter.Responses, ProtocolConverter.Messages, "upstream"),
            payload, "public-model", 120, streamResult, null, CancellationToken.None))
        {
            events.Add(line);
        }

        Assert.Single(upstream.Requests);
        Assert.Single(WebSearchPayload.ListValue(streamResult.Details!, "calls"));
        Assert.Single(WebSearchStreamItemIds(events, "response.output_item.done"));
        Assert.Contains("\"name\":\"read_file\"", string.Concat(events), StringComparison.Ordinal);
        Assert.Equal(1, db.TavilyKeys.Single().UsageCount);
    }

    [Fact]
    public async Task WebSearchStream_MultipleRounds_PreservesResponseIdentityAndEarlierText()
    {
        var dbPath = await CreateWebSearchTestDbPathAsync();
        await using var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        var upstream = new RecordingStreamUpstreamClient(
            MessagesMultiToolStreamResponse(
                [
                    new GeneratedMessagesToolCall(
                        "call_web", "web_search",
                        new Dictionary<string, object?> { ["query"] = "OpenAI" }, "web_search", null)
                ],
                "Before searching."),
            MessagesTextStreamResponse("After searching."));
        using var simulator = new WebSearchProxyHarness(
            upstream,
            new SuccessfulWebSearchClient(),
            new EfRepository<WebSearchSettings>(db),
            new EfRepository<TavilyKey>(db));
        var payload = new Dictionary<string, object?>
        {
            ["input"] = "search",
            ["tools"] = new List<object?> { new Dictionary<string, object?> { ["type"] = "web_search" } }
        };
        var streamResult = new WebSearchStreamResult();
        var events = new List<string>();
        await foreach (var line in simulator.RunChatStreamAsync(
            new Dictionary<string, object?> { ["type"] = ProtocolConverter.Messages },
            ProtocolConverter.ConvertRequest(payload, ProtocolConverter.Responses, ProtocolConverter.Messages, "upstream"),
            payload, "public-model", 120, streamResult, null, CancellationToken.None))
        {
            events.Add(line);
        }

        var parsed = events.Select(WebSearchResponsePayload.ParseSseLine).ToList();
        var created = Assert.Single(parsed, item => item.EventName == "response.created").Payload!;
        var completed = Assert.Single(parsed, item => item.EventName == "response.completed").Payload!;
        var createdResponse = WebSearchPayload.ObjectValue(created, "response");
        var completedResponse = WebSearchPayload.ObjectValue(completed, "response");
        Assert.Equal(createdResponse["id"], completedResponse["id"]);
        var output = JsonSerializer.Serialize(completedResponse["output"]);
        Assert.Contains("Before searching.", output, StringComparison.Ordinal);
        Assert.Contains("After searching.", output, StringComparison.Ordinal);
        var doneItems = parsed.Where(item => item.EventName == "response.output_item.done")
            .Select(item => WebSearchPayload.ObjectValue(item.Payload!, "item"))
            .Select(item => WebSearchPayload.StringValue(item, "id"))
            .ToList();
        var finalIds = WebSearchPayload.ListValue(completedResponse, "output")
            .Cast<Dictionary<string, object?>>()
            .Select(item => WebSearchPayload.StringValue(item, "id"))
            .ToList();
        Assert.Equal(doneItems, finalIds);
    }

    [Fact]
    public async Task WebSearchStream_ExecutesRepeatedWebSearchCallsBeforeFinalAnswer()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-web-search-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using (var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            db.Database.Migrate();
            db.WebSearchSettings.Add(new WebSearchSettings
            {
                Mode = WebSearchModes.Simulate,
                KeyUsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            db.TavilyKeys.Add(new TavilyKey
            {
                Position = 0,
                Provider = "tavily",
                ApiKey = "test-key",
                Enabled = true,
                UsageCount = 0,
                UsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            await db.SaveChangesAsync();
        }

        var upstream = new RecordingStreamUpstreamClient(
            ChatToolStreamResponse("call_web_1", "web_search", "{\"query\":\"OpenAI first\"}"),
            ChatToolStreamResponse("call_web_2", "web_search", "{\"query\":\"OpenAI second\"}"),
            ChatTextStreamResponse("final answer"));
        var wsContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        using var simulator = new WebSearchProxyHarness(
            upstream,
            new SuccessfulWebSearchClient(),
            new EfRepository<WebSearchSettings>(wsContext),
            new EfRepository<TavilyKey>(wsContext));
        var streamResult = new WebSearchStreamResult();
        var events = new List<string>();
        var capturedStreamLines = new List<(string Source, string Line)>();
        await foreach (var line in simulator.RunChatStreamAsync(
            new Dictionary<string, object?>
            {
                ["id"] = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
                ["type"] = ProtocolConverter.Chat
            },
            new Dictionary<string, object?>
            {
                ["model"] = "upstream",
                ["messages"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["role"] = "user", ["content"] = "search" }
                },
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function",
                        ["function"] = new Dictionary<string, object?>
                        {
                            ["name"] = "web_search",
                            ["parameters"] = new Dictionary<string, object?>()
                        }
                    }
                }
            },
            new Dictionary<string, object?>
            {
                ["tools"] = new List<object?> { new Dictionary<string, object?> { ["type"] = "web_search" } },
                ["max_tool_calls"] = 5
            },
            "public-model",
            120,
            streamResult,
            (lines, source) => CaptureStreamForTest(lines, source, capturedStreamLines),
            CancellationToken.None))
        {
            events.Add(line);
        }

        Assert.Equal(3, upstream.Requests.Count);
        Assert.Contains(capturedStreamLines, line =>
            line.Source == "upstream"
            && line.Line.Contains("\"choices\"", StringComparison.Ordinal));
        var body = string.Concat(events);
        Assert.Contains("OpenAI first", body, StringComparison.Ordinal);
        Assert.Contains("OpenAI second", body, StringComparison.Ordinal);
        Assert.Contains("final answer", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"type\":\"function_call\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"name\":\"web_search\"", body, StringComparison.Ordinal);
        var addedSearchItemIds = WebSearchStreamItemIds(events, "response.output_item.added");
        var doneSearchItemIds = WebSearchStreamItemIds(events, "response.output_item.done");
        Assert.Equal(2, addedSearchItemIds.Count);
        Assert.All(addedSearchItemIds, id => Assert.StartsWith(WebSearchRequestPolicy.PublicItemPrefix, id, StringComparison.Ordinal));
        Assert.Equal(2, addedSearchItemIds.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(addedSearchItemIds, doneSearchItemIds);

        Assert.NotNull(streamResult.ResponsePayload);
        var responsePayload = streamResult.ResponsePayload!;
        var output = Assert.IsType<List<object?>>(responsePayload["output"]);
        Assert.Equal(2, output.Count(item =>
            item is Dictionary<string, object?> entry && (string?)entry["type"] == "web_search_call"));
        Assert.Contains(output, item =>
            item is Dictionary<string, object?> entry && (string?)entry["type"] == "message");
        Assert.DoesNotContain(output, item =>
            item is Dictionary<string, object?> entry && (string?)entry["type"] == "function_call");

        Assert.NotNull(streamResult.Details);
        var details = streamResult.Details!;
        var calls = Assert.IsType<List<object?>>(details["calls"]);
        Assert.Equal(2, calls.Count);
    }

    [Fact]
    public async Task WebSearchStream_MessagesUpstream_ExecutesWebSearchBeforeFinalAnswer()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-web-search-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using (var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            db.Database.Migrate();
            db.WebSearchSettings.Add(new WebSearchSettings
            {
                Mode = WebSearchModes.Simulate,
                KeyUsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            db.TavilyKeys.Add(new TavilyKey
            {
                Position = 0,
                Provider = "tavily",
                ApiKey = "test-key",
                Enabled = true,
                UsageCount = 0,
                UsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            await db.SaveChangesAsync();
        }

        var upstream = new RecordingStreamUpstreamClient(
            MessagesToolStreamResponse(
                "call_web",
                "web_search",
                new Dictionary<string, object?>
                {
                    ["query"] = "OpenAI"
                }),
            MessagesTextStreamResponse("final answer"));
        var wsContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        using var simulator = new WebSearchProxyHarness(
            upstream,
            new SuccessfulWebSearchClient(),
            new EfRepository<WebSearchSettings>(wsContext),
            new EfRepository<TavilyKey>(wsContext));
        var streamResult = new WebSearchStreamResult();
        var events = new List<string>();
        var capturedStreamLines = new List<(string Source, string Line)>();
        await foreach (var line in simulator.RunChatStreamAsync(
            new Dictionary<string, object?>
            {
                ["id"] = "messages",
                ["type"] = ProtocolConverter.Messages
            },
            new Dictionary<string, object?>
            {
                ["model"] = "upstream",
                ["messages"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["role"] = "user",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "text",
                                ["text"] = "search"
                            }
                        }
                    }
                },
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["name"] = "web_search",
                        ["description"] = "Search the web.",
                        ["input_schema"] = new Dictionary<string, object?>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object?>()
                        }
                    }
                },
                ["tool_choice"] = "required"
            },
            new Dictionary<string, object?>
            {
                ["tools"] = new List<object?> { new Dictionary<string, object?> { ["type"] = "web_search" } },
                ["max_tool_calls"] = 2
            },
            "public-model",
            120,
            streamResult,
            (lines, source) => CaptureStreamForTest(lines, source, capturedStreamLines),
            CancellationToken.None))
        {
            events.Add(line);
        }

        Assert.Equal(2, upstream.Requests.Count);
        Assert.Contains(capturedStreamLines, line =>
            line.Source == "upstream"
            && line.Line.Contains("content_block", StringComparison.Ordinal));
        Assert.False(upstream.Requests[1].ContainsKey("tool_choice"));

        var secondMessages = Assert.IsType<List<object?>>(upstream.Requests[1]["messages"]);
        Assert.Equal(3, secondMessages.Count);
        var assistantMessage = Assert.IsType<Dictionary<string, object?>>(secondMessages[1]);
        Assert.Equal("assistant", assistantMessage["role"]);
        var assistantContent = Assert.IsType<List<object?>>(assistantMessage["content"]);
        var toolUse = Assert.IsType<Dictionary<string, object?>>(Assert.Single(assistantContent));
        Assert.Equal("tool_use", toolUse["type"]);
        Assert.Equal("call_web", toolUse["id"]);

        var toolResultMessage = Assert.IsType<Dictionary<string, object?>>(secondMessages[2]);
        Assert.Equal("user", toolResultMessage["role"]);
        var toolResultContent = Assert.IsType<List<object?>>(toolResultMessage["content"]);
        var toolResult = Assert.IsType<Dictionary<string, object?>>(Assert.Single(toolResultContent));
        Assert.Equal("tool_result", toolResult["type"]);
        Assert.Equal("call_web", toolResult["tool_use_id"]);

        var body = string.Concat(events);
        Assert.Contains("\"type\":\"web_search_call\"", body, StringComparison.Ordinal);
        Assert.Contains("OpenAI", body, StringComparison.Ordinal);
        Assert.Contains("final answer", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"type\":\"function_call\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"name\":\"web_search\"", body, StringComparison.Ordinal);

        Assert.NotNull(streamResult.ResponsePayload);
        var output = Assert.IsType<List<object?>>(streamResult.ResponsePayload!["output"]);
        Assert.Contains(output, item =>
            item is Dictionary<string, object?> entry && (string?)entry["type"] == "web_search_call");
        Assert.Contains(output, item =>
            item is Dictionary<string, object?> entry && (string?)entry["type"] == "message");
        Assert.DoesNotContain(output, item =>
            item is Dictionary<string, object?> entry && (string?)entry["type"] == "function_call");
    }

    [Fact]
    public async Task WebSearchStream_ChatUpstream_PreservesNativeToolSearchCall()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-web-search-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using (var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            db.Database.Migrate();
            db.WebSearchSettings.Add(new WebSearchSettings
            {
                Mode = WebSearchModes.Simulate,
                KeyUsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            db.TavilyKeys.Add(new TavilyKey
            {
                Position = 0,
                Provider = "tavily",
                ApiKey = "test-key",
                Enabled = true,
                UsageCount = 0,
                UsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            await db.SaveChangesAsync();
        }

        var upstream = new RecordingStreamUpstreamClient(
            ChatToolStreamResponse("call_web_1", "web_search", "{\"query\":\"OpenAI\"}"),
            ChatToolStreamResponse("call_ts_1", "tool_search", "{\"query\":\"browser\",\"limit\":3}"));
        var wsContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        using var simulator = new WebSearchProxyHarness(
            upstream,
            new SuccessfulWebSearchClient(),
            new EfRepository<WebSearchSettings>(wsContext),
            new EfRepository<TavilyKey>(wsContext));
        var streamResult = new WebSearchStreamResult();
        var events = new List<string>();
        await foreach (var line in simulator.RunChatStreamAsync(
            new Dictionary<string, object?>
            {
                ["id"] = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
                ["type"] = ProtocolConverter.Chat
            },
            new Dictionary<string, object?>
            {
                ["model"] = "upstream",
                ["messages"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["role"] = "user", ["content"] = "search then discover tools" }
                },
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function",
                        ["function"] = new Dictionary<string, object?>
                        {
                            ["name"] = "web_search",
                            ["parameters"] = new Dictionary<string, object?>()
                        }
                    },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "function",
                        ["function"] = new Dictionary<string, object?>
                        {
                            ["name"] = "tool_search",
                            ["parameters"] = new Dictionary<string, object?>()
                        }
                    }
                }
            },
            new Dictionary<string, object?>
            {
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["type"] = "web_search" },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "tool_search",
                        ["parameters"] = new Dictionary<string, object?>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object?>
                            {
                                ["query"] = new Dictionary<string, object?> { ["type"] = "string" }
                            },
                            ["required"] = new List<object?> { "query" }
                        }
                    }
                },
                ["max_tool_calls"] = 5
            },
            "public-model",
            120,
            streamResult,
            null,
            CancellationToken.None))
        {
            events.Add(line);
        }

        var body = string.Concat(events);
        Assert.Contains("\"type\":\"tool_search_call\"", body, StringComparison.Ordinal);
        Assert.Contains("\"arguments\"", body, StringComparison.Ordinal);
        Assert.Contains("\"execution\":\"client\"", body, StringComparison.Ordinal);
        Assert.Contains("response.function_call_arguments.delta", body, StringComparison.Ordinal);
        Assert.Contains("response.function_call_arguments.done", body, StringComparison.Ordinal);

        Assert.NotNull(streamResult.ResponsePayload);
        var output = Assert.IsType<List<object?>>(streamResult.ResponsePayload!["output"]);
        Assert.Contains(output, item =>
            item is Dictionary<string, object?> entry && (string?)entry["type"] == "tool_search_call");
        Assert.DoesNotContain(output, item =>
            item is Dictionary<string, object?> entry
            && (string?)entry["type"] == "function_call"
            && (string?)entry["name"] == "tool_search");
    }

    [Fact]
    public async Task WebSearchStream_MessagesUpstream_PreservesDeepNamespaceToolAfterSearch()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-web-search-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using (var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}"))
        {
            db.Database.Migrate();
            db.WebSearchSettings.Add(new WebSearchSettings
            {
                Mode = WebSearchModes.Simulate,
                KeyUsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            db.TavilyKeys.Add(new TavilyKey
            {
                Position = 0,
                Provider = "tavily",
                ApiKey = "test-key",
                Enabled = true,
                UsageCount = 0,
                UsageLimit = 5,
                CreatedAt = 1,
                UpdatedAt = 1
            });
            await db.SaveChangesAsync();
        }

        var upstream = new RecordingStreamUpstreamClient(
            MessagesToolStreamResponse(
                "call_web",
                "web_search",
                new Dictionary<string, object?>
                {
                    ["query"] = "OpenAI"
                }),
            MessagesToolStreamResponse(
                "toolu_click",
                "click",
                new Dictionary<string, object?>
                {
                    ["x"] = 12,
                    ["y"] = 34
                }));
        var wsContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        using var simulator = new WebSearchProxyHarness(
            upstream,
            new SuccessfulWebSearchClient(),
            new EfRepository<WebSearchSettings>(wsContext),
            new EfRepository<TavilyKey>(wsContext));
        var streamResult = new WebSearchStreamResult();
        var events = new List<string>();
        await foreach (var line in simulator.RunChatStreamAsync(
            new Dictionary<string, object?>
            {
                ["id"] = "messages",
                ["type"] = ProtocolConverter.Messages
            },
            new Dictionary<string, object?>
            {
                ["model"] = "upstream",
                ["messages"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["role"] = "user",
                        ["content"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "text",
                                ["text"] = "search then click"
                            }
                        }
                    }
                },
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["name"] = "web_search",
                        ["description"] = "Search the web.",
                        ["input_schema"] = new Dictionary<string, object?>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object?>()
                        }
                    },
                    new Dictionary<string, object?>
                    {
                        ["name"] = "click",
                        ["description"] = "Click.",
                        ["input_schema"] = new Dictionary<string, object?>
                        {
                            ["type"] = "object",
                            ["properties"] = new Dictionary<string, object?>()
                        }
                    }
                },
                ["tool_choice"] = "required"
            },
            new Dictionary<string, object?>
            {
                ["tools"] = new List<object?>
                {
                    new Dictionary<string, object?> { ["type"] = "web_search" },
                    new Dictionary<string, object?>
                    {
                        ["type"] = "namespace",
                        ["name"] = "mcp__computer_use",
                        ["tools"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "namespace",
                                ["name"] = "mouse",
                                ["tools"] = new List<object?>
                                {
                                    new Dictionary<string, object?>
                                    {
                                        ["type"] = "function",
                                        ["name"] = "click",
                                        ["parameters"] = new Dictionary<string, object?>
                                        {
                                            ["type"] = "object",
                                            ["properties"] = new Dictionary<string, object?>()
                                        }
                                    }
                                }
                            }
                        }
                    }
                },
                ["max_tool_calls"] = 2
            },
            "public-model",
            120,
            streamResult,
            null,
            CancellationToken.None))
        {
            events.Add(line);
        }

        Assert.Equal(2, upstream.Requests.Count);
        Assert.False(upstream.Requests[1].ContainsKey("tool_choice"));

        var secondMessages = Assert.IsType<List<object?>>(upstream.Requests[1]["messages"]);
        Assert.Equal(3, secondMessages.Count);

        var body = string.Concat(events);
        Assert.Contains("\"type\":\"web_search_call\"", body, StringComparison.Ordinal);
        Assert.Contains("\"type\":\"function_call\"", body, StringComparison.Ordinal);
        Assert.Contains("\"namespace\":\"mcp__computer_use__mouse\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"name\":\"web_search\"", body, StringComparison.Ordinal);

        Assert.NotNull(streamResult.ResponsePayload);
        var output = Assert.IsType<List<object?>>(streamResult.ResponsePayload!["output"]);
        Assert.Contains(output, item =>
            item is Dictionary<string, object?> entry && (string?)entry["type"] == "web_search_call");
        var functionCall = output
            .Select(item => item as Dictionary<string, object?>)
            .FirstOrDefault(entry => (string?)entry?["type"] == "function_call");
        Assert.NotNull(functionCall);
        Assert.Equal("click", functionCall!["name"]);
        Assert.Equal("mcp__computer_use__mouse", functionCall["namespace"]);
        Assert.DoesNotContain(output, item =>
            item is Dictionary<string, object?> entry
            && (string?)entry["type"] == "function_call"
            && (string?)entry["name"] == "web_search");
    }

    [Fact]
    public async Task WebSearchStream_MessagesUpstream_GeneratedLongChainsPreserveMultipleNonWebTools()
    {
        var cases = new[]
        {
            new GeneratedMessagesLongChainCase(
                "double-web-then-two-mouse-tools",
                "search then do two mouse actions",
                null,
                ["OpenAI first", "OpenAI second"],
                [
                    new GeneratedMessagesToolCall(
                        "toolu_click",
                        "click",
                        new Dictionary<string, object?>
                        {
                            ["x"] = 12,
                            ["y"] = 34
                        },
                        "click",
                        "mcp__computer_use__mouse"),
                    new GeneratedMessagesToolCall(
                        "toolu_drag",
                        "drag",
                        new Dictionary<string, object?>
                        {
                            ["from_x"] = 1,
                            ["from_y"] = 2,
                            ["to_x"] = 3,
                            ["to_y"] = 4
                        },
                        "drag",
                        "mcp__computer_use__mouse")
                ]),
            new GeneratedMessagesLongChainCase(
                "single-web-then-text-and-mixed-tools",
                "search then patch and type",
                "I found enough context to continue.",
                ["apply patch guidance"],
                [
                   new GeneratedMessagesToolCall(
                       "toolu_patch",
                       "apply_patch_update_file",
                       new Dictionary<string, object?>
                       {
                           ["path"] = "notes.txt",
                           ["hunks"] = new List<object?>
                           {
                               new Dictionary<string, object?>
                               {
                                   ["lines"] = new List<object?>
                                   {
                                       new Dictionary<string, object?> { ["op"] = "remove", ["text"] = "old" },
                                       new Dictionary<string, object?> { ["op"] = "add", ["text"] = "new" }
                                   }
                               }
                           }
                       },
                        "apply_patch_update_file",
                       null),
                    new GeneratedMessagesToolCall(
                        "toolu_press",
                        "press_key",
                        new Dictionary<string, object?>
                        {
                            ["key"] = "Return"
                        },
                        "press_key",
                        "mcp__computer_use__keyboard"),
                    new GeneratedMessagesToolCall(
                        "toolu_type",
                        "type_text",
                        new Dictionary<string, object?>
                        {
                            ["text"] = "done"
                        },
                        "type_text",
                        "mcp__computer_use__keyboard")
                ])
        };

        foreach (var testCase in cases)
        {
            var dbPath = await CreateWebSearchTestDbPathAsync();
            var upstreamResponses = testCase.WebQueries
                .Select((query, index) => MessagesToolStreamResponse(
                    $"call_web_{index + 1}",
                    "web_search",
                    new Dictionary<string, object?>
                    {
                        ["query"] = query
                    }))
                .ToList();
            upstreamResponses.Add(MessagesMultiToolStreamResponse(testCase.FinalToolCalls, testCase.AssistantPreamble));

            var upstream = new RecordingStreamUpstreamClient(upstreamResponses.ToArray());
            var wsContext = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        using var simulator = new WebSearchProxyHarness(
            upstream,
            new SuccessfulWebSearchClient(),
            new EfRepository<WebSearchSettings>(wsContext),
            new EfRepository<TavilyKey>(wsContext));
            var streamResult = new WebSearchStreamResult();
            var events = new List<string>();
            await foreach (var line in simulator.RunChatStreamAsync(
                new Dictionary<string, object?>
                {
                    ["id"] = "messages",
                    ["type"] = ProtocolConverter.Messages
                },
                new Dictionary<string, object?>
                {
                    ["model"] = "upstream",
                    ["messages"] = new List<object?>
                    {
                        new Dictionary<string, object?>
                        {
                            ["role"] = "user",
                            ["content"] = new List<object?>
                            {
                                new Dictionary<string, object?>
                                {
                                    ["type"] = "text",
                                    ["text"] = testCase.Prompt
                                }
                            }
                        }
                    },
                    ["tools"] = new List<object?>(
                        [
                            BuildMessagesToolDefinition("web_search", "Search the web."),
                            .. testCase.FinalToolCalls.Select(tool => (object?)BuildMessagesToolDefinition(
                                tool.UpstreamName,
                                $"Tool {tool.UpstreamName}."))
                        ]),
                    ["tool_choice"] = "required"
                },
                new Dictionary<string, object?>
                {
                    ["tools"] = new List<object?>(
                    [
                        new Dictionary<string, object?> { ["type"] = "web_search" },
                        .. testCase.FinalToolCalls.Select(tool =>
                        {
                            var definition = new Dictionary<string, object?>
                            {
                                ["type"] = "function", ["name"] = tool.ExpectedName,
                                ["parameters"] = BuildMessagesToolDefinition(tool.UpstreamName, "Client tool.")["input_schema"]
                            };
                            return (object?)(tool.ExpectedNamespace is null ? definition : new Dictionary<string, object?>
                            {
                                ["type"] = "namespace", ["name"] = tool.ExpectedNamespace,
                                ["tools"] = new List<object?> { definition }
                            });
                        })
                    ]),
                    ["max_tool_calls"] = testCase.WebQueries.Count + testCase.FinalToolCalls.Count
                },
                "public-model",
                120,
                streamResult,
                null,
                CancellationToken.None))
            {
                events.Add(line);
            }

            Assert.Equal(testCase.WebQueries.Count + 1, upstream.Requests.Count);

            var finalUpstreamRequest = Assert.IsType<Dictionary<string, object?>>(streamResult.FinalUpstreamRequest);
            var finalUpstreamMessages = Assert.IsType<List<object?>>(finalUpstreamRequest["messages"]);
            Assert.Equal(1 + (testCase.WebQueries.Count * 2), finalUpstreamMessages.Count);
            var finalUpstreamTools = Assert.IsType<List<object?>>(finalUpstreamRequest["tools"]);
            Assert.Equal(1 + testCase.FinalToolCalls.Count, finalUpstreamTools.Count);

            for (var index = 0; index < testCase.WebQueries.Count; index++)
            {
                var assistantMessage = Assert.IsType<Dictionary<string, object?>>(finalUpstreamMessages[1 + (index * 2)]);
                Assert.Equal("assistant", assistantMessage["role"]);
                var assistantContent = Assert.IsType<List<object?>>(assistantMessage["content"]);
                var toolUse = Assert.IsType<Dictionary<string, object?>>(Assert.Single(assistantContent));
                Assert.Equal("tool_use", toolUse["type"]);
                Assert.Equal($"call_web_{index + 1}", toolUse["id"]);
                Assert.Equal("web_search", toolUse["name"]);
                var toolUseInput = Assert.IsType<Dictionary<string, object?>>(toolUse["input"]);
                Assert.Equal(testCase.WebQueries[index], toolUseInput["query"]);

                var toolResultMessage = Assert.IsType<Dictionary<string, object?>>(finalUpstreamMessages[2 + (index * 2)]);
                Assert.Equal("user", toolResultMessage["role"]);
                var toolResultContent = Assert.IsType<List<object?>>(toolResultMessage["content"]);
                var toolResult = Assert.IsType<Dictionary<string, object?>>(Assert.Single(toolResultContent));
                Assert.Equal("tool_result", toolResult["type"]);
                Assert.Equal($"call_web_{index + 1}", toolResult["tool_use_id"]);
            }

            Assert.NotNull(streamResult.ResponsePayload);
            var output = Assert.IsType<List<object?>>(streamResult.ResponsePayload!["output"]);
            Assert.Equal(testCase.WebQueries.Count, output.Count(item =>
                item is Dictionary<string, object?> entry && (string?)entry["type"] == "web_search_call"));
            Assert.DoesNotContain(output, item =>
                item is Dictionary<string, object?> entry
                && (string?)entry["type"] == "function_call"
                && (string?)entry["name"] == "web_search");

            if (!string.IsNullOrEmpty(testCase.AssistantPreamble))
            {
                Assert.Contains(output, item =>
                    item is Dictionary<string, object?> entry && (string?)entry["type"] == "message");
            }

            var functionCalls = output
                .Select(item => item as Dictionary<string, object?>)
                .Where(entry => (string?)entry?["type"] == "function_call")
                .ToList();
            Assert.Equal(testCase.FinalToolCalls.Count, functionCalls.Count);
            for (var index = 0; index < testCase.FinalToolCalls.Count; index++)
            {
                var expected = testCase.FinalToolCalls[index];
                var actual = Assert.IsType<Dictionary<string, object?>>(functionCalls[index]);
                Assert.Equal(expected.CallId, actual["call_id"]);
                Assert.Equal(expected.ExpectedName, actual["name"]);
                if (expected.ExpectedNamespace is null)
                {
                    Assert.False(actual.ContainsKey("namespace") && actual["namespace"] is not null);
                }
                else
                {
                    Assert.Equal(expected.ExpectedNamespace, actual["namespace"]);
                }
            }

            Assert.NotNull(streamResult.Details);
            var details = Assert.IsType<Dictionary<string, object?>>(streamResult.Details);
            var calls = Assert.IsType<List<object?>>(details["calls"]);
            Assert.Equal(testCase.WebQueries.Count, calls.Count);

            var body = string.Concat(events);
            Assert.DoesNotContain("\"name\":\"web_search\"", body, StringComparison.Ordinal);
        }
    }

    private async Task<string> LoginAndReadSessionCookie()
    {
        return await LoginAndReadSessionCookie(_client);
    }

    private static async Task<string> LoginAndReadSessionCookie(HttpClient client)
    {
        var response = await client.PostAsync(
            "/login",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["username"] = "admin",
                ["password"] = OpenCodexApiFactory.AdminPassword
            }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var cookies));
        var cookie = cookies
            .Select(value => value.Split(';', 2)[0])
            .FirstOrDefault(value => value.StartsWith("opencodex_admin_auth=", StringComparison.Ordinal));
        Assert.False(string.IsNullOrEmpty(cookie));
        return cookie;
    }

    private Task<HttpResponseMessage> SendJsonWithCookie(
        HttpMethod method,
        string requestUri,
        string cookie,
        object body)
    {
        return SendJsonWithCookie(_client, method, requestUri, cookie, body);
    }

    private static Task<HttpResponseMessage> SendJsonWithCookie(
        HttpClient client,
        HttpMethod method,
        string requestUri,
        string cookie,
        object body)
    {
        var request = new HttpRequestMessage(method, requestUri)
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("Cookie", cookie);
        return client.SendAsync(request);
    }

    private Task<HttpResponseMessage> SendWithCookie(
        HttpMethod method,
        string requestUri,
        string cookie)
    {
        var request = new HttpRequestMessage(method, requestUri);
        request.Headers.Add("Cookie", cookie);
        return _client.SendAsync(request);
    }

    private static async Task<string> ReadStringProperty(
        HttpResponseMessage response,
        params string[] path)
    {
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var current = document.RootElement;
        foreach (var key in path)
        {
            current = current.GetProperty(key);
        }

        return current.GetString() ?? string.Empty;
    }

    private static Dictionary<string, object?> ChatToolResponse(
        string callId,
        string name,
        string arguments)
    {
        return new Dictionary<string, object?>
        {
            ["id"] = "chatcmpl_tool",
            ["model"] = "upstream",
            ["choices"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["message"] = new Dictionary<string, object?>
                    {
                        ["role"] = "assistant",
                        ["content"] = string.Empty,
                        ["tool_calls"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["id"] = callId,
                                ["type"] = "function",
                                ["function"] = new Dictionary<string, object?>
                                {
                                    ["name"] = name,
                                    ["arguments"] = arguments
                                }
                            }
                        }
                    },
                    ["finish_reason"] = "tool_calls"
                }
            }
        };
    }

    private static Dictionary<string, object?> ChatTextResponse(string text)
    {
        return new Dictionary<string, object?>
        {
            ["id"] = "chatcmpl_text",
            ["model"] = "upstream",
            ["choices"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["message"] = new Dictionary<string, object?>
                    {
                        ["role"] = "assistant",
                        ["content"] = text
                    },
                    ["finish_reason"] = "stop"
                }
            }
        };
    }

    private static Dictionary<string, object?> ResponsesTextResponse(string text)
    {
        return new Dictionary<string, object?>
        {
            ["id"] = "resp_test",
            ["model"] = "upstream-model",
            ["output"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "message",
                    ["role"] = "assistant",
                    ["content"] = new List<object?>
                    {
                        new Dictionary<string, object?>
                        {
                            ["type"] = "output_text",
                            ["text"] = text
                        }
                    }
                }
            },
            ["usage"] = new Dictionary<string, object?>
            {
                ["input_tokens"] = 1,
                ["output_tokens"] = 1
            }
        };
    }

    private static Dictionary<string, object?> MessagesToolUseResponse(
        string callId,
        string name,
        Dictionary<string, object?> input)
    {
        return new Dictionary<string, object?>
        {
            ["id"] = "msg_tool",
            ["type"] = "message",
            ["role"] = "assistant",
            ["model"] = "upstream",
            ["content"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "tool_use",
                    ["id"] = callId,
                    ["name"] = name,
                    ["input"] = input
                }
            },
            ["stop_reason"] = "tool_use",
            ["usage"] = new Dictionary<string, object?>
            {
                ["input_tokens"] = 1,
                ["output_tokens"] = 1
            }
        };
    }

    private static Dictionary<string, object?> MessagesTextResponse(string text)
    {
        return new Dictionary<string, object?>
        {
            ["id"] = "msg_text",
            ["type"] = "message",
            ["role"] = "assistant",
            ["model"] = "upstream",
            ["content"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "text",
                    ["text"] = text
                }
            },
            ["stop_reason"] = "end_turn",
            ["usage"] = new Dictionary<string, object?>
            {
                ["input_tokens"] = 1,
                ["output_tokens"] = 1
            }
        };
    }

    private static Dictionary<string, object?> EmptyStringEnumParameters()
    {
        return new Dictionary<string, object?>
        {
            ["type"] = "object",
            ["properties"] = new Dictionary<string, object?>
            {
                ["formatting"] = new Dictionary<string, object?>
                {
                    ["type"] = "object",
                    ["properties"] = new Dictionary<string, object?>
                    {
                        ["link"] = new Dictionary<string, object?>
                        {
                            ["anyOf"] = new List<object?>
                            {
                                new Dictionary<string, object?>
                                {
                                    ["type"] = "string",
                                    ["enum"] = new List<object?> { string.Empty }
                                },
                                new Dictionary<string, object?>
                                {
                                    ["type"] = "string"
                                }
                            }
                        }
                    }
                }
            }
        };
    }

    private static async IAsyncEnumerable<string> ToAsyncLines(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            yield return line;
            await Task.Yield();
        }
    }

    private static async IAsyncEnumerable<string> CaptureStreamForTest(
        IAsyncEnumerable<string> lines,
        string source,
        List<(string Source, string Line)> capture)
    {
        await foreach (var line in lines)
        {
            capture.Add((source, line));
            yield return line;
        }
    }

    private static async Task<string> CreateWebSearchTestDbPathAsync()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "opencodex-web-search-tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var db = OpenCodexDbContextFactory.Create("sqlite", $"Data Source={dbPath}");
        db.Database.Migrate();
        db.WebSearchSettings.Add(new WebSearchSettings
        {
            Mode = WebSearchModes.Simulate,
            KeyUsageLimit = 5,
            CreatedAt = 1,
            UpdatedAt = 1
        });
        db.TavilyKeys.Add(new TavilyKey
        {
            Position = 0,
            Provider = "tavily",
            ApiKey = "test-key",
            Enabled = true,
            UsageCount = 0,
            UsageLimit = 5,
            CreatedAt = 1,
            UpdatedAt = 1
        });
        await db.SaveChangesAsync();
        return dbPath;
    }

    private static Dictionary<string, object?> BuildMessagesToolDefinition(string name, string description)
    {
        return new Dictionary<string, object?>
        {
            ["name"] = name,
            ["description"] = description,
            ["input_schema"] = new Dictionary<string, object?>
            {
                ["type"] = "object",
                ["properties"] = new Dictionary<string, object?>()
            }
        };
    }

    private static IReadOnlyList<string> ChatToolStreamResponse(
        string callId,
        string name,
        string arguments)
    {
        var chunk = new Dictionary<string, object?>
        {
            ["id"] = "chatcmpl_tool",
            ["object"] = "chat.completion.chunk",
            ["created"] = 1,
            ["model"] = "upstream",
            ["choices"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["index"] = 0,
                    ["delta"] = new Dictionary<string, object?>
                    {
                        ["role"] = "assistant",
                        ["tool_calls"] = new List<object?>
                        {
                            new Dictionary<string, object?>
                            {
                                ["index"] = 0,
                                ["id"] = callId,
                                ["type"] = "function",
                                ["function"] = new Dictionary<string, object?>
                                {
                                    ["name"] = name,
                                    ["arguments"] = arguments
                                }
                            }
                        }
                    },
                    ["finish_reason"] = null
                }
            }
        };
        var done = new Dictionary<string, object?>
        {
            ["id"] = "chatcmpl_tool",
            ["object"] = "chat.completion.chunk",
            ["created"] = 1,
            ["model"] = "upstream",
            ["choices"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["index"] = 0,
                    ["delta"] = new Dictionary<string, object?>(),
                    ["finish_reason"] = "tool_calls"
                }
            }
        };
        return ToSseLines(chunk, done);
    }

    private static IReadOnlyList<string> ChatTextStreamResponse(string text)
    {
        var chunk = new Dictionary<string, object?>
        {
            ["id"] = "chatcmpl_text",
            ["object"] = "chat.completion.chunk",
            ["created"] = 1,
            ["model"] = "upstream",
            ["choices"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["index"] = 0,
                    ["delta"] = new Dictionary<string, object?>
                    {
                        ["role"] = "assistant",
                        ["content"] = text
                    },
                    ["finish_reason"] = null
                }
            }
        };
        var done = new Dictionary<string, object?>
        {
            ["id"] = "chatcmpl_text",
            ["object"] = "chat.completion.chunk",
            ["created"] = 1,
            ["model"] = "upstream",
            ["choices"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["index"] = 0,
                    ["delta"] = new Dictionary<string, object?>(),
                    ["finish_reason"] = "stop"
                }
            }
        };
        return ToSseLines(chunk, done);
    }

    private static IReadOnlyList<string> MessagesToolStreamResponse(
        string callId,
        string name,
        Dictionary<string, object?> input)
    {
        return ToSseEventLines(
            ("message_start", new Dictionary<string, object?>
            {
                ["type"] = "message_start",
                ["message"] = new Dictionary<string, object?>
                {
                    ["id"] = "msg_tool",
                    ["type"] = "message",
                    ["role"] = "assistant",
                    ["model"] = "upstream",
                    ["usage"] = new Dictionary<string, object?>
                    {
                        ["input_tokens"] = 1,
                        ["output_tokens"] = 0
                    }
                }
            }),
            ("content_block_start", new Dictionary<string, object?>
            {
                ["type"] = "content_block_start",
                ["index"] = 0,
                ["content_block"] = new Dictionary<string, object?>
                {
                    ["type"] = "tool_use",
                    ["id"] = callId,
                    ["name"] = name,
                    ["input"] = new Dictionary<string, object?>()
                }
            }),
            ("content_block_delta", new Dictionary<string, object?>
            {
                ["type"] = "content_block_delta",
                ["index"] = 0,
                ["delta"] = new Dictionary<string, object?>
                {
                    ["type"] = "input_json_delta",
                    ["partial_json"] = JsonSerializer.Serialize(input)
                }
            }),
            ("message_delta", new Dictionary<string, object?>
            {
                ["type"] = "message_delta",
                ["delta"] = new Dictionary<string, object?>
                {
                    ["stop_reason"] = "tool_use"
                },
                ["usage"] = new Dictionary<string, object?>
                {
                    ["output_tokens"] = 1
                }
            }),
            ("message_stop", new Dictionary<string, object?>
            {
                ["type"] = "message_stop"
            }));
    }

    private static IReadOnlyList<string> MessagesMultiToolStreamResponse(
        IReadOnlyList<GeneratedMessagesToolCall> tools,
        string? assistantPreamble)
    {
        var events = new List<(string EventName, Dictionary<string, object?> Payload)>
        {
            ("message_start", new Dictionary<string, object?>
            {
                ["type"] = "message_start",
                ["message"] = new Dictionary<string, object?>
                {
                    ["id"] = "msg_tool_chain",
                    ["type"] = "message",
                    ["role"] = "assistant",
                    ["model"] = "upstream",
                    ["usage"] = new Dictionary<string, object?>
                    {
                        ["input_tokens"] = 1,
                        ["output_tokens"] = 0
                    }
                }
            })
        };

        var contentIndex = 0;
        if (!string.IsNullOrEmpty(assistantPreamble))
        {
            events.Add(("content_block_start", new Dictionary<string, object?>
            {
                ["type"] = "content_block_start",
                ["index"] = contentIndex,
                ["content_block"] = new Dictionary<string, object?>
                {
                    ["type"] = "text",
                    ["text"] = string.Empty
                }
            }));
            events.Add(("content_block_delta", new Dictionary<string, object?>
            {
                ["type"] = "content_block_delta",
                ["index"] = contentIndex,
                ["delta"] = new Dictionary<string, object?>
                {
                    ["type"] = "text_delta",
                    ["text"] = assistantPreamble
                }
            }));
            contentIndex++;
        }

        foreach (var tool in tools)
        {
            events.Add(("content_block_start", new Dictionary<string, object?>
            {
                ["type"] = "content_block_start",
                ["index"] = contentIndex,
                ["content_block"] = new Dictionary<string, object?>
                {
                    ["type"] = "tool_use",
                    ["id"] = tool.CallId,
                    ["name"] = tool.UpstreamName,
                    ["input"] = new Dictionary<string, object?>()
                }
            }));
            events.Add(("content_block_delta", new Dictionary<string, object?>
            {
                ["type"] = "content_block_delta",
                ["index"] = contentIndex,
                ["delta"] = new Dictionary<string, object?>
                {
                    ["type"] = "input_json_delta",
                    ["partial_json"] = JsonSerializer.Serialize(tool.Input)
                }
            }));
            contentIndex++;
        }

        events.Add(("message_delta", new Dictionary<string, object?>
        {
            ["type"] = "message_delta",
            ["delta"] = new Dictionary<string, object?>
            {
                ["stop_reason"] = "tool_use"
            },
            ["usage"] = new Dictionary<string, object?>
            {
                ["output_tokens"] = Math.Max(1, tools.Count + (string.IsNullOrEmpty(assistantPreamble) ? 0 : 1))
            }
        }));
        events.Add(("message_stop", new Dictionary<string, object?>
        {
            ["type"] = "message_stop"
        }));

        return ToSseEventLines(events.ToArray());
    }

    private static IReadOnlyList<string> MessagesTextStreamResponse(string text)
    {
        return ToSseEventLines(
            ("message_start", new Dictionary<string, object?>
            {
                ["type"] = "message_start",
                ["message"] = new Dictionary<string, object?>
                {
                    ["id"] = "msg_text",
                    ["type"] = "message",
                    ["role"] = "assistant",
                    ["model"] = "upstream",
                    ["usage"] = new Dictionary<string, object?>
                    {
                        ["input_tokens"] = 1,
                        ["output_tokens"] = 0
                    }
                }
            }),
            ("content_block_start", new Dictionary<string, object?>
            {
                ["type"] = "content_block_start",
                ["index"] = 0,
                ["content_block"] = new Dictionary<string, object?>
                {
                    ["type"] = "text",
                    ["text"] = string.Empty
                }
            }),
            ("content_block_delta", new Dictionary<string, object?>
            {
                ["type"] = "content_block_delta",
                ["index"] = 0,
                ["delta"] = new Dictionary<string, object?>
                {
                    ["type"] = "text_delta",
                    ["text"] = text
                }
            }),
            ("message_delta", new Dictionary<string, object?>
            {
                ["type"] = "message_delta",
                ["delta"] = new Dictionary<string, object?>
                {
                    ["stop_reason"] = "end_turn"
                },
                ["usage"] = new Dictionary<string, object?>
                {
                    ["output_tokens"] = 1
                }
            }),
            ("message_stop", new Dictionary<string, object?>
            {
                ["type"] = "message_stop"
            }));
    }

    private static IReadOnlyList<string> ToSseLines(params Dictionary<string, object?>[] chunks)
    {
        var lines = new List<string>();
        foreach (var chunk in chunks)
        {
            lines.Add($"data: {JsonSerializer.Serialize(chunk)}\n");
            lines.Add("\n");
        }

        lines.Add("data: [DONE]\n");
        lines.Add("\n");
        return lines;
    }

    private static IReadOnlyList<string> ToSseEventLines(
        params (string EventName, Dictionary<string, object?> Payload)[] events)
    {
        var lines = new List<string>();
        foreach (var (eventName, payload) in events)
        {
            lines.Add($"event: {eventName}\n");
            lines.Add($"data: {JsonSerializer.Serialize(payload)}\n");
            lines.Add("\n");
        }

        return lines;
    }

    private static List<string> WebSearchStreamItemIds(
        IEnumerable<string> events,
        string eventName)
    {
        var ids = new List<string>();
        foreach (var line in events.Where(line =>
                     line.StartsWith($"event: {eventName}\n", StringComparison.Ordinal)))
        {
            var dataLine = line
                .Split('\n')
                .FirstOrDefault(part => part.StartsWith("data:", StringComparison.Ordinal));
            if (dataLine is null)
            {
                continue;
            }

            using var document = JsonDocument.Parse(dataLine["data:".Length..]);
            if (!document.RootElement.TryGetProperty("item", out var item)
                || !item.TryGetProperty("type", out var type)
                || type.GetString() != "web_search_call"
                || !item.TryGetProperty("id", out var id))
            {
                continue;
            }

            ids.Add(id.GetString() ?? string.Empty);
        }

        return ids;
    }

    private sealed record GeneratedMessagesLongChainCase(
        string Name,
        string Prompt,
        string? AssistantPreamble,
        IReadOnlyList<string> WebQueries,
        IReadOnlyList<GeneratedMessagesToolCall> FinalToolCalls);

    private sealed record GeneratedMessagesToolCall(
        string CallId,
        string UpstreamName,
        Dictionary<string, object?> Input,
        string ExpectedName,
        string? ExpectedNamespace);

    private sealed class ProxyCompatibilityApiFactory : WebApplicationFactory<Program>
    {
        private readonly Dictionary<string, object?>[] _responses;

        public ProxyCompatibilityApiFactory(params Dictionary<string, object?>[] responses)
        {
            _responses = responses;
            Upstream = new RecordingUpstreamClient(_responses);
        }

        public string DbPath { get; } = Path.Combine(
            Path.GetTempPath(),
            "opencodex-proxy-compatibility-tests",
            $"{Guid.NewGuid():N}.db");

        public RecordingUpstreamClient Upstream { get; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["OPENCODEX_ADMIN_USERNAME"] = "admin",
                    ["OPENCODEX_ADMIN_PASSWORD"] = OpenCodexApiFactory.AdminPassword,
                    ["OPENCODEX_DB_PROVIDER"] = "sqlite",
                    ["OPENCODEX_DB_CONNECTION_STRING"] = $"Data Source={DbPath}",
                    ["OPENCODEX_DEFAULT_TIMEOUT"] = "120"
                });
            });
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IUpstreamClient>();
                services.AddSingleton<IUpstreamClient>(Upstream);
            });
        }
    }

    private sealed class RecordingUpstreamClient : IUpstreamClient
    {
        private readonly Queue<Dictionary<string, object?>> _responses;

        public RecordingUpstreamClient(params Dictionary<string, object?>[] responses)
        {
            _responses = new Queue<Dictionary<string, object?>>(responses);
        }

        public List<Dictionary<string, object?>> Requests { get; } = [];

        public Task<Dictionary<string, object?>> PostJsonAsync(
            IReadOnlyDictionary<string, object?> channel,
            IReadOnlyDictionary<string, object?> payload,
            int defaultTimeout,
            CancellationToken cancellationToken)
        {
            Requests.Add(WebSearchPayload.DeepCopyObject(payload));
            return Task.FromResult(_responses.Dequeue());
        }

        public async IAsyncEnumerable<string> StreamJsonAsync(
            IReadOnlyDictionary<string, object?> channel,
            IReadOnlyDictionary<string, object?> payload,
            int defaultTimeout,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }
    }

    private sealed class RecordingStreamUpstreamClient : IUpstreamClient
    {
        private readonly Queue<IReadOnlyList<string>> _responses;

        public RecordingStreamUpstreamClient(params IReadOnlyList<string>[] responses)
        {
            _responses = new Queue<IReadOnlyList<string>>(responses);
        }

        public List<Dictionary<string, object?>> Requests { get; } = [];

        public Task<Dictionary<string, object?>> PostJsonAsync(
            IReadOnlyDictionary<string, object?> channel,
            IReadOnlyDictionary<string, object?> payload,
            int defaultTimeout,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException("stream test upstream does not support non-stream requests");
        }

        public async IAsyncEnumerable<string> StreamJsonAsync(
            IReadOnlyDictionary<string, object?> channel,
            IReadOnlyDictionary<string, object?> payload,
            int defaultTimeout,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Requests.Add(WebSearchPayload.DeepCopyObject(payload));
            foreach (var line in _responses.Dequeue())
            {
                yield return line;
                await Task.Yield();
            }
        }
    }

    private sealed class StaticJsonHandler : HttpMessageHandler
    {
        private readonly string _json;

        public StaticJsonHandler(string json)
        {
            _json = json;
        }

        public Uri? RequestUri { get; private set; }

        public string? UserAgent { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            UserAgent = request.Headers.TryGetValues("User-Agent", out var values)
                ? string.Join(" ", values)
                : null;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_json, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class SuccessfulWebSearchClient : IWebSearchClient
    {
        public Task<WebSearchProviderResult> SearchAsync(
            WebSearchProviderKey key,
            string query,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new WebSearchProviderResult(
                true,
                200,
                1,
                null,
                null,
                new WebSearchSummary(
                    "OpenAI result",
                    [new Dictionary<string, object?> { ["title"] = "OpenAI", ["url"] = "https://example.test" }],
                    null),
                new Dictionary<string, object?>()));
        }
    }

    private sealed class FixedSettingsProvider : IOpenCodexRuntimeSettingsProvider
    {
        private readonly string _dbPath;

        public FixedSettingsProvider(string dbPath)
        {
            _dbPath = dbPath;
        }

        public OpenCodexRuntimeSettings GetSettings()
        {
            return new OpenCodexRuntimeSettings("sqlite", $"Data Source={_dbPath}", "admin", "password", 120);
        }
    }
}
