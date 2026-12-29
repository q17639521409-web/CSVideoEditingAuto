using System.Text;
using CsVideoEditing.Events;

namespace CsVideoEditing.Api;

public static class EventEndpoints
{
    public static void MapEventEndpoints(this WebApplication app)
    {
        app.MapGet("/api/events", async (HttpContext ctx, SseHub hub, ILoggerFactory loggerFactory) =>
        {
            var logger = loggerFactory.CreateLogger("SseEvents");
            ctx.Response.ContentType = "text/event-stream; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";

            var reader = hub.Subscribe(out var subscription);
            using (subscription)
            {
                try
                {
                    await WriteAsync(ctx, ": connected\n\n");
                    var ct = ctx.RequestAborted;
                    while (!ct.IsCancellationRequested)
                    {
                        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
                        bool hasData;
                        try
                        {
                            hasData = await reader.WaitToReadAsync(timeoutCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                        {
                            await WriteAsync(ctx, ": ping\n\n").ConfigureAwait(false); // 15s 心跳
                            continue;
                        }
                        if (!hasData) break;

                        var sb = new StringBuilder();
                        while (reader.TryRead(out var ev))
                            sb.Append("event: ").Append(ev.EventName).Append('\n').Append("data: ").Append(ev.Data).Append("\n\n");
                        if (sb.Length > 0) await WriteAsync(ctx, sb.ToString()).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    // 客户端断开，正常结束
                }
                catch (IOException ex)
                {
                    logger.LogDebug(ex, "SSE 连接断开");
                }
            }
        });
    }

    private static async Task WriteAsync(HttpContext ctx, string text)
    {
        await ctx.Response.WriteAsync(text, ctx.RequestAborted).ConfigureAwait(false);
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted).ConfigureAwait(false);
    }
}