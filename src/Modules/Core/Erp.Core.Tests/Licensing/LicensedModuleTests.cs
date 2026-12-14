using System.Reflection;
using System.Reflection.Emit;
using Erp.Core.Infrastructure.Licensing;

namespace Erp.Core.Tests.Licensing;

/// <summary>Modulul de licenta al consumatorilor si al joburilor din fundal (02.01, 4.4 pasul 3; N4.1, N4.2).</summary>
public sealed class LicensedModuleTests
{
    private static Type TypeIn(string assemblyName)
    {
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assemblyName), AssemblyBuilderAccess.Run).DefineDynamicModule(assemblyName);
        return module.DefineType("Job", TypeAttributes.Public | TypeAttributes.Sealed).CreateType();
    }

    [Theory]
    [InlineData("Erp.Sales.Infrastructure", "Sales")]
    [InlineData("Erp.FixedAssets.Infrastructure", "FixedAssets")]
    [InlineData("Erp.Integrations.Infrastructure", "Integrations")]
    [InlineData("Erp.Worker", "Core")]
    [InlineData("Erp.Core.Infrastructure", "Core")]
    [InlineData("Erp.Licensing", "Core")]
    [InlineData("Altceva.Sales", "Core")]
    public void The_module_comes_from_the_assembly_name(string assembly, string expected) =>
        Assert.Equal(expected, LicensedModule.Of(TypeIn(assembly)));

    [Fact]
    [Trait("Criteriu", "02.01-A6")]
    public void Code_of_an_unlicensed_module_is_not_active_and_core_always_is()
    {
        var license = new FakeLicense();
        license.Modules.Add("Finance");

        Assert.True(LicensedModule.IsActive(license, TypeIn("Erp.Finance.Infrastructure")));
        Assert.False(LicensedModule.IsActive(license, TypeIn("Erp.Sales.Infrastructure")));
        Assert.True(LicensedModule.IsActive(license, TypeIn("Erp.Worker")));

        license.Modules.Add("Sales");
        Assert.True(LicensedModule.IsActive(license, TypeIn("Erp.Sales.Infrastructure")));
    }
}
