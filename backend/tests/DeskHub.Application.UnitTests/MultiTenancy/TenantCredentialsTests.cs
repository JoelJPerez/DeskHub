using DeskHub.Application.Abstractions;
using DeskHub.Domain.Catalog;
using DeskHub.Infrastructure.MultiTenancy;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace DeskHub.Application.UnitTests.MultiTenancy;

public sealed class TenantCredentialsTests
{
    private static readonly Guid TenantA = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    private static readonly Guid TenantB = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");

    private static TenantCredentials Credentials()
    {
        var options = new TenancyOptions { ActiveCredentialVersion = 2 };
        options.CredentialSecrets[1] = "secreto-de-prueba-version-1-con-32-caracteres";
        options.CredentialSecrets[2] = "secreto-de-prueba-version-2-con-32-caracteres";
        return new TenantCredentials(Options.Create(options));
    }

    [Fact]
    public void DerivePassword_EsDeterministica() =>
        Credentials().DerivePassword(TenantA, 1).Should().Be(Credentials().DerivePassword(TenantA, 1));

    [Fact]
    public void DerivePassword_CambiaPorTenantYPorVersion()
    {
        var credentials = Credentials();
        var passwords = new[]
        {
            credentials.DerivePassword(TenantA, 1),
            credentials.DerivePassword(TenantB, 1),
            credentials.DerivePassword(TenantA, 2),
        };

        passwords.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void DerivePassword_CumpleLaPoliticaDeSqlServerSinSimbolos()
    {
        var password = Credentials().DerivePassword(TenantA, 1);

        password.Should().HaveLength(43);
        password.Should().MatchRegex("^[A-Za-z0-9]+$");
        password.Should().MatchRegex("[A-Z]").And.MatchRegex("[a-z]").And.MatchRegex("[0-9]");
    }

    [Fact]
    public void DerivePassword_VersionSinSecreto_Lanza() =>
        FluentActions.Invoking(() => Credentials().DerivePassword(TenantA, 9))
            .Should().Throw<InvalidOperationException>().WithMessage("*versión 9*");

    [Fact]
    public void ConnectionFactory_UsaElUsuarioDelTenantSinSeguridadIntegrada()
    {
        var database = Options.Create(new DatabaseOptions
        {
            TenantTemplate = "Server=localhost,14330;Database=DeskHub;Integrated Security=true;TrustServerCertificate=True",
        });
        var factory = new TenantConnectionFactory(database, Credentials());
        var tenant = new TenantInfo(TenantA, "acme", "Acme", "tenant_acme", "tenant_acme_user", 1, TenantStatus.Active, Plan.Pro, null);

        var builder = new SqlConnectionStringBuilder(factory.CreateConnectionString(tenant));

        builder.UserID.Should().Be("tenant_acme_user");
        builder.Password.Should().Be(Credentials().DerivePassword(TenantA, 1));
        builder.IntegratedSecurity.Should().BeFalse();
        builder.InitialCatalog.Should().Be("DeskHub");
        builder.ApplicationName.Should().Be("DeskHub:acme");
    }

    [Fact]
    public void Opciones_SecretoCorto_EsInvalido()
    {
        var options = new TenancyOptions();
        options.CredentialSecrets[1] = "corto";

        options.Validate().Should().ContainSingle().Which.Should().Contain("al menos 32");
    }
}
