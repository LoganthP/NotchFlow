using System.Security.Cryptography;

namespace NotchFlow.Infrastructure.Caching;

/// <summary>
/// Bounded in-memory LRU cache for album artwork bytes, keyed by content hash so the same image from
/// repeated media events is stored once. Nothing is written to disk.
/// </summary>
public sealed class ArtworkCache(int maxEntries = 16, long maxBytes = 8 * 1024 * 1024)
{
    private readonly Lock _gate = new();
    private readonly LinkedList<(string Key, byte[] Data)> _lru = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, byte[] Data)>> _index = new(StringComparer.Ordinal);
    private long _bytes;

    public int Count
    {
        get { lock (_gate) { return _index.Count; } }
    }

    public long Bytes
    {
        get { lock (_gate) { return _bytes; } }
    }

    /// <summary>Stores the image and returns its key for use in <c>Activity.ArtworkKey</c>.</summary>
    public string Add(ReadOnlySpan<byte> data)
    {
        var key = Convert.ToHexString(SHA256.HashData(data))[..32];
        lock (_gate)
        {
            if (_index.TryGetValue(key, out var existing))
            {
                _lru.Remove(existing);
                _lru.AddFirst(existing);
                return key;
            }
            if (data.Length > maxBytes)
            {
                return key; // too big to keep; key still identifies it
            }
            var node = _lru.AddFirst((key, data.ToArray()));
            _index[key] = node;
            _bytes += data.Length;
            while (_index.Count > maxEntries || _bytes > maxBytes)
            {
                var last = _lru.Last!;
                _lru.RemoveLast();
                _index.Remove(last.Value.Key);
                _bytes -= last.Value.Data.Length;
            }
        }
        return key;
    }

    public bool TryGet(string key, out byte[] data)
    {
        lock (_gate)
        {
            if (_index.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                data = node.Value.Data;
                return true;
            }
        }
        data = [];
        return false;
    }
}
