using System.Text.Json;
using System.Threading.Channels;
using CsVideoEditing.Edl;

namespace CsVideoEditing.Events;

public record SseEvent(string EventName, string Data);

/// <summary>SSE 广播中心（02-API契约 2.14）：所有端点向订阅者推送事件。</summary>
public class SseHub
{
    private readonly object _lock = new();
    private readonly List<Channel<SseEvent>> _subscribers = [];

    public ChannelReader<SseEvent> Subscribe(out IDisposable handle)
    {
        var ch = Channel.CreateUnbounded<SseEvent>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        lock (_lock) _subscribers.Add(ch);
        handle = new Unsubscriber(this, ch);
        return ch.Reader;
    }

    public void Publish(string eventName, object payload)
    {
        var json = JsonSerializer.Serialize(payload, EdlJson.Options);
        var ev = new SseEvent(eventName, Compact(json));
        List<Channel<SseEvent>> snapshot;
        lock (_lock) snapshot = [.. _subscribers];
        foreach (var ch in snapshot) ch.Writer.TryWrite(ev);
    }

    private static string Compact(string prettyJson)
    {
        // 转为单行，满足 SSE data 单行约定
        var node = System.Text.Json.Nodes.JsonNode.Parse(prettyJson);
        return node?.ToJsonString() ?? "{}";
    }

    private sealed class Unsubscriber(SseHub hub, Channel<SseEvent> ch) : IDisposable
    {
        public void Dispose()
        {
            lock (hub._lock) hub._subscribers.Remove(ch);
            ch.Writer.TryComplete();
        }
    }
}