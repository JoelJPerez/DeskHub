using DeskHub.Domain.Catalog;
using DeskHub.Domain.Common;

namespace DeskHub.Domain.UnitTests.Catalog;

public sealed class TenantTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 15, 0, 0, TimeSpan.Zero);
    private static readonly PendingOwner Owner = new("Ana Owner", "ana@acme.test", "hash");

    [Fact]
    public void Register_CreaElTenantEnAprovisionamiento()
    {
        var tenant = Tenant.Register("  Acme Corp ", "acme", Plan.Pro, Owner, Now);

        tenant.Name.Should().Be("Acme Corp");
        tenant.Status.Should().Be(TenantStatus.Provisioning);
        tenant.SchemaName.Should().Be("tenant_acme");
        tenant.DbUserName.Should().Be("tenant_acme_user");
        tenant.CredentialVersion.Should().Be(Tenant.InitialCredentialVersion);
        tenant.PendingOwner.Should().Be(Owner);
        tenant.CreatedAt.Should().Be(Now);
    }

    [Fact]
    public void Register_ConSlugInvalido_Lanza() =>
        FluentActions.Invoking(() => Tenant.Register("Acme", "admin", Plan.Pro, Owner, Now))
            .Should().Throw<DomainException>().WithMessage("*reservado*");

    [Fact]
    public void Register_ConPlanInexistente_Lanza() =>
        FluentActions.Invoking(() => Tenant.Register("Acme", "acme", "gold", Owner, Now))
            .Should().Throw<DomainException>().WithMessage("*no existe*");

    [Fact]
    public void MarkProvisioned_ActivaYBorraLosDatosTemporalesDelOwner()
    {
        var tenant = Tenant.Register("Acme", "acme", Plan.Free, Owner, Now);
        tenant.RecordProvisioningError("intento fallido");

        tenant.MarkProvisioned("20261209_Initial", Now.AddMinutes(1));

        tenant.Status.Should().Be(TenantStatus.Active);
        tenant.SchemaVersion.Should().Be("20261209_Initial");
        tenant.PendingOwner.Should().BeNull();
        tenant.LastError.Should().BeNull();
        tenant.ProvisionedAt.Should().Be(Now.AddMinutes(1));
    }

    [Fact]
    public void MarkProvisioningFailed_YLuegoReintentar_VuelveAAprovisionamiento()
    {
        var tenant = Tenant.Register("Acme", "acme", Plan.Free, Owner, Now);

        tenant.MarkProvisioningFailed("sin conexión");
        tenant.Status.Should().Be(TenantStatus.Failed);
        tenant.LastError.Should().Be("sin conexión");

        tenant.RetryProvisioning();
        tenant.Status.Should().Be(TenantStatus.Provisioning);
    }

    [Fact]
    public void MarkProvisioned_EnUnTenantActivo_Lanza()
    {
        var tenant = Tenant.Register("Acme", "acme", Plan.Free, Owner, Now);
        tenant.MarkProvisioned("v1", Now);

        FluentActions.Invoking(() => tenant.MarkProvisioned("v2", Now)).Should().Throw<DomainException>();
    }

    [Fact]
    public void RecordProvisioningError_TruncaMensajesLargos()
    {
        var tenant = Tenant.Register("Acme", "acme", Plan.Free, Owner, Now);

        tenant.RecordProvisioningError(new string('x', Tenant.ErrorMaxLength + 50));

        tenant.LastError.Should().HaveLength(Tenant.ErrorMaxLength);
    }

    [Fact]
    public void Subscription_Start_CubreElMesCalendario()
    {
        var subscription = Subscription.Start(Guid.NewGuid(), Plan.Pro, Now);

        subscription.CurrentPeriodStart.Should().Be(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        subscription.CurrentPeriodEnd.Should().Be(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Planes_TienenLimitesYFeaturesEsperados()
    {
        Plan.Find(Plan.Free)!.MaxAgents.Should().Be(2);
        Plan.Find(Plan.Free)!.Includes(PlanFeatures.RoundRobinAssignment).Should().BeFalse();
        Plan.Find(Plan.Pro)!.Includes(PlanFeatures.RoundRobinAssignment).Should().BeTrue();
        Plan.Find(Plan.Enterprise)!.MaxTicketsPerMonth.Should().BeNull();
        Plan.Find("gold").Should().BeNull();
    }
}
