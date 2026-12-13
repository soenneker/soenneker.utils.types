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
}
