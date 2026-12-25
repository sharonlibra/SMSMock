using System.Text.Json;
using System.Text.Json.Nodes;
using SMSMock.Core;

namespace SMSMock.Config;

/// <summary>
/// Holds the effective configuration as an immutable snapshot. Reads are lock-free;
/// replacement (hot reload) and JSON merge are serialized.
/// </summary>
public sealed class MockConfigStore
{
    private readonly object _gate = new();
    private MockOptions _current;
    private JsonObject _node;
    private int _version;

    public MockConfigStore(MockOptions options, JsonObject node)
    {
        _current = options;
        _node = node;
    }

    public MockOptions Current => Volatile.Read(ref _current);

    /// <summary>Incremented on every replacement; used by the fault injector to reset counters.</summary>
    public int Version => Volatile.Read(ref _version);

    public JsonObject Snapshot()
    {
        lock (_gate)
        {
            return (JsonObject)_node.DeepClone();
        }
    }

    /// <summary>Deep-merges a patch into the current config and swaps the snapshot atomically.</summary>
    public MockOptions Replace(JsonObject patch)
    {
        lock (_gate)
        {
            var merged = (JsonObject)_node.DeepClone();
            DeepMerge(merged, patch);

            MockOptions next;
            try
            {
                next = JsonSerializer.Deserialize<MockOptions>(merged, JsonUtil.Options)
                       ?? new MockOptions();
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"Config JSON is invalid: {ex.Message}", ex);
            }

            next.NormalizeAndValidate();
            _node = merged;
            Volatile.Write(ref _current, next);
            Interlocked.Increment(ref _version);
            return next;
        }
    }

    private static void DeepMerge(JsonObject target, JsonObject patch)
    {
        foreach (var (key, value) in patch.ToList())
        {
            var existingKey = target
                .Select(kv => kv.Key)
                .FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));

            if (value is JsonObject patchObject &&
                existingKey is not null &&
                target[existingKey] is JsonObject targetObject)
            {
                DeepMerge(targetObject, patchObject);
                continue;
            }

            if (existingKey is not null)
                target.Remove(existingKey);

            target[key] = value?.DeepClone();
        }
    }
}
