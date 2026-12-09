using DeskHub.Domain.Common;
using DeskHub.Domain.Teams;
using DeskHub.Domain.Users;

namespace DeskHub.Domain.UnitTests.Users;

public sealed class UserTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_NormalizaElCorreo()
    {
        var user = User.Create("  Ana@ACME.test ", "Ana", "hash", Role.Agent, Now);

        user.Email.Should().Be("ana@acme.test");
        user.IsActive.Should().BeTrue();
        user.IsAgent.Should().BeTrue();
    }

    [Fact]
    public void RefreshToken_RotadoQuedaRevocadoYMarcado()
    {
        var current = RefreshToken.Issue(Guid.NewGuid(), "hash-1", Guid.NewGuid(), Now, TimeSpan.FromDays(7));
        var next = RefreshToken.Issue(current.UserId, "hash-2", current.FamilyId, Now, TimeSpan.FromDays(7));

        current.MarkReplacedBy(next, Now.AddMinutes(1));

        current.IsActive(Now.AddMinutes(2)).Should().BeFalse();
        current.WasRotated.Should().BeTrue();
        next.IsActive(Now.AddMinutes(2)).Should().BeTrue();
    }

    [Fact]
    public void RefreshToken_Expira() =>
        RefreshToken.Issue(Guid.NewGuid(), "h", Guid.NewGuid(), Now, TimeSpan.FromDays(7))
            .IsActive(Now.AddDays(7)).Should().BeFalse();

    [Fact]
    public void Permisos_CadaRolIncluyeLosDelRolInferior()
    {
        RolePermissions.For(Role.Agent).Should().Contain(RolePermissions.For(Role.Customer));
        RolePermissions.For(Role.Admin).Should().Contain(RolePermissions.For(Role.Agent));
        RolePermissions.For(Role.Owner).Should().Contain(RolePermissions.For(Role.Admin));
    }

    [Theory]
    [InlineData(Role.Customer, Permissions.Comments.Internal, false)]
    [InlineData(Role.Customer, Permissions.Tickets.ViewAll, false)]
    [InlineData(Role.Agent, Permissions.Comments.Internal, true)]
    [InlineData(Role.Agent, Permissions.UsersManage, false)]
    [InlineData(Role.Admin, Permissions.UsersManage, true)]
    [InlineData(Role.Admin, Permissions.BillingManage, false)]
    [InlineData(Role.Owner, Permissions.BillingManage, true)]
    public void MatrizDePermisos(Role role, string permiso, bool esperado) =>
        RolePermissions.Has(role, permiso).Should().Be(esperado);

    [Fact]
    public void Team_NoAdmiteMiembrosDuplicados()
    {
        var team = Team.Create("Soporte");
        var userId = Guid.NewGuid();
        team.AddMember(userId);

        FluentActions.Invoking(() => team.AddMember(userId)).Should().Throw<DomainException>();
    }
}
