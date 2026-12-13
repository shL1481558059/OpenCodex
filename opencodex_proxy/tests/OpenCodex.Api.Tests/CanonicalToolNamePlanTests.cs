using OpenCodex.ProtocolConversion;
using OpenCodex.ProtocolConversion.Errors;
using Xunit;
using D = System.Collections.Generic.Dictionary<string, object?>;

namespace OpenCodex.Api.Tests;

public sealed class CanonicalToolNamePlanTests
{
    [Fact]
    public void NativeMcpDoesNotCreateClientToolMapping()
    {
        var plan = Plan(new D { ["type"] = "mcp", ["server_label"] = "weather" });
        Assert.Empty(plan.Mappings);
    }

    [Fact]
    public void BareNameCollisionUsesNamespaces()
    {
        var plan = Plan(Namespace("alpha", "lookup"), Namespace("beta", "lookup"));
        Assert.Equal("alpha__lookup", plan.Resolve("lookup", "alpha").WireName);
        Assert.Equal("beta__lookup", plan.Resolve("lookup", "beta").WireName);
        Assert.Equal("lookup", plan.Mappings["alpha__lookup"].ResponsesName);
        Assert.Equal("alpha", plan.Mappings["alpha__lookup"].Namespace);
    }

    [Fact]
    public void LiteralDeclarationPrecedesGeneratedAlias()
    {
        var plan = Plan(Function("alpha__lookup"), Namespace("alpha", "lookup"));
        Assert.Equal("lookup", plan.Resolve("lookup", "alpha").WireName);
        Assert.Equal("alpha__lookup", plan.Mappings["alpha__lookup"].ResponsesName);
        Assert.Null(plan.Mappings["alpha__lookup"].Namespace);
        Assert.Equal("lookup", plan.Mappings["alpha.lookup"].ResponsesName);
    }

    [Fact]
    public void DeclaredLeafWithSeparatorIsNotSplit()
    {
        var plan = Plan(Function("nested__lookup"), Namespace("alpha", "nested__lookup"));
        var entry = plan.Resolve("nested__lookup", "alpha");
        Assert.Equal("alpha__nested__lookup", entry.WireName);
        Assert.Equal("nested__lookup", entry.ResponsesName);
        Assert.Equal("alpha", entry.Namespace);
    }

    [Fact]
    public void DuplicateIdentityAcrossNativeScopesKeepsError()
    {
        var error = Assert.Throws<BadRequestException>(() => Plan(Function("lookup"),
            new D { ["type"] = "custom", ["name"] = "lookup" }));
        Assert.Contains("Duplicate tool identity", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LiteralAndNamespacedWireCollisionKeepsError()
    {
        var error = Assert.Throws<BadRequestException>(() =>
            Plan(Function("alpha__lookup"), Namespace("alpha", "lookup"), Namespace("beta", "lookup")));
        Assert.Contains("resolve to the same wire name", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NumericFunctionNameKeepsPermissiveEmptyIdentity()
    {
        var plan = Plan(Function(17));
        var entry = plan.Resolve("", null);
        Assert.Equal("", entry.WireName);
        Assert.Equal("", entry.ResponsesName);
    }

    [Fact]
    public void AmbiguousGeneratedAliasDoesNotResolve()
    {
        var plan = Plan(Namespace("alpha__beta", "gamma"), Namespace("alpha", "beta__gamma"));
        Assert.True(plan.Mappings["alpha__beta__gamma"].IsAmbiguous);
        Assert.False(plan.TryResolveInbound("alpha__beta__gamma", null, out _));
    }

    private static ProtocolConverter.ToolWireNamePlan Plan(params object?[] tools) =>
        ProtocolConverter.BuildResponsesToolWireNamePlan(new D { ["tools"] = tools.ToList() });

    private static D Function(object name) => new() { ["type"] = "function", ["name"] = name };

    private static D Namespace(string name, string leaf) => new()
    {
        ["type"] = "namespace", ["name"] = name, ["tools"] = new List<object?> { Function(leaf) }
    };
}
