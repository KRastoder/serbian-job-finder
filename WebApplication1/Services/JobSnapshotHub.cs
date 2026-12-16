using System.Collections.Concurrent;
using System.Threading.Channels;

namespace SerbianJobFinder.Services;

public sealed record JobSnapshotEvent(DateTimeOffset FetchedAt);

/// <summary>
/// In-memory fan-out for finished snapshot rebuilds. HTTP polling remains the
/// fallback; the SSE endpoint uses this hub to tell connected clients that a
/// fresh snapshot is ready without sending the whole job list over the wire.
/// </summary>
public sealed class JobSnapshotHub
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, Channel<JobSnapshotEvent>>> _subscribers =
        new(StringComparer.Ordinal);

    public Subscription Subscribe(string roleId, bool fresh)
    {
        var key = Key(roleId, fresh);
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<JobSnapshotEvent>(new BoundedChannelOptions(8)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

        var subscribers = _subscribers.GetOrAdd(
            key,
            _ => new ConcurrentDictionary<Guid, Channel<JobSnapshotEvent>>());
        subscribers[id] = channel;

        return new Subscription(this, key, id, channel.Reader);
    }

    public void Publish(string roleId, bool fresh, JobSnapshotEvent snapshot)
    {
        if (!_subscribers.TryGetValue(Key(roleId, fresh), out var subscribers))
        {
            return;
        }

        foreach (var subscriber in subscribers.Values)
        {
            subscriber.Writer.TryWrite(snapshot);
        }
    }

    private void Unsubscribe(string key, Guid id)
    {
        if (!_subscribers.TryGetValue(key, out var subscribers))
        {
            return;
        }

        subscribers.TryRemove(id, out _);

        if (subscribers.IsEmpty)
        {
            _subscribers.TryRemove(key, out _);
        }
    }

    private static string Key(string roleId, bool fresh) =>
        $"{roleId}:{(fresh ? "fresh" : "full")}";

    public sealed class Subscription : IDisposable
    {
        private readonly JobSnapshotHub _hub;
        private readonly string _key;
        private readonly Guid _id;
        private bool _disposed;

        internal Subscription(
            JobSnapshotHub hub,
            string key,
            Guid id,
            ChannelReader<JobSnapshotEvent> reader)
        {
            _hub = hub;
            _key = key;
            _id = id;
            Reader = reader;
        }

        public ChannelReader<JobSnapshotEvent> Reader { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _hub.Unsubscribe(_key, _id);
        }
    }
}
