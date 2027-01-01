using System.Reflection;
using JobPortal.Api;
using Microsoft.AspNetCore.Mvc;

namespace JobPortal.Tests;

public sealed class ThreeLayerArchitectureTests
{
    private static HashSet<string?> References(Assembly a) => a.GetReferencedAssemblies()
        .Select(x=>x.Name).ToHashSet(StringComparer.Ordinal);

    [Fact]
    public void Functional_layers_follow_API_to_BLL_to_DAL()
    {
        var api=typeof(Program).Assembly;
        var bll=typeof(Accounts).Assembly;
        var dal=typeof(DapperAccountStore).Assembly;
        var model=typeof(Account).Assembly;
        Assert.Contains(bll.GetName().Name,References(api));
        Assert.DoesNotContain(dal.GetName().Name,References(api));
        Assert.Contains(dal.GetName().Name,References(bll));
        Assert.DoesNotContain(api.GetName().Name,References(bll));
        Assert.Contains(model.GetName().Name,References(dal));
        Assert.DoesNotContain(bll.GetName().Name,References(dal));
        Assert.DoesNotContain(api.GetName().Name,References(dal));
        Assert.DoesNotContain(References(model),x=>x?.StartsWith("JobPortal.",StringComparison.Ordinal)==true);
        Assert.DoesNotContain("Dapper",References(api));
        Assert.DoesNotContain("Dapper",References(bll));
        Assert.DoesNotContain("Microsoft.Data.SqlClient",References(api));
        Assert.DoesNotContain("Microsoft.Data.SqlClient",References(bll));
    }

    [Fact]
    public void Every_controller_depends_on_business_services_not_repositories()
    {
        var controllers=typeof(Program).Assembly.GetTypes()
            .Where(t=>!t.IsAbstract&&typeof(ControllerBase).IsAssignableFrom(t)).ToArray();
        Assert.Equal(14,controllers.Length);
        foreach(var controller in controllers)
        {
            var dependencies=controller.GetConstructors().SelectMany(x=>x.GetParameters()).ToArray();
            Assert.NotEmpty(dependencies);
            Assert.All(dependencies,p=>Assert.Equal(typeof(Accounts).Assembly,p.ParameterType.Assembly));
        }
    }
}
