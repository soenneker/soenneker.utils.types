using Soenneker.Utils.Types.Abstract;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Soenneker.Extensions.String;

namespace Soenneker.Utils.Types;

public sealed class TypesUtil : ITypesUtil
{
    private ConcurrentDictionary<string, Dictionary<string, Type>>? _registeredTypes;

    public void RegisterTypes(string solutionName, IEnumerable<Type> types)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(solutionName);
        ArgumentNullException.ThrowIfNull(types);
        types.TryGetNonEnumeratedCount(out int capacity);
        var index = new Dictionary<string, Type>(capacity, StringComparer.OrdinalIgnoreCase);
        void Add(Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            index.TryAdd(type.Name, type);
        }

        if (types is Type[] array)
        {
            foreach (Type type in array)
                Add(type);
        }
        else if (types is List<Type> list && list.GetType() == typeof(List<Type>))
        {
            foreach (Type type in list)
                Add(type);
        }
        else
        {
            foreach (Type type in types)
                Add(type);
        }

        GetCache(ref _registeredTypes)[solutionName] = index;
    }

    public Type? GetRegisteredTypeByName(string className, string solutionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(className);
        ArgumentException.ThrowIfNullOrWhiteSpace(solutionName);
        return Volatile.Read(ref _registeredTypes)?.TryGetValue(solutionName, out Dictionary<string, Type>? index) == true && index.TryGetValue(className, out Type? type) ? type : null;
    }

    private static ConcurrentDictionary<string, T> GetCache<T>(ref ConcurrentDictionary<string, T>? cache) =>
        Volatile.Read(ref cache) ?? LazyInitializer.EnsureInitialized(ref cache, static () => new ConcurrentDictionary<string, T>(StringComparer.Ordinal));

    private const StringComparison _ordIgnore = StringComparison.OrdinalIgnoreCase;

    // solutionName -> assemblies
    private ConcurrentDictionary<string, Assembly[]>? _assembliesCache;

    // solutionName -> (typeName -> Type)
    private ConcurrentDictionary<string, Dictionary<string, Type>>? _solutionTypeIndexCache;

    [Pure]
    [RequiresUnreferencedCode("Assembly scanning cannot discover types removed by trimming. Use RegisterTypes and GetRegisteredTypeByName in trimmed applications.")]
    public Type? GetTypeByNameCached(string className, string solutionName, List<Assembly>? assemblies = null)
    {
        if (className.IsNullOrWhiteSpace())
            throw new ArgumentException("Type name cannot be null or whitespace.", nameof(className));

        if (solutionName.IsNullOrWhiteSpace())
            throw new ArgumentException("Solution name cannot be null or whitespace.", nameof(solutionName));

        if (assemblies is { Count: > 0 })
        {
            // Revisit the caller's current ordering even when individual indexes are warm.
            foreach (Assembly assembly in assemblies)
            {
                Type? match = FindExplicitType(assembly, className);
                if (match != null)
                    return match;
            }

            return null;
        }

        Dictionary<string, Type> index = GetCache(ref _solutionTypeIndexCache).GetOrAdd(
            solutionName,
            static (sn, self) => BuildTypeIndex(self.GetSolutionAssembliesCachedArray(sn)),
            this);

        if (index.TryGetValue(className, out Type? type))
            return type;

        return null;
    }

    [Pure]
    public List<Assembly> GetSolutionAssembliesCached(string solutionName)
    {
        Assembly[] assemblies = GetSolutionAssembliesCachedArray(solutionName);
        return assemblies.Length == 0 ? new List<Assembly>() : new List<Assembly>(assemblies);
    }

    /// <summary>
    /// Retrieves a <see cref="Type"/> by its simple (non-namespace-qualified) name using a direct scan.
    /// </summary>
    /// <param name="className">The simple type name to locate.</param>
    /// <param name="solutionName">
    /// The solution or assembly name prefix used when <paramref name="assemblies"/> is null.
    /// </param>
    /// <param name="assemblies">
    /// Optional assemblies to search. If null, solution assemblies are scanned.
    /// </param>
    /// <returns>The first matching <see cref="Type"/>, or <see langword="null"/>.</returns>
    /// <remarks>
    /// Performs a reflection scan on each call.
    /// Does not populate or consult internal caches.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="className"/> or <paramref name="solutionName"/> is null, empty, or whitespace.
    /// </exception>
    [Pure]
    [RequiresUnreferencedCode("Assembly scanning cannot discover types removed by trimming. Use RegisterTypes and GetRegisteredTypeByName in trimmed applications.")]
    public static Type? GetTypeByName(string className, string solutionName, List<Assembly>? assemblies = null)
    {
        if (className.IsNullOrWhiteSpace())
            throw new ArgumentException("Type name cannot be null or whitespace.", nameof(className));

        if (solutionName.IsNullOrWhiteSpace())
            throw new ArgumentException("Solution name cannot be null or whitespace.", nameof(solutionName));

        if (assemblies != null)
        {
            foreach (Assembly assembly in assemblies)
            {
                Type? match = FindType(GetTypesSafely(assembly), className);
                if (match != null)
                    return match;
            }
        }
        else
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.FullName?.StartsWith(solutionName, StringComparison.Ordinal) != true)
                    continue;

                Type? match = FindType(GetTypesSafely(assembly), className);
                if (match != null)
                    return match;
            }
        }

        return null;
    }

    /// <summary>
    /// Retrieves all loaded assemblies belonging to the specified solution.
    /// </summary>
    /// <param name="solutionName">The solution or assembly name prefix.</param>
    /// <returns>
    /// A list of assemblies whose <see cref="Assembly.FullName"/> starts with the specified prefix.
    /// </returns>
    /// <remarks>
    /// Performs a snapshot scan of the current <see cref="AppDomain"/>.
    /// Results are not cached.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="solutionName"/> is null, empty, or whitespace.
    /// </exception>
    [Pure]
    public static List<Assembly> GetSolutionAssemblies(string solutionName)
    {
        if (solutionName.IsNullOrWhiteSpace())
            throw new ArgumentException("Solution name cannot be null or whitespace.", nameof(solutionName));

        Assembly[] snapshot = GetSnapshot(solutionName, out int count);
        var result = new List<Assembly>(count);
        result.AddRange(new ReadOnlySpan<Assembly>(snapshot, 0, count));
        return result;
    }

    private Assembly[] GetSolutionAssembliesCachedArray(string solutionName)
    {
        if (solutionName.IsNullOrWhiteSpace())
            throw new ArgumentException("Solution name cannot be null or whitespace.", nameof(solutionName));

        return GetCache(ref _assembliesCache).GetOrAdd(solutionName, static sn =>
        {
            Assembly[] snapshot = GetSnapshot(sn, out int count);
            return count == 0 ? Array.Empty<Assembly>() : count == snapshot.Length ? snapshot : snapshot[..count];
        });
    }

    private static Assembly[] GetSnapshot(string solutionName, out int count)
    {
        // Compact the private snapshot in place, preserving the assembly order.
        Assembly[] snapshot = AppDomain.CurrentDomain.GetAssemblies();
        count = 0;
        foreach (Assembly assembly in snapshot)
        {
            if (assembly.FullName?.StartsWith(solutionName, StringComparison.Ordinal) == true)
                snapshot[count++] = assembly;
        }

        return snapshot;
    }

    private static readonly ConditionalWeakTable<Assembly, Dictionary<string, Type>> _explicitIndexes = new();

    [RequiresUnreferencedCode("Assembly scanning cannot discover types removed by trimming. Use RegisterTypes and GetRegisteredTypeByName in trimmed applications.")]
    private static Type? FindExplicitType(Assembly assembly, string className)
    {
        if (assembly.GetType() != typeof(TypesUtil).Assembly.GetType() || assembly.IsDynamic || System.Reflection.Metadata.MetadataUpdater.IsSupported)
            return FindType(GetTypesSafely(assembly), className);

        if (!_explicitIndexes.TryGetValue(assembly, out Dictionary<string, Type>? index))
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                // Missing dependencies may become available on a later call.
                return FindType(ex.Types, className);
            }

            index = new Dictionary<string, Type>(types.Length, StringComparer.OrdinalIgnoreCase);
            foreach (Type type in types)
                index.TryAdd(type.Name, type);

            _explicitIndexes.TryAdd(assembly, index);
        }

        return index.GetValueOrDefault(className);
    }

    private static Type? FindType(Type?[] types, string className)
    {
        foreach (Type? type in types)
        {
            if (type is not null && string.Equals(type.Name, className, _ordIgnore))
                return type;
        }

        return null;
    }

    [RequiresUnreferencedCode("Assembly scanning cannot discover types removed by trimming. Use RegisterTypes and GetRegisteredTypeByName in trimmed applications.")]
    private static Dictionary<string, Type> BuildTypeIndex(Assembly[] assemblies)
    {
        var index = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < assemblies.Length; i++)
        {
            Type?[] types = GetTypesSafely(assemblies[i]);
            if (index.Count == 0)
                index.EnsureCapacity(types.Length);
            foreach (Type? type in types)
            {
                if (type is not null)
                    index.TryAdd(type.Name, type);
            }
        }

        return index;
    }

    [RequiresUnreferencedCode("Assembly scanning cannot discover types removed by trimming. Use RegisterTypes and GetRegisteredTypeByName in trimmed applications.")]
    private static Type?[] GetTypesSafely(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            // Failed type loads leave null slots. Skip them in the caller's existing loop.
            return ex.Types;
        }
    }
}
