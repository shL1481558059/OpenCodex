namespace OpenCodex.Api.Infrastructure;

public sealed class DeploymentConnectionMetrics
{
    private long activeSseConnections;
    private long activeWebSocketConnections;

    public long ActiveSseConnections => Interlocked.Read(ref activeSseConnections);
    public long ActiveWebSocketConnections => Interlocked.Read(ref activeWebSocketConnections);

    public void SseConnectionStarted() => Interlocked.Increment(ref activeSseConnections);
    public void SseConnectionEnded() => Interlocked.Decrement(ref activeSseConnections);
    public void WebSocketConnectionStarted() => Interlocked.Increment(ref activeWebSocketConnections);
    public void WebSocketConnectionEnded() => Interlocked.Decrement(ref activeWebSocketConnections);
}

public sealed class DeploymentConnectionMiddleware(
    RequestDelegate next,
    DeploymentConnectionMetrics metrics)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var isWebSocket = context.WebSockets.IsWebSocketRequest;
        var sseConnectionStarted = 0;

        if (isWebSocket)
        {
            metrics.WebSocketConnectionStarted();
        }
        else
        {
            context.Response.OnStarting(() =>
            {
                if (context.Response.ContentType?.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase) == true
                    && Interlocked.Exchange(ref sseConnectionStarted, 1) == 0)
                {
                    metrics.SseConnectionStarted();
                }
                return Task.CompletedTask;
            });
        }

        try
        {
            await next(context);
        }
        finally
        {
            if (isWebSocket)
            {
                metrics.WebSocketConnectionEnded();
            }
            if (Interlocked.Exchange(ref sseConnectionStarted, 0) == 1)
            {
                metrics.SseConnectionEnded();
            }
        }
    }
}
