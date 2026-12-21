using Soenneker.Utils.Types.Abstract;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.Contracts;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Linq;
using Soenneker.Extensions.String;

namespace Soenneker.Utils.Types;

public sealed class TypesUtil : ITypesUtil
{
    private readonly ConcurrentDictionary<string, Dictionary<string, Type>> _registeredTypes = new(StringComparer.Ordinal);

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

        _registeredTypes[solutionName] = index;
    }

    public Type? GetRegisteredTypeByName(string className, string solutionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(className);
        ArgumentException.ThrowIfNullOrWhiteSpace(solutionName);
        return _registeredTypes.TryGetValue(solutionName, out Dictionary<string, Type>? index) && index.TryGetValue(className, out Type? type) ? type : null;
    }

    private const StringComparison _ordIgnore = StringComparison.OrdinalIgnoreCase;

    // solutionName -> assemblies
    private readonly ConcurrentDictionary<string, Assembly[]> _assembliesCache = new(StringComparer.Ordinal);

    // solutionName -> (typeName -> Type)
    private readonly ConcurrentDictionary<string, Dictionary<string, Type>> _solutionTypeIndexCache = new(StringComparer.Ordinal);

    [Pure]
    [RequiresUnreferencedCode("Assembly scanning cannot discover types removed by trimming. Use RegisterTypes and GetRegisteredTypeByName in trimmed applications.")]
    public Type? GetTypeByNameCached(string className, string solutionName, List<Assembly>? assemblies = null)
    {
        if (className.IsNullOrWhiteSpace())
            throw new ArgumentException("Type name cannot be null or whitespace.", nameof(className));

        if (solutionName.IsNullOrWhiteSpace())
            throw new ArgumentException("Solution name cannot be null or whitespace.", nameof(solutionName));

        // Explicit assemblies => direct scan, no caching assumptions
        if (assemblies is { Count: > 0 })
            return GetTypeByNameFromAssemblies(className, assemblies);

        Dictionary<string, Type> index = _solutionTypeIndexCache.GetOrAdd(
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

        assemblies ??= GetSolutionAssemblies(solutionName);
        return GetTypeByNameFromAssemblies(className, assemblies);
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

        Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
        var result = new List<Assembly>(assemblies.Length);

        for (var i = 0; i < assemblies.Length; i++)
        {
            Assembly asm = assemblies[i];
            string? fullName = asm.FullName;

            if (fullName != null && fullName.StartsWith(solutionName, StringComparison.Ordinal))
                result.Add(asm);
        }

        return result;
    }

    private Assembly[] GetSolutionAssembliesCachedArray(string solutionName)
    {
        if (solutionName.IsNullOrWhiteSpace())
            throw new ArgumentException("Solution name cannot be null or whitespace.", nameof(solutionName));

        return _assembliesCache.GetOrAdd(solutionName, static sn =>
        {
            // Compact the private snapshot in place, preserving the assembly order.
            Assembly[] snapshot = AppDomain.CurrentDomain.GetAssemblies();
            int count = 0;
            foreach (Assembly assembly in snapshot)
            {
                if (assembly.FullName?.StartsWith(sn, StringComparison.Ordinal) == true)
                    snapshot[count++] = assembly;
            }

            return count == 0 ? Array.Empty<Assembly>() : count == snapshot.Length ? snapshot : snapshot[..count];
        });
    }

    [RequiresUnreferencedCode("Assembly scanning cannot discover types removed by trimming. Use RegisterTypes and GetRegisteredTypeByName in trimmed applications.")]
    private static Type? GetTypeByNameFromAssemblies(string className, List<Assembly> assemblies)
    {
        for (var i = 0; i < assemblies.Count; i++)
        {
            foreach (Type? type in GetTypesSafely(assemblies[i]))
            {
                if (type is not null && string.Equals(type.Name, className, _ordIgnore))
                    return type;
            }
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
