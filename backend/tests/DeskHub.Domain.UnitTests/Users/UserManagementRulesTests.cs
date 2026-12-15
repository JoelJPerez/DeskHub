using DeskHub.Domain.Common;
using DeskHub.Domain.Users;

namespace DeskHub.Domain.UnitTests.Users;

public sealed class UserManagementRulesTests
{
    [Theory]
    [InlineData(Role.Owner, Role.Owner, false)]
    [InlineData(Role.Owner, Role.Admin, true)]
    [InlineData(Role.Owner, Role.Agent, true)]
    [InlineData(Role.Owner, Role.Customer, true)]
    [InlineData(Role.Admin, Role.Owner, false)]
    [InlineData(Role.Admin, Role.Admin, false)]
    [InlineData(Role.Admin, Role.Agent, true)]
    [InlineData(Role.Admin, Role.Customer, true)]
    [InlineData(Role.Agent, Role.Customer, false)]
    [InlineData(Role.Customer, Role.Customer, false)]
    public void CanManage(Role actor, Role objetivo, bool esperado) =>
        UserManagementRules.CanManage(actor, objetivo).Should().Be(esperado);

    [Theory]
    [InlineData(Role.Owner, Role.Owner, false)]
    [InlineData(Role.Owner, Role.Admin, true)]
    [InlineData(Role.Owner, Role.Agent, true)]
    [InlineData(Role.Owner, Role.Customer, true)]
    [InlineData(Role.Admin, Role.Owner, false)]
    [InlineData(Role.Admin, Role.Admin, false)]
    [InlineData(Role.Admin, Role.Agent, true)]
    [InlineData(Role.Admin, Role.Customer, true)]
    [InlineData(Role.Agent, Role.Agent, false)]
    [InlineData(Role.Customer, Role.Customer, false)]
    public void CanGrant(Role actor, Role nuevo, bool esperado) =>
        UserManagementRules.CanGrant(actor, nuevo).Should().Be(esperado);

    [Fact]
    public void NadieOtorgaElRolDeOwner() =>
        FluentActions.Invoking(() => UserManagementRules.EnsureNotOwnerRole(Role.Owner)).Should().Throw<DomainException>();

    [Fact]
    public void NadieSeAdministraASiMismo()
    {
        var id = Guid.NewGuid();
        FluentActions.Invoking(() => UserManagementRules.EnsureNotSelf(id, id))
            .Should().Throw<DomainException>().WithMessage("No puede desactivarse ni cambiar su propio rol.");
        FluentActions.Invoking(() => UserManagementRules.EnsureNotSelf(id, Guid.NewGuid())).Should().NotThrow();
    }

    [Fact]
    public void ElOwner_NoSeDesactivaNiCambiaDeRol()
    {
        var owner = User.Create("o@x.test", "Owner", "hash", Role.Owner, DateTimeOffset.UtcNow);
        FluentActions.Invoking(owner.Deactivate).Should().Throw<DomainException>();
        FluentActions.Invoking(() => owner.ChangeRole(Role.Admin)).Should().Throw<DomainException>();
    }

    [Fact]
    public void Usuario_CambiaDeRol_SeDesactivaYReactiva()
    {
        var user = User.Create("a@x.test", "Agente", "hash", Role.Agent, DateTimeOffset.UtcNow);

        user.ChangeRole(Role.Customer);
        user.Deactivate();
        user.Role.Should().Be(Role.Customer);
        user.IsActive.Should().BeFalse();

        user.Activate();
        user.IsActive.Should().BeTrue();
    }
}
