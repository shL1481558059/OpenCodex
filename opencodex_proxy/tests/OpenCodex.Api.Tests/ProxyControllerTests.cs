using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using OpenCodex.Api.Configuration;
using OpenCodex.Api.Controllers;
using OpenCodex.Api.Infrastructure;
using OpenCodex.Api.Services;
using OpenCodex.ProtocolConversion;
using OpenCodex.Core.Services;
using OpenCodex.Core.Services.MultiAgent;
using OpenCodex.Core.Services.Proxy;
using OpenCodex.CoreBase.Abstractions;
using OpenCodex.CoreBase.Domain.Models;
using OpenCodex.CoreBase.Domain.Proxy;
using OpenCodex.CoreBase.DTOs;
using OpenCodex.CoreBase.DTOs.Models;
using OpenCodex.CoreBase.DTOs.Proxy;
using OpenCodex.CoreBase.DTOs.SystemSettings;
using OpenCodex.CoreBase.Results;
using OpenCodex.CoreBase.Services;
using OpenCodex.CoreBase.Services.Proxy;
using Xunit;

namespace OpenCodex.Api.Tests;

public sealed class ProxyControllerTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Responses_UsesChannelSimulationBeforeGlobal(bool globalEnabled, bool channelEnabled)
    {
        using var client = ClientRoutingContext();
        client.Http.Request.Headers["thread-id"] = "channel-root";
        var channelId = Guid.NewGuid();
        var catalog = new StubModelCatalogService(simulatesMultiAgent: globalEnabled)
        {
            ChannelSimulation = channelEnabled
        };
        var proxy = new StubProxyEndpointService();
        var controller = CreateController(new StubRequestBodyReader(MultiAgentClientResponseTests.ClientRequest()), proxy,
            interceptProbeRequests: false, catalogService: catalog, routeCandidates:
            [
                new ProxyRouteDto(new Dictionary<string, object?> { ["id"] = channelId.ToString(), ["type"] = "chat" },
                    "fake", "mapped-fake", false, true)
            ]);
        controller.ControllerContext.HttpContext = client.Http;
        using var services = ClientRoutingServices(client);
        client.Http.RequestServices = services;

        await controller.Responses();

        Assert.Equal(!channelEnabled, proxy.Called);
        Assert.Equal((channelId, "fake", "mapped-fake"), Assert.Single(catalog.ChannelCalls));
        Assert.Equal(channelEnabled ? 1 : 0, client.FakeEndpoint.Calls.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Responses_UnboundSidebarSessionDifferencesKeepOriginalRoute(bool simulationEnabled)
    {
        using var client = ClientRoutingContext();
        client.Http.Request.Headers["thread-id"] = "sidebar-thread";
        client.Http.Request.Headers["session-id"] = "main-session";
        client.Http.Request.Headers["x-codex-turn-metadata"] =
            """{"thread_id":"sidebar-thread","session_id":"sidebar-session","turn_id":"sidebar-turn"}""";
        var proxy = new StubProxyEndpointService();
        var controller = CreateController(new StubRequestBodyReader(MultiAgentApiTestContext.Request()), proxy,
            interceptProbeRequests: false, simulatesMultiAgent: simulationEnabled, routeCandidates: NativeRoute("fake"));
        controller.ControllerContext.HttpContext = client.Http;
        using var services = ClientRoutingServices(client);
        client.Http.RequestServices = services;

        var response = Assert.IsType<ObjectResult>(await controller.Responses());

        Assert.Equal(200, response.StatusCode);
        Assert.Equal("forwarded", Assert.IsType<Dictionary<string, object?>>(response.Value)["routed"]);
        Assert.True(proxy.Called);
        Assert.Empty(client.FakeEndpoint.Calls);
        Assert.Null(await client.ClientStore.TryGetAsync(client.Key, "sidebar-thread", "sidebar-thread", client.Lifetime.Token));
    }

    [Fact]
    public async Task Responses_SimulatedSidebarSessionDifferencesBindItsOwnThread()
    {
        using var client = ClientRoutingContext();
        client.Http.Request.Headers["thread-id"] = "sidebar-thread";
        client.Http.Request.Headers["session-id"] = "main-session";
        client.Http.Request.Headers["x-codex-turn-metadata"] =
            """{"thread_id":"sidebar-thread","session_id":"sidebar-session","agent_name":"/root"}""";
        var proxy = new StubProxyEndpointService();
        var routes = new[] { new ProxyRouteDto(new Dictionary<string, object?> { ["id"] = "chat", ["type"] = ProtocolConverter.Chat }, "fake", "fake", false, true) };
        var controller = CreateController(new StubRequestBodyReader(MultiAgentClientResponseTests.ClientRequest()), proxy,
            interceptProbeRequests: false, simulatesMultiAgent: true, routeCandidates: routes);
        controller.ControllerContext.HttpContext = client.Http;
        using var services = ClientRoutingServices(client);
        client.Http.RequestServices = services;

        var response = Assert.IsType<ObjectResult>(await controller.Responses());

        Assert.Equal(200, response.StatusCode);
        Assert.False(proxy.Called);
        Assert.Single(client.FakeEndpoint.Calls);
        Assert.NotNull(await client.NativeStore.TryGetAsync(client.Key, "sidebar-thread", client.Lifetime.Token));
        Assert.Null(await client.ClientStore.TryGetAsync(client.Key, "main-session", "sidebar-thread", client.Lifetime.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Responses_NativeClientChildUsesParentGroupBeforeCatalogOrNativePassthrough(bool simulationEnabled)
    {
        using var client = ClientRoutingContext();
        SetChildHeaders(client);
        var root = await client.NativeStore.ResolveAsync(client.Key,
            new MultiAgentClientIdentity { ThreadId = "routing-root", RootThreadId = "routing-root", AgentName = "/root" },
            4, client.Lifetime.Token);
        const string childModel = "explicit-child-model";
        var proxy = new StubProxyEndpointService();
        var request = MultiAgentApiTestContext.Request();
        request["model"] = childModel;
        request["max_output_tokens"] = 1;
        var controller = CreateController(new StubRequestBodyReader(request), proxy, interceptProbeRequests: true,
            simulatesMultiAgent: simulationEnabled, routeCandidates: NativeRoute(childModel));
        controller.ControllerContext.HttpContext = client.Http;
        using var services = ClientRoutingServices(client);
        client.Http.RequestServices = services;

        var result = Assert.IsType<ObjectResult>(await controller.Responses());

        Assert.False(proxy.Called);
        Assert.Equal("completed", Assert.IsType<Dictionary<string, object?>>(result.Value)["status"]);
        var modelCall = Assert.Single(client.FakeEndpoint.Calls);
        Assert.Equal(childModel, modelCall.Payload!["model"]);
        var child = await client.NativeStore.TryGetAsync(client.Key, "routing-child", client.Lifetime.Token);
        Assert.NotNull(child);
        Assert.Equal(root.RootThreadId, child.RootThreadId);
        Assert.Equal("/root/child", child.AgentName);
        Assert.Null(await client.ClientStore.TryGetAsync(client.Key, "routing-root", "routing-child", client.Lifetime.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Responses_UnboundNativeChildRetainsOriginalProxyAndProbePaths(bool probe)
    {
        using var client = ClientRoutingContext();
        SetChildHeaders(client);
        var proxy = new StubProxyEndpointService();
        var logs = new StubProxyLogService();
        var request = MultiAgentApiTestContext.Request();
        if (probe) request["max_output_tokens"] = 1;
        var controller = CreateController(new StubRequestBodyReader(request), proxy, interceptProbeRequests: true, logs: logs);
        controller.ControllerContext.HttpContext = client.Http;
        using var services = ClientRoutingServices(client);
        client.Http.RequestServices = services;

        var result = Assert.IsType<ObjectResult>(await controller.Responses());

        Assert.Equal(200, result.StatusCode);
        Assert.Equal(!probe, proxy.Called);
        Assert.Equal(probe, logs.LastContext is not null);
        Assert.Empty(client.FakeEndpoint.Calls);
        Assert.Null(await client.ClientStore.TryGetAsync(client.Key, "routing-root", "routing-root", client.Lifetime.Token));
    }

    [Fact]
    public async Task Responses_UnboundRootOnNativeChannelDoesNotCreateClientGroup()
    {
        using var client = ClientRoutingContext();
        client.Http.Request.Headers["thread-id"] = "native-root";
        var proxy = new StubProxyEndpointService();
        var request = MultiAgentApiTestContext.Request();
        request["tools"] = JsonDictionaryValue.List(MultiAgentApiTestContext.Parse("""
            {"tools":[{"type":"namespace","name":"collaboration","tools":[
              {"type":"function","name":"spawn_agent","parameters":{"type":"object","properties":{}}}]}]}
            """), "tools");
        var controller = CreateController(new StubRequestBodyReader(request), proxy,
            interceptProbeRequests: false, simulatesMultiAgent: true, routeCandidates: NativeRoute("fake"));
        controller.ControllerContext.HttpContext = client.Http;
        using var services = ClientRoutingServices(client);
        client.Http.RequestServices = services;

        await controller.Responses();

        Assert.True(proxy.Called);
        Assert.Empty(client.FakeEndpoint.Calls);
        Assert.Null(await client.ClientStore.TryGetAsync(client.Key, "native-root", "native-root", client.Lifetime.Token));
    }

    [Fact]
    public async Task Messages_NeverParsesResponsesClientIdentity()
    {
        using var client = ClientRoutingContext();
        client.Http.Request.Headers["x-codex-turn-metadata"] = "invalid-json";
        var proxy = new StubProxyEndpointService();
        var controller = CreateController(new StubRequestBodyReader(CreateMessagesPayload(4096)), proxy, interceptProbeRequests: false);
        controller.ControllerContext.HttpContext = client.Http;
        using var services = ClientRoutingServices(client);
        client.Http.RequestServices = services;

        await controller.Messages();

        Assert.True(proxy.Called);
        Assert.Empty(client.FakeEndpoint.Calls);
    }

    private static ServiceProvider ClientRoutingServices(MultiAgentApiTestContext client)
    {
        // Borrow the same context-owned ledger; the context outlives these services.
        var spool = client.Http.RequestServices.GetRequiredService<ProxyAuditSpool>();
        var services = new ServiceCollection()
            .AddSingleton(client.Service)
            .AddSingleton(client.NativeStore)
            .AddSingleton(spool)
            .BuildServiceProvider();
        Assert.Same(spool, services.GetRequiredService<ProxyAuditSpool>());
        return services;
    }

    private static MultiAgentApiTestContext ClientRoutingContext() => new(context => MultiAgentApiTestContext.Stream(context,
        MultiAgentApiTestContext.Events(MultiAgentApiTestContext.Terminal(MultiAgentApiTestContext.Message("client actor done")))));

    private static void SetChildHeaders(MultiAgentApiTestContext client)
    {
        client.Http.Request.Headers["thread-id"] = "routing-child";
        client.Http.Request.Headers["session-id"] = "routing-root";
        client.Http.Request.Headers["x-codex-parent-thread-id"] = "routing-root";
        client.Http.Request.Headers["x-codex-turn-metadata"] = """{"thread_id":"routing-child","session_id":"routing-root","parent_thread_id":"routing-root","agent_name":"/root/child","subagent_kind":"thread_spawn"}""";
    }

    private static IReadOnlyList<ProxyRouteDto> NativeRoute(string model) =>
        [new(new Dictionary<string, object?> { ["id"] = "native", ["type"] = ProtocolConverter.Responses }, model, model, false, true)];

    [Theory]
    [InlineData("ordinary-model")]
    [InlineData("deepseek-v4.1-flash")]
    public async Task Responses_ModelWithoutSimulationUsesOriginalProxyWithoutRuntimeServices(string model)
    {
        var proxy = new StubProxyEndpointService();
        var controller = CreateController(new StubRequestBodyReader(new()
        {
            ["model"] = model, ["input"] = "hello"
        }), proxy, interceptProbeRequests: false);
        controller.HttpContext.Request.Path = "/v1/responses";
        // No MultiAgentResponseService is registered: ordinary routing must not resolve it.
        var action = await controller.Responses();
        var result = Assert.IsType<ObjectResult>(action);
        Assert.Equal(200, result.StatusCode);
        Assert.True(proxy.Called);
        Assert.Equal("forwarded", Assert.IsType<Dictionary<string, object?>>(result.Value)["routed"]);
    }

    [Fact]
    public async Task Responses_ModelWithSimulationOnNativeResponsesChannel_SkipsRuntimeAndForwardsToProxy()
    {
        var proxy = new StubProxyEndpointService();
        var channel = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = "openai-responses",
            ["type"] = ProtocolConverter.Responses,
            ["baseurl"] = "https://api.openai.com/v1"
        };
        var controller = CreateController(new StubRequestBodyReader(new()
        {
            ["model"] = "gpt-5.6-terra", ["input"] = "hello"
        }), proxy, interceptProbeRequests: false,
            simulatesMultiAgent: true,
            routeCandidates: [new ProxyRouteDto(channel, "gpt-5.6-terra", "upstream", false, true)]);
        controller.HttpContext.Request.Path = "/v1/responses";

        var action = await controller.Responses();

        var result = Assert.IsType<ObjectResult>(action);
        Assert.Equal(200, result.StatusCode);
        Assert.True(proxy.Called);
        Assert.Equal("forwarded", Assert.IsType<Dictionary<string, object?>>(result.Value)["routed"]);
    }

    [Fact]
    public async Task Responses_ModelWithSimulationOnThirdPartyResponsesChannel_SkipsRuntimeAndForwardsToProxy()
    {
        var proxy = new StubProxyEndpointService();
        var channel = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = "anyrouter",
            ["type"] = ProtocolConverter.Responses,
            ["baseurl"] = "https://anyrouter.top"
        };
        var controller = CreateController(new StubRequestBodyReader(new()
        {
            ["model"] = "gpt-5.6-terra", ["input"] = "hello"
        }), proxy, interceptProbeRequests: false,
            simulatesMultiAgent: true,
            routeCandidates: [new ProxyRouteDto(channel, "gpt-5.6-terra", "upstream", false, true)]);
        controller.HttpContext.Request.Path = "/v1/responses";

        var action = await controller.Responses();

        var result = Assert.IsType<ObjectResult>(action);
        Assert.Equal(200, result.StatusCode);
        Assert.True(proxy.Called);
        Assert.Equal("forwarded", Assert.IsType<Dictionary<string, object?>>(result.Value)["routed"]);
    }

    [Fact]
    public async Task Responses_ModelWithSimulationOnChatChannel_UsesRuntimeInsteadOfPassthrough()
    {
        var proxy = new StubProxyEndpointService();
        var channel = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = "relay-chat",
            ["type"] = ProtocolConverter.Chat,
            ["baseurl"] = "https://example.com/v1"
        };
        var controller = CreateController(new StubRequestBodyReader(new()
        {
            ["model"] = "gpt-5.6-terra", ["input"] = "hello"
        }), proxy, interceptProbeRequests: false,
            simulatesMultiAgent: true,
            routeCandidates: [new ProxyRouteDto(channel, "gpt-5.6-terra", "upstream", false, true)]);
        controller.HttpContext.Request.Path = "/v1/responses";
        // 未注册 MultiAgentResponseService：解析运行器失败即证明请求进入模拟器而不是普通代理。
        controller.HttpContext.RequestServices = new ServiceCollection().BuildServiceProvider();

        await Assert.ThrowsAsync<InvalidOperationException>(() => controller.Responses());
        Assert.False(proxy.Called);
    }

    [Fact]
    public async Task Messages_EnabledProbeInterception_ReturnsFakeResponseWithoutProxy()
    {
        var proxy = new StubProxyEndpointService();
        var logs = new StubProxyLogService();
        var controller = CreateController(
            new StubRequestBodyReader(CreateMessagesPayload(maxTokens: 1)),
            proxy,
            interceptProbeRequests: true,
            logs: logs);

        var action = await controller.Messages();

        var objectResult = Assert.IsType<ObjectResult>(action);
        Assert.Equal(200, objectResult.StatusCode);
        var payload = Assert.IsType<Dictionary<string, object?>>(objectResult.Value);
        Assert.Equal("message", payload["type"]);
        Assert.Equal("end_turn", payload["stop_reason"]);
        Assert.False(proxy.Called);
        Assert.NotNull(logs.LastContext);
        Assert.Equal(200, logs.LastContext!.StatusCode);
        Assert.Equal("claude-opus-5", logs.LastContext.RequestModel);
        Assert.Same(payload, logs.LastContext.ResponsePayload);
        Assert.NotNull(logs.LastRequestMetadata);
        Assert.Equal("POST", logs.LastRequestMetadata!.Method);
        Assert.Equal("/v1/messages", logs.LastRequestMetadata.Path);
        var raw = logs.LastRequestMetadata.LogBodies!.Request!.ReadSnapshot().Utf8;
        Assert.Equal(
            "{\"model\":\"claude-opus-5\",\"max_tokens\":1}",
            System.Text.Encoding.UTF8.GetString(raw!.Value.Span));
    }

    [Fact]
    public async Task Messages_DisabledProbeInterception_ForwardsToProxy()
    {
        var proxy = new StubProxyEndpointService();
        var controller = CreateController(
            new StubRequestBodyReader(CreateMessagesPayload(maxTokens: 1)),
            proxy,
            interceptProbeRequests: false);

        var action = await controller.Messages();

        var objectResult = Assert.IsType<ObjectResult>(action);
        Assert.Equal(200, objectResult.StatusCode);
        Assert.True(proxy.Called);
        var payload = Assert.IsType<Dictionary<string, object?>>(objectResult.Value);
        Assert.Equal("forwarded", payload["routed"]);
    }

    [Fact]
    public async Task Messages_EnabledDoesNotInterceptNormalRequest()
    {
        var proxy = new StubProxyEndpointService();
        var controller = CreateController(
            new StubRequestBodyReader(CreateMessagesPayload(maxTokens: 4096)),
            proxy,
            interceptProbeRequests: true);

        var action = await controller.Messages();

        var objectResult = Assert.IsType<ObjectResult>(action);
        Assert.Equal(200, objectResult.StatusCode);
        Assert.True(proxy.Called);
    }

    [Fact]
    public async Task Models_CodexClient_GetsGptTemplatesMergedWithCatalog()
    {
        var catalogModels = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["slug"] = "gpt-5.5",
                ["display_name"] = "GPT-5.5 (catalog)"
            },
            new()
            {
                ["slug"] = "claude-opus-5",
                ["display_name"] = "Claude Opus 5"
            }
        };
        var gptTemplateModels = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["slug"] = "gpt-5.5",
                ["display_name"] = "GPT-5.5 (template)",
                ["context_window"] = 1000000
            }
        };
        var codexModels = new StubCodexOfficialModelCatalogService(gptTemplateModels);

        var codexController = CreateController(
            new StubRequestBodyReader(CreateMessagesPayload(maxTokens: 4096)),
            new StubProxyEndpointService(),
            interceptProbeRequests: false,
            modelCatalog: catalogModels,
            codexModels: codexModels);
        codexController.HttpContext.Request.QueryString = QueryString.Create("client_version", "0.147.0");

        var codexAction = await codexController.Models();
        var codexResult = Assert.IsType<ObjectResult>(codexAction);
        Assert.Equal(200, codexResult.StatusCode);
        var codexPayload = Assert.IsType<Dictionary<string, object?>>(codexResult.Value);
        Assert.Equal(1, codexPayload.Count);
        Assert.True(codexPayload.ContainsKey("models"));
        Assert.False(codexPayload.ContainsKey("object"));
        Assert.False(codexPayload.ContainsKey("data"));

        var codexModelsList = Assert.IsType<List<Dictionary<string, object?>>>(codexPayload["models"]);
        var gpt55 = Assert.Single(codexModelsList, m =>
        {
            Assert.NotNull(m["slug"]);
            return "gpt-5.5".Equals(m["slug"]);
        });
        Assert.Equal("GPT-5.5 (catalog)", gpt55["display_name"]);
        Assert.Equal(1000000, gpt55["context_window"]);
        var claude = Assert.Single(codexModelsList, m =>
        {
            Assert.NotNull(m["slug"]);
            return "claude-opus-5".Equals(m["slug"]);
        });
        Assert.Equal("Claude Opus 5", claude["display_name"]);

        var regularController = CreateController(
            new StubRequestBodyReader(CreateMessagesPayload(maxTokens: 4096)),
            new StubProxyEndpointService(),
            interceptProbeRequests: false,
            modelCatalog: catalogModels,
            codexModels: codexModels);
        var regularAction = await regularController.Models();
        var regularResult = Assert.IsType<ObjectResult>(regularAction);
        Assert.Equal(200, regularResult.StatusCode);
        var regularPayload = Assert.IsType<Dictionary<string, object?>>(regularResult.Value);
        Assert.True(regularPayload.ContainsKey("object"));
        Assert.True(regularPayload.ContainsKey("data"));
        Assert.True(regularPayload.ContainsKey("models"));
    }

    [Fact]
    public async Task Models_AutoChannelScopedEntries_ReturnStableIdsAndNames()
    {
        var channelAId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var channelBId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var channelCId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var channelAIdText = ChannelScopedModelId.Build(channelAId, "gpt-6.1-sol");
        var channelBIdText = ChannelScopedModelId.Build(channelBId, "gpt-6.1-sol");
        var channelCIdText = ChannelScopedModelId.Build(channelCId, "gpt-6.1-sol");
        var catalogModels = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["slug"] = channelAIdText,
                ["display_name"] = "anyrouter/GPT-6.1-Sol",
                ["context_window"] = 272000L
            },
            new()
            {
                ["slug"] = channelBIdText,
                ["display_name"] = "AI福利站/GPT-6.1-Sol",
                ["context_window"] = 650000L
            },
            new()
            {
                ["slug"] = channelCIdText,
                ["display_name"] = "omniai/GPT-6.1-Sol",
                ["context_window"] = 800000L
            },
            new()
            {
                ["slug"] = "gpt-6.1-sol",
                ["display_name"] = "GPT-6.1-Sol",
                ["context_window"] = 1000000L
            }
        };
        var gptTemplateModels = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["slug"] = "gpt-6.1-sol",
                ["display_name"] = "Official GPT-6.1-Sol",
                ["context_window"] = 1200000L,
                ["base_instructions"] = "official instructions"
            },
            new()
            {
                ["slug"] = "gpt-5.5",
                ["display_name"] = "GPT-5.5"
            }
        };
        var capabilities = new List<ProxyModelCapabilityDto>
        {
            new(channelAIdText, false, channelAId, "anyrouter", "gpt-6.1-sol", 0, 0),
            new(channelBIdText, false, channelBId, "AI福利站", "gpt-6.1-sol", 1, 1),
            new(channelCIdText, false, channelCId, "omniai", "gpt-6.1-sol", 2, 2),
            new("gpt-6.1-sol", false, channelAId, "anyrouter", "gpt-6.1-sol", 0, 0)
        };
        var expectedIds = new[] { channelAIdText, channelBIdText, channelCIdText, "gpt-6.1-sol" };
        var expectedNames = new[]
        {
            "anyrouter/GPT-6.1-Sol",
            "AI福利站/GPT-6.1-Sol",
            "omniai/GPT-6.1-Sol",
            "GPT-6.1-Sol"
        };

        var regularController = CreateController(
            new StubRequestBodyReader(CreateMessagesPayload(maxTokens: 4096)),
            new StubProxyEndpointService(),
            interceptProbeRequests: false,
            modelCatalog: catalogModels,
            codexModels: new StubCodexOfficialModelCatalogService(gptTemplateModels),
            modelCapabilities: capabilities);
        var regularAction = await regularController.Models();
        var regularResult = Assert.IsType<ObjectResult>(regularAction);
        var regularPayload = Assert.IsType<Dictionary<string, object?>>(regularResult.Value);
        var data = Assert.IsType<List<object?>>(regularPayload["data"])
            .Cast<Dictionary<string, object?>>()
            .ToList();
        var regularModels = Assert.IsType<List<Dictionary<string, object?>>>(regularPayload["models"]);
        Assert.Equal(expectedIds, data.Select(model => model["id"]?.ToString()).ToArray());
        Assert.Equal(expectedNames, data.Select(model => model["display_name"]?.ToString()).ToArray());
        Assert.Equal(expectedIds, regularModels.Select(model => model["slug"]?.ToString()).ToArray());
        Assert.Equal(expectedNames, regularModels.Select(model => model["display_name"]?.ToString()).ToArray());

        var codexController = CreateController(
            new StubRequestBodyReader(CreateMessagesPayload(maxTokens: 4096)),
            new StubProxyEndpointService(),
            interceptProbeRequests: false,
            modelCatalog: catalogModels,
            codexModels: new StubCodexOfficialModelCatalogService(gptTemplateModels),
            modelCapabilities: capabilities);
        codexController.HttpContext.Request.QueryString = QueryString.Create("client_version", "0.160.0");
        var codexAction = await codexController.Models();
        var codexResult = Assert.IsType<ObjectResult>(codexAction);
        var codexPayload = Assert.IsType<Dictionary<string, object?>>(codexResult.Value);
        var codexModels = Assert.IsType<List<Dictionary<string, object?>>>(codexPayload["models"]);

        Assert.Equal(expectedIds, codexModels.Select(model => model["slug"]?.ToString()).ToArray());
        Assert.Equal(expectedNames, codexModels.Select(model => model["display_name"]?.ToString()).ToArray());
        Assert.DoesNotContain(codexModels, model => "gpt-5.5".Equals(model["slug"]));
        Assert.All(codexModels, model => Assert.Equal("official instructions", model["base_instructions"]));
        Assert.Equal(272000L, codexModels[0]["context_window"]);
        Assert.Equal(650000L, codexModels[1]["context_window"]);
        Assert.Equal(800000L, codexModels[2]["context_window"]);
        Assert.Equal(1000000L, codexModels[3]["context_window"]);
    }

    [Fact]
    public async Task Models_CodexClient_PrefersCatalogLengthsOverTemplateLengths()
    {
        var catalogModels = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["slug"] = "gpt-6-luna",
                ["display_name"] = "GPT-6 Luna (catalog)",
                ["context_window"] = 272000L,
                ["max_context_window"] = 872000L,
                ["effective_context_window_percent"] = 95L,
                ["truncation_policy"] = new Dictionary<string, object?>
                {
                    ["mode"] = "tokens",
                    ["limit"] = 10000L
                }
            }
        };
        var gptTemplateModels = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["slug"] = "gpt-6-luna",
                ["display_name"] = "GPT-6 Luna (template)",
                ["context_window"] = 1000000L,
                ["max_context_window"] = 1000000L,
                ["truncation_policy"] = new Dictionary<string, object?>
                {
                    ["mode"] = "tokens",
                    ["limit"] = 1000000L
                }
            }
        };

        var controller = CreateController(
            new StubRequestBodyReader(CreateMessagesPayload(maxTokens: 4096)),
            new StubProxyEndpointService(),
            interceptProbeRequests: false,
            modelCatalog: catalogModels,
            codexModels: new StubCodexOfficialModelCatalogService(gptTemplateModels));
        controller.HttpContext.Request.QueryString = QueryString.Create("client_version", "0.147.0");

        var action = await controller.Models();
        var result = Assert.IsType<ObjectResult>(action);
        Assert.Equal(200, result.StatusCode);
        var payload = Assert.IsType<Dictionary<string, object?>>(result.Value);
        var models = Assert.IsType<List<Dictionary<string, object?>>>(payload["models"]);

        var luna = Assert.Single(models, model => "gpt-6-luna".Equals(model["slug"]));
        // 模板提供 Codex 契约，公开标识和展示名称以路由目录为准。
        Assert.Equal("GPT-6 Luna (catalog)", luna["display_name"]);
        // 上下文长度以数据库目录为准。
        Assert.Equal(272000L, luna["context_window"]);
        Assert.Equal(872000L, luna["max_context_window"]);
        Assert.Equal(95L, luna["effective_context_window_percent"]);
        var truncation = Assert.IsType<Dictionary<string, object?>>(luna["truncation_policy"]);
        Assert.Equal(10000L, truncation["limit"]);
    }

    [Fact]
    public async Task Models_CodexClient_KeepsTemplateLengthsWhenCatalogOmitsThem()
    {
        var catalogModels = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["slug"] = "gpt-5.5",
                ["display_name"] = "GPT-5.5 (catalog)"
            }
        };
        var gptTemplateModels = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["slug"] = "gpt-5.5",
                ["display_name"] = "GPT-5.5 (template)",
                ["context_window"] = 1000000L,
                ["max_context_window"] = 1000000L
            }
        };

        var controller = CreateController(
            new StubRequestBodyReader(CreateMessagesPayload(maxTokens: 4096)),
            new StubProxyEndpointService(),
            interceptProbeRequests: false,
            modelCatalog: catalogModels,
            codexModels: new StubCodexOfficialModelCatalogService(gptTemplateModels));
        controller.HttpContext.Request.QueryString = QueryString.Create("client_version", "0.147.0");

        var action = await controller.Models();
        var result = Assert.IsType<ObjectResult>(action);
        var payload = Assert.IsType<Dictionary<string, object?>>(result.Value);
        var models = Assert.IsType<List<Dictionary<string, object?>>>(payload["models"]);

        var gpt55 = Assert.Single(models, model => "gpt-5.5".Equals(model["slug"]));
        Assert.Equal(1000000L, gpt55["context_window"]);
        Assert.Equal(1000000L, gpt55["max_context_window"]);
    }

    [Fact]
    public async Task Models_CodexClient_KeepsOnlyBaseInstructionsAndStaysUnderClientLimit()
    {
        // 验证可路由目录同时包含自定义模型和官方 GPT 模型时仍低于 Codex 1 MiB 上限。
        // 同一模型的 base_instructions 与 model_messages.instructions_template 同时下发时，
        // 响应约 1.07 MB，超过 Codex 客户端 1 MiB 上限；客户端会整份丢弃目录并回退内置元数据
        // (272000 × 95% = 258400)，表现为上下文只用到约 246k 就触发压缩。
        var catalogModels = new List<Dictionary<string, object?>>();
        for (var index = 0; index < 11; index++)
        {
            catalogModels.Add(BuildContractModel($"catalog-model-{index}", 650000L));
        }

        var officialCatalog = CreateOfficialCatalogService();
        catalogModels.AddRange(officialCatalog.BuildCodexGptModels().Take(11));
        var capabilities = catalogModels
            .Select(model => new ProxyModelCapabilityDto(
                Convert.ToString(model["slug"]) ?? string.Empty,
                false,
                Guid.NewGuid(),
                "test-channel",
                Convert.ToString(model["slug"]) ?? string.Empty))
            .ToList();

        var controller = CreateController(
            new StubRequestBodyReader(CreateMessagesPayload(maxTokens: 4096)),
            new StubProxyEndpointService(),
            interceptProbeRequests: false,
            modelCatalog: catalogModels,
            codexModels: officialCatalog,
            modelCapabilities: capabilities);
        controller.HttpContext.Request.QueryString = QueryString.Create("client_version", "0.160.0");

        var action = await controller.Models();
        var result = Assert.IsType<ObjectResult>(action);
        Assert.Equal(200, result.StatusCode);
        var payload = Assert.IsType<Dictionary<string, object?>>(result.Value);
        var models = Assert.IsType<List<Dictionary<string, object?>>>(payload["models"]);
        Assert.Equal(22, models.Count);

        foreach (var model in models)
        {
            var instructions = Assert.IsType<string>(model["base_instructions"]);
            Assert.NotEmpty(instructions);
            Assert.DoesNotContain("{{ personality }}", instructions);

            if (!model.TryGetValue("model_messages", out var modelMessagesValue))
            {
                continue;
            }

            var modelMessages = Assert.IsType<Dictionary<string, object?>>(modelMessagesValue);
            Assert.NotEmpty(modelMessages);
            Assert.False(modelMessages.ContainsKey("instructions_template"));
            Assert.False(modelMessages.ContainsKey("instructions_variables"));
        }

        // model_messages 可能直接引用共享单例，归一化必须复制而非原地删键。
        Assert.True(CodexModelInstructions.ModelMessages.ContainsKey("instructions_template"));
        Assert.True(CodexModelInstructions.ModelMessages.ContainsKey("instructions_variables"));

        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        Assert.True(
            bytes.Length < 1024 * 1024,
            $"Codex 客户端模型目录上限 1 MiB，当前为 {bytes.Length} 字节。");
    }

    [Fact]
    public async Task Models_CodexClient_RemovesInstructionVariablesWithoutTemplate()
    {
        static Dictionary<string, object?> ModelMessages(bool includeApprovals) =>
            includeApprovals
                ? new Dictionary<string, object?>
                {
                    ["approvals"] = new Dictionary<string, object?>(),
                    ["instructions_variables"] = new Dictionary<string, object?>
                    {
                        ["personality_default"] = "unused"
                    }
                }
                : new Dictionary<string, object?>
                {
                    ["instructions_variables"] = new Dictionary<string, object?>
                    {
                        ["personality_default"] = "unused"
                    }
                };

        var catalogModels = new List<Dictionary<string, object?>>
        {
            new() { ["slug"] = "gpt-vars-only", ["display_name"] = "Vars only" },
            new() { ["slug"] = "gpt-with-behavior", ["display_name"] = "With behavior" }
        };
        var templateModels = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["slug"] = "gpt-vars-only",
                ["display_name"] = "Vars only",
                ["base_instructions"] = "base instructions",
                ["model_messages"] = ModelMessages(includeApprovals: false)
            },
            new()
            {
                ["slug"] = "gpt-with-behavior",
                ["display_name"] = "With behavior",
                ["base_instructions"] = "base instructions",
                ["model_messages"] = ModelMessages(includeApprovals: true)
            }
        };

        var controller = CreateController(
            new StubRequestBodyReader(CreateMessagesPayload(maxTokens: 4096)),
            new StubProxyEndpointService(),
            interceptProbeRequests: false,
            modelCatalog: catalogModels,
            codexModels: new StubCodexOfficialModelCatalogService(templateModels));
        controller.HttpContext.Request.QueryString = QueryString.Create("client_version", "0.171.0");

        var action = await controller.Models();
        var result = Assert.IsType<ObjectResult>(action);
        var payload = Assert.IsType<Dictionary<string, object?>>(result.Value);
        var models = Assert.IsType<List<Dictionary<string, object?>>>(payload["models"]);

        var varsOnly = Assert.Single(models, model => "gpt-vars-only".Equals(model["slug"]));
        Assert.Equal("base instructions", varsOnly["base_instructions"]);
        Assert.False(varsOnly.ContainsKey("model_messages"));

        var withBehavior = Assert.Single(models, model => "gpt-with-behavior".Equals(model["slug"]));
        var modelMessages = Assert.IsType<Dictionary<string, object?>>(withBehavior["model_messages"]);
        Assert.True(modelMessages.ContainsKey("approvals"));
        Assert.False(modelMessages.ContainsKey("instructions_template"));
        Assert.False(modelMessages.ContainsKey("instructions_variables"));
    }

    [Fact]
    public async Task Models_RegularClient_KeepsOnlyBaseInstructions()
    {
        static Dictionary<string, object?> Vars() => new()
        {
            ["personality_default"] = "unused"
        };

        var catalogModels = new List<Dictionary<string, object?>>
        {
            new()
            {
                ["slug"] = "gpt-base",
                ["display_name"] = "Base",
                ["base_instructions"] = "base {{ personality }} instructions",
                ["model_messages"] = new Dictionary<string, object?>
                {
                    ["approvals"] = new Dictionary<string, object?>(),
                    ["instructions_template"] = "template",
                    ["instructions_variables"] = Vars()
                }
            },
            new()
            {
                ["slug"] = "gpt-template-only",
                ["display_name"] = "Template only",
                ["model_messages"] = new Dictionary<string, object?>
                {
                    ["instructions_template"] = "template only instructions",
                    ["instructions_variables"] = Vars()
                }
            },
            new()
            {
                ["slug"] = "gpt-vars-only",
                ["display_name"] = "Vars only",
                ["base_instructions"] = "base instructions",
                ["model_messages"] = new Dictionary<string, object?>
                {
                    ["instructions_variables"] = Vars()
                }
            }
        };

        var controller = CreateController(
            new StubRequestBodyReader(CreateMessagesPayload(maxTokens: 4096)),
            new StubProxyEndpointService(),
            interceptProbeRequests: false,
            modelCatalog: catalogModels);

        var action = await controller.Models();
        var result = Assert.IsType<ObjectResult>(action);
        var payload = Assert.IsType<Dictionary<string, object?>>(result.Value);
        var models = Assert.IsType<List<Dictionary<string, object?>>>(payload["models"]);

        var baseModel = Assert.Single(models, model => "gpt-base".Equals(model["slug"]));
        Assert.Equal("base  instructions", baseModel["base_instructions"]);
        var baseMessages = Assert.IsType<Dictionary<string, object?>>(baseModel["model_messages"]);
        Assert.True(baseMessages.ContainsKey("approvals"));
        Assert.False(baseMessages.ContainsKey("instructions_template"));
        Assert.False(baseMessages.ContainsKey("instructions_variables"));

        var templateOnly = Assert.Single(models, model => "gpt-template-only".Equals(model["slug"]));
        Assert.Equal("template only instructions", templateOnly["base_instructions"]);
        Assert.False(templateOnly.ContainsKey("model_messages"));

        var varsOnly = Assert.Single(models, model => "gpt-vars-only".Equals(model["slug"]));
        Assert.Equal("base instructions", varsOnly["base_instructions"]);
        Assert.False(varsOnly.ContainsKey("model_messages"));
    }

    private static Dictionary<string, object?> BuildContractModel(string slug, long contextWindow)
    {
        var model = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["slug"] = slug,
            ["display_name"] = slug,
            ["context_window"] = contextWindow
        };
        CodexModelCatalogContract.Apply(model, supportsImage: false);
        return model;
    }

    private static CodexOfficialModelCatalogService CreateOfficialCatalogService()
    {
        var webRoot = Path.Combine(
            FindRepositoryRoot(),
            "opencodex_proxy",
            "src",
            "Presentation",
            "OpenCodex.Api",
            "wwwroot");
        return new CodexOfficialModelCatalogService(
            new TestWebHostEnvironment { WebRootPath = webRoot, ContentRootPath = webRoot },
            NullLogger<CodexOfficialModelCatalogService>.Instance);
    }

    private static string FindRepositoryRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                var marker = Path.Combine(
                    directory.FullName,
                    "opencodex_proxy",
                    "src",
                    "Presentation",
                    "OpenCodex.Api",
                    "wwwroot",
                    "ocxp_codex_official_models.json");
                if (File.Exists(marker))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }
        }

        throw new InvalidOperationException("Unable to locate the OpenCodex repository root.");
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "OpenCodex.Api.Tests";

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

        public string WebRootPath { get; set; } = string.Empty;

        public string EnvironmentName { get; set; } = "Development";

        public string ContentRootPath { get; set; } = string.Empty;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static ProxyController CreateController(
        IRequestBodyReader bodyReader,
        StubProxyEndpointService proxy,
        bool interceptProbeRequests,
        IReadOnlyList<Dictionary<string, object?>>? modelCatalog = null,
        ICodexOfficialModelCatalogService? codexModels = null,
        IProxyLogService? logs = null,
        bool simulatesMultiAgent = false,
        IReadOnlyList<ProxyRouteDto>? routeCandidates = null,
        IModelCatalogService? catalogService = null,
        IReadOnlyList<ProxyModelCapabilityDto>? modelCapabilities = null)
    {
        var proxyService = new ProxyService(
            bodyReader,
            proxy,
            new StubProxyIdentityContext(),
            new StubProxyRouteService(routeCandidates, modelCapabilities),
            catalogService ?? new StubModelCatalogService(modelCatalog, simulatesMultiAgent),
            codexModels ?? new StubCodexOfficialModelCatalogService(),
            new StubProxySettingsService(interceptProbeRequests),
            logs ?? new StubProxyLogService());
        var controller = new ProxyController(proxyService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
        controller.HttpContext.Request.Method = HttpMethods.Post;
        controller.HttpContext.Request.Path = "/v1/messages";
        return controller;
    }

    private sealed class StubCodexOfficialModelCatalogService : ICodexOfficialModelCatalogService
    {
        private readonly IReadOnlyList<Dictionary<string, object?>> _models;

        public StubCodexOfficialModelCatalogService(IReadOnlyList<Dictionary<string, object?>>? models = null)
        {
            _models = models ?? [];
        }

        public IReadOnlyList<Dictionary<string, object?>> BuildCodexGptModels()
        {
            return _models;
        }
    }

    private static Dictionary<string, object?> CreateMessagesPayload(int maxTokens)
    {
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["model"] = "claude-opus-5",
            ["max_tokens"] = maxTokens,
            ["messages"] = new List<object?>
            {
                new Dictionary<string, object?>
                {
                    ["role"] = "user",
                    ["content"] = "ping"
                }
            }
        };
    }

    private sealed class StubRequestBodyReader : IRequestBodyReader
    {
        private readonly Dictionary<string, object?> _payload;

        public StubRequestBodyReader(Dictionary<string, object?> payload)
        {
            _payload = payload;
        }

        public Task<Dictionary<string, object?>?> ReadJsonObjectAsync(
            HttpRequest request,
            CancellationToken cancellationToken = default)
        {
            request.Body = new MemoryStream(
                System.Text.Encoding.UTF8.GetBytes(
                    "{\"model\":\"claude-opus-5\",\"max_tokens\":1}"));
            return ReadAndReturnPayloadAsync(request, cancellationToken);
        }

        private async Task<Dictionary<string, object?>?> ReadAndReturnPayloadAsync(
            HttpRequest request,
            CancellationToken cancellationToken)
        {
            await new RequestBodyReader().ReadJsonObjectAsync(request, cancellationToken);
            return _payload;
        }
    }

    private sealed class StubProxyEndpointService : IProxyEndpointService
    {
        public bool Called { get; private set; }

        public Task<ProxyEndpointResult> ProxyAsync(ProxyEndpointContext context)
        {
            Called = true;
            return Task.FromResult(new ProxyEndpointResult(
                200,
                new Dictionary<string, object?>
                {
                    ["routed"] = "forwarded"
                },
                IsEmpty: false));
        }
    }

    private sealed class StubProxyLogService : IProxyLogService
    {
        public ProxyLogContext? LastContext { get; private set; }

        public ProxyRequestMetadata? LastRequestMetadata { get; private set; }

        public Guid CreateQueuedLog(ProxyRequestLogQueuedContext context) => throw new NotSupportedException();

        public void MarkProcessing(Guid requestLogId, ProxyRequestLogProcessingContext context) => throw new NotSupportedException();

        public Task CompleteLogAsync(Guid requestLogId, ProxyLogContext context, ProxyRequestMetadata request)
            => throw new NotSupportedException();

        public Task<Guid> WriteLogAsync(ProxyLogContext context, ProxyRequestMetadata request)
        {
            LastContext = context;
            LastRequestMetadata = request;
            return Task.FromResult(Guid.NewGuid());
        }

        public Task<Guid> WriteLogAsync(ProxyRequestLogContext context) => throw new NotSupportedException();
    }

    private sealed class StubProxyIdentityContext : IProxyIdentityContext
    {
        private static readonly ProxyIdentity Identity = new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "admin",
            "superadmin");

        public bool IsAuthenticated => true;

        public ProxyIdentity? Current => Identity;

        public ProxyIdentity RequireIdentity()
        {
            return Identity;
        }
    }

    private sealed class StubProxyRouteService : IProxyRouteService
    {
        private readonly IReadOnlyList<ProxyRouteDto> _candidates;
        private readonly IReadOnlyList<ProxyModelCapabilityDto> _modelCapabilities;

        public StubProxyRouteService(
            IReadOnlyList<ProxyRouteDto>? candidates = null,
            IReadOnlyList<ProxyModelCapabilityDto>? modelCapabilities = null)
        {
            _candidates = candidates ?? [];
            _modelCapabilities = modelCapabilities ?? [];
        }

        public Task<IReadOnlyList<ProxyRouteDto>> ListRouteCandidatesAsync(
            string ownerUsername,
            string? model)
        {
            return Task.FromResult(_candidates);
        }

        public Task<VisionTransferRoutesDto> ListVisionTransferRoutesAsync(string ownerUsername)
        {
            return Task.FromResult(VisionTransferRoutesDto.NotConfigured());
        }

        public Task<IReadOnlyList<ProxyModelCapabilityDto>> ListModelCapabilitiesAsync(string ownerUsername)
        {
            return Task.FromResult(_modelCapabilities);
        }
    }

    private sealed class StubModelCatalogService : IModelCatalogService
    {
        private readonly IReadOnlyList<Dictionary<string, object?>> _modelCatalog;
        private readonly bool _simulatesMultiAgent;
        public bool? ChannelSimulation { get; init; }
        public List<(Guid? ChannelId, string Model, string? UpstreamModel)> ChannelCalls { get; } = [];

        public StubModelCatalogService(
            IReadOnlyList<Dictionary<string, object?>>? modelCatalog = null,
            bool simulatesMultiAgent = false)
        {
            _modelCatalog = modelCatalog ?? [];
            _simulatesMultiAgent = simulatesMultiAgent;
        }

        public bool SimulatesMultiAgent(string model) => _simulatesMultiAgent;

        public bool SimulatesMultiAgent(Guid? channelId, string model, string? upstreamModel)
        {
            ChannelCalls.Add((channelId, model, upstreamModel));
            return ChannelSimulation ?? _simulatesMultiAgent;
        }

        public ApiOpResult<ModelProviderListResponse> ListProviders(bool includeDisabled = false)
        {
            throw new NotSupportedException();
        }

        public ApiOpResult<ModelProviderResponsePayload> CreateProvider(ModelProviderUpsertRequest request)
        {
            throw new NotSupportedException();
        }

        public ApiOpResult<ModelProviderResponsePayload> UpdateProvider(Guid id, ModelProviderUpsertRequest request)
        {
            throw new NotSupportedException();
        }

        public ApiOpResult<ModelProviderResponsePayload> DeleteProvider(Guid id)
        {
            throw new NotSupportedException();
        }

        public ApiOpResult<ModelInfoListResponse> ListModels(string? query, string? providerCode, bool? enabled)
        {
            return ApiOpResult<ModelInfoListResponse>.Succeed(new ModelInfoListResponse([]));
        }

        public ApiOpResult<IReadOnlyList<SelectOption<string>>> ListModelSelectOptions(string? query)
        {
            return ApiOpResult<IReadOnlyList<SelectOption<string>>>.Succeed([]);
        }

        public IReadOnlyList<Dictionary<string, object?>> BuildProxyModelCatalog(
            IReadOnlyList<ProxyModelCapabilityDto> routedModels)
        {
            return _modelCatalog;
        }

        public ApiOpResult<ModelInfoResponsePayload> ReadModelInfoById(Guid id)
        {
            throw new NotSupportedException();
        }

        public ApiOpResult<ModelInfoResponsePayload> CreateModel(ModelInfoCreateRequest request)
        {
            throw new NotSupportedException();
        }

        public ApiOpResult<ModelInfoResponsePayload> UpdateModel(Guid id, ModelInfoUpdateRequest request)
        {
            throw new NotSupportedException();
        }

        public ApiOpResult<ModelInfoResponsePayload> DeleteModel(Guid id)
        {
            throw new NotSupportedException();
        }

        public ApiOpResult<ModelBatchActionResult> BatchModels(ModelBatchActionRequest request)
        {
            throw new NotSupportedException();
        }

        public ApiOpResult<ModelCatalogTransferDocument> ExportModelCatalog()
        {
            throw new NotSupportedException();
        }

        public ApiOpResult<ModelCatalogImportResult> ImportModelCatalog(
            ModelCatalogTransferDocument document,
            bool dryRun)
        {
            throw new NotSupportedException();
        }

        public ApiOpResult<ModelCatalogImportResult> ImportModelCatalog(
            ModelCatalogTransferDocument document,
            bool dryRun,
            ModelCatalogImportOptions options)
        {
            throw new NotSupportedException();
        }

        public ApiOpResult<ChannelModelInfoListResponse> ListChannelModelInfos(Guid channelId)
        {
            throw new NotSupportedException();
        }

        public ApiOpResult<ChannelModelInfoResponsePayload> UpsertChannelModelInfo(
            Guid channelId,
            ChannelModelInfoUpsertRequest request)
        {
            throw new NotSupportedException();
        }

        public ApiOpResult DeleteChannelModelInfo(Guid channelId, Guid id)
        {
            throw new NotSupportedException();
        }

        public bool SupportsImage(Guid? channelId, string? upstreamModel)
        {
            throw new NotSupportedException();
        }

        public bool SupportsImage(Guid? channelId, string? model, string? upstreamModel)
        {
            throw new NotSupportedException();
        }

       public Task<ModelPricingCalculationResult> CalculateCostAsync(
           Guid? channelId,
           string? requestModel,
           string? upstreamModel,
           ModelUsageVector usage,
           DateTimeOffset billingInstant)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class StubProxySettingsService : IProxySettingsService
    {
        private readonly bool _interceptProbeRequests;

        public StubProxySettingsService(bool interceptProbeRequests)
        {
            _interceptProbeRequests = interceptProbeRequests;
        }

        public bool GetBool(string key, bool fallback)
        {
            return key == "intercept_probe_requests" ? _interceptProbeRequests : fallback;
        }

        public decimal GetDecimal(string key, decimal fallback)
        {
            return fallback;
        }

        public Task<ApiOpResult<Dictionary<string, string>>> GetAllAsync()
        {
            return Task.FromResult(ApiOpResult<Dictionary<string, string>>.Succeed(
                new Dictionary<string, string>
                {
                    ["intercept_probe_requests"] = _interceptProbeRequests.ToString()
                }));
        }

        public Task<ApiOpResult> SetAsync(string key, string value)
        {
            return Task.FromResult(ApiOpResult.Succeed());
        }
    }
}
