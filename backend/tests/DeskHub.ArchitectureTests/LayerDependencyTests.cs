using System.Reflection;

namespace DeskHub.ArchitectureTests;

/// <summary>Reglas de dependencia de Clean Architecture, verificadas sobre las referencias de los ensamblados.</summary>
public sealed class LayerDependencyTests
{
    private static readonly Assembly DomainAssembly = typeof(DeskHub.Domain.Common.Entity).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(DeskHub.Application.DependencyInjection).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(DeskHub.Infrastructure.DependencyInjection).Assembly;
    private static readonly Assembly ApiAssembly = typeof(DeskHub.Api.Hosting.ApiServices).Assembly;

    private static IEnumerable<string> References(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name!);

    [Fact]
    public void Domain_NoDependeDeNingunaOtraCapaNiDeFrameworks() =>
        References(DomainAssembly).Should().NotContain(name =>
            name.StartsWith("DeskHub.", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));

    [Fact]
    public void Application_SoloDependeDelDominio() =>
        References(ApplicationAssembly).Where(n => n.StartsWith("DeskHub.", StringComparison.Ordinal))
            .Should().BeEquivalentTo(["DeskHub.Domain"]);

    [Fact]
    public void Application_NoConoceAspNetCoreNiHangfire() =>
        References(ApplicationAssembly).Should().NotContain(name =>
            name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
            || name.StartsWith("Hangfire", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.EntityFrameworkCore.SqlServer", StringComparison.Ordinal));

    [Fact]
    public void Infrastructure_NoDependeDeLaApi() =>
        References(InfrastructureAssembly).Should().NotContain("DeskHub.Api");

    [Fact]
    public void Api_EsElCompositionRoot() =>
        References(ApiAssembly).Should().Contain(["DeskHub.Application", "DeskHub.Infrastructure"]);

    [Fact]
    public void EntidadesDelDominio_NoTienenSettersPublicos()
    {
        var publicSetters = DomainAssembly.GetTypes()
            .Where(t => t.IsClass && t.Namespace is not null && !t.Namespace.EndsWith(".Common", StringComparison.Ordinal))
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(p => p.SetMethod is { IsPublic: true } && !p.SetMethod.ReturnParameter.GetRequiredCustomModifiers().Any(m => m.Name == "IsExternalInit"))
            .Select(p => $"{p.DeclaringType!.Name}.{p.Name}");

        publicSetters.Should().BeEmpty("el estado del dominio solo cambia a través de sus métodos");
    }
}
