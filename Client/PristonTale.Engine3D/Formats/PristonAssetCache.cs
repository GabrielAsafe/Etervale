using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace PristonTale.Engine3D.Formats;

public sealed class PristonAssetCache
{
    private readonly ConcurrentDictionary<string, Lazy<PristonModelInfo>> _inx = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<PristonModel>> _models = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<PristonStage>> _stages = new(StringComparer.Ordinal);

    public PristonModelInfo GetOrAddModelInfo(string resolvedPath, Func<string, PristonModelInfo> parse)
    {
        var key = CacheKey(resolvedPath);
        // The key is lower-cased for case-insensitive matching, but parsing must use the
        // ORIGINAL resolvedPath so the file is read with its real (case-sensitive) name.
        return GetOrParse(_inx, key, resolvedPath, parse);
    }

    public PristonModel GetOrAddModel(string resolvedPath, Func<string, PristonModel> parse)
    {
        var key = CacheKey(resolvedPath);
        return GetOrParse(_models, key, resolvedPath, parse);
    }

    public PristonStage GetOrAddStage(string resolvedPath, Func<string, PristonStage> parse)
    {
        var key = CacheKey(resolvedPath);
        return GetOrParse(_stages, key, resolvedPath, parse);
    }

    internal static T GetOrParse<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T>(
        ConcurrentDictionary<string, Lazy<T>> cache, string key, string resolvedPath, Func<string, T> parse)
    {
        // ConcurrentDictionary value factories can run more than once. Publish a Lazy, not a parsed model.
        if (!cache.TryGetValue(key, out var entry))
        {
            entry = cache.GetOrAdd(key, new Lazy<T>(() => parse(resolvedPath), LazyThreadSafetyMode.ExecutionAndPublication));
        }
        try
        {
            return entry.Value;
        }
        catch
        {
            // Remove only the failed entry; never evict a replacement published by another caller.
            cache.TryRemove(new KeyValuePair<string, Lazy<T>>(key, entry));
            throw;
        }
    }

    public void Clear()
    {
        _inx.Clear();
        _models.Clear();
        _stages.Clear();
    }

    private static string CacheKey(string resolvedPath) => resolvedPath.ToLowerInvariant();
}
