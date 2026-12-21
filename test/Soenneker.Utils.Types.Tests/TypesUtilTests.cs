using System.Reflection;
using System.Reflection.Emit;
using Soenneker.Utils.Types.Abstract;
using Soenneker.Tests.HostedUnit;

namespace Soenneker.Utils.Types.Tests;

[ClassDataSource<Host>(Shared = SharedType.PerTestSession)]
public class TypesUtilTests : HostedUnitTest
{
    private readonly ITypesUtil _util;

    public TypesUtilTests(Host host) : base(host)
    {
        _util = Resolve<ITypesUtil>(true);
    }

    [Test]
    public void Scanning_and_cached_lookups_return_the_same_type()
    {
        const string solution = "Soenneker.Utils.Types";
        var util = new TypesUtil();
        var assemblies = util.GetSolutionAssembliesCached(solution);
        assemblies.Clear();
        if (util.GetTypeByNameCached("typesutil", solution) != typeof(TypesUtil) ||
            TypesUtil.GetTypeByName("TypesUtil", solution) != typeof(TypesUtil) ||
            util.GetSolutionAssembliesCached(solution).Count == 0)
            throw new System.InvalidOperationException("Assembly cache or type lookup failed.");
    }

    [Test]
    public void Explicit_lookup_follows_the_current_list()
    {
        var util = new TypesUtil();
        var assemblies = new System.Collections.Generic.List<Assembly> { typeof(TypesUtil).Assembly };
        if (util.GetTypeByNameCached("typesutil", "scope", assemblies) != typeof(TypesUtil))
            throw new System.InvalidOperationException();

        assemblies[0] = typeof(TypesUtilTests).Assembly;
        if (util.GetTypeByNameCached("typesutil", "scope", assemblies) != null ||
            util.GetTypeByNameCached("typesutiltests", "scope", assemblies) != typeof(TypesUtilTests))
            throw new System.InvalidOperationException();

        assemblies.Clear();
        if (util.GetTypeByNameCached("typesutil", "Soenneker.Utils.Types", assemblies) != typeof(TypesUtil))
            throw new System.InvalidOperationException();
    }

    [Test]
    public void Dynamic_assembly_misses_are_retried()
    {
        if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
            return;

        AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Mutable"), AssemblyBuilderAccess.RunAndCollect);
        ModuleBuilder module = assembly.DefineDynamicModule("Example");
        var util = new TypesUtil();
        if (util.GetTypeByNameCached("Added", "scope", [assembly]) != null)
            throw new System.InvalidOperationException();

        System.Type added = module.DefineType("Added").CreateType()!;
        if (util.GetTypeByNameCached("added", "scope", [assembly]) != added)
            throw new System.InvalidOperationException();
    }
}
