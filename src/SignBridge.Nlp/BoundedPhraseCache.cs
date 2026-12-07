using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;

namespace SignBridge.Nlp;

/// <summary>
/// Thread-safe bounded phrase cache backed either by an injected <see cref="IMemoryCache"/> (with <c>Size = 1</c>)
/// or a standalone FIFO-evicting bounded map capped at <c>maxEntries</c> to prevent unbounded RAM growth.
/// </summary>
internal sealed class BoundedPhraseCache<TValue> where TValue : class
{
    private readonly IMemoryCache? _externalCache;
    private readonly string _keyPrefix;
    private readonly int _maxEntries;
    private readonly ConcurrentDictionary<string, TValue> _localMap = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _insertionOrder = new();
    private readonly object _evictionLock = new();

    public BoundedPhraseCache(IMemoryCache? externalCache, string keyPrefix, int maxEntries)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntries);
        _externalCache = externalCache;
        _keyPrefix = keyPrefix;
        _maxEntries = maxEntries;
    }

    public int LocalCount => _localMap.Count;

    public bool TryGetValue(string key, out TValue? value)
    {
        if (_externalCache is not null)
        {
            return _externalCache.TryGetValue(_keyPrefix + key, out value);
        }

        return _localMap.TryGetValue(key, out value);
    }

    public void Set(string key, TValue value)
    {
        if (_externalCache is not null)
        {
            using ICacheEntry entry = _externalCache.CreateEntry(_keyPrefix + key);
            entry.Value = value;
            entry.Size = 1;
            entry.SlidingExpiration = TimeSpan.FromHours(1);
            return;
        }

        lock (_evictionLock)
        {
            if (_localMap.ContainsKey(key))
            {
                _localMap[key] = value;
                return;
            }

            while (_localMap.Count >= _maxEntries && _insertionOrder.TryDequeue(out string? oldestKey))
            {
                _localMap.TryRemove(oldestKey, out _);
            }

            if (_localMap.TryAdd(key, value))
            {
                _insertionOrder.Enqueue(key);
            }
        }
    }
}
