namespace OpenCodex.Core.Config;

public static class OpenCodexConfig
{
    public const int DefaultRetryCount = 3;

    public static readonly HashSet<string> ChannelTypes = new(StringComparer.Ordinal)
    {
        "responses",
        "chat",
        "messages",
        "images"
    };

    public static readonly HashSet<string> AuthModes = new(StringComparer.Ordinal)
    {
        "config",
        "none"
    };

    public static readonly HashSet<string> ConfigFields = new(StringComparer.Ordinal)
    {
        "channels"
    };

    public static readonly HashSet<string> CompatFields = new(StringComparer.Ordinal)
    {
        "enable_apply_patch_prompt_compat",
        "preserve_thinking_history",
        "map_developer_to_system",
       "rename_params",
        "drop_params",
        "drop_tool_types",
        "force_params",
        "default_params",
        "unsupported_params",
        "images_api_dialect",
        "multi_agent_v2_mode",
        "ws_mode"
    };

    public static readonly HashSet<string> MultiAgentV2Modes = new(StringComparer.Ordinal)
    {
        "passthrough",
        "downgrade",
        "reject"
    };

    public static readonly HashSet<string> ResponsesWsModes = new(StringComparer.Ordinal)
    {
        "auto",
        "context_pool",
        "passthrough",
        "off"
    };

    public static readonly HashSet<string> ImagesApiDialects = new(StringComparer.Ordinal)
    {
        "openai",
        "xai"
    };
}
