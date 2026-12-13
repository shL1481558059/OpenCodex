using Microsoft.AspNetCore.Mvc;
using OpenCodex.Api.Infrastructure;

namespace OpenCodex.Api.Services;

public sealed partial class MultiAgentResponseService
{
    /// <summary>
    /// 认证后建立连接资源范围，会话处理负责收发/响应/状态，退出时按原顺序释放连接资源。
    /// </summary>
    public async Task<IActionResult> ResponsesWebSocket()
    {
        if (!HttpContext.WebSockets.IsWebSocketRequest)
            return new NotFoundResult();

        var identity = identityContext.RequireIdentity();
        var metadata = ProxyRequestMetadataFactory.FromHttpRequest(Request, HttpContext.Connection.RemoteIpAddress?.ToString());
        using var socket = await HttpContext.WebSockets.AcceptWebSocketAsync();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
        using var sendGate = new SemaphoreSlim(1, 1);
        var ct = stop.Token;
        var maximumBytes = ProxyRequestLimits.ResolveMaxRequestBodyBytes(configuration);
        var connection = new ResponsesWebSocketState();
        var session = new ResponsesWebSocketSession(
            this, connection, socket, stop, sendGate, ct, store, metadata, logger, HttpContext, identity, catalog);
        var streamingLimits = StreamingOptions();
        if (streamingLimits.MaxPendingInjections <= 0 || streamingLimits.MaxPendingInjectionBytes <= 0
            || streamingLimits.MaxPendingInjectionBytes > long.MaxValue / 8)
            throw new InvalidOperationException("Invalid injection queue limits.");
        return await session.RunConnectionAsync(maximumBytes, streamingLimits);
    }

}
