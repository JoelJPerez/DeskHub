using DeskHub.Domain.Users;

namespace DeskHub.Domain.UnitTests.Users;

/// <summary>Matriz completa de §6: 4 roles × 15 permisos.</summary>
public sealed class PermissionMatrixTests
{
    private static readonly Dictionary<string, Role[]> Esperado = new()
    {
        [Permissions.Tickets.Create] = [Role.Owner, Role.Admin, Role.Agent, Role.Customer],
        [Permissions.Tickets.ViewOwn] = [Role.Owner, Role.Admin, Role.Agent, Role.Customer],
        [Permissions.Comments.Public] = [Role.Owner, Role.Admin, Role.Agent, Role.Customer],
        [Permissions.Tickets.ViewAll] = [Role.Owner, Role.Admin, Role.Agent],
        [Permissions.Tickets.Update] = [Role.Owner, Role.Admin, Role.Agent],
        [Permissions.Tickets.Assign] = [Role.Owner, Role.Admin, Role.Agent],
        [Permissions.Comments.Internal] = [Role.Owner, Role.Admin, Role.Agent],
        [Permissions.Views.ManageOwn] = [Role.Owner, Role.Admin, Role.Agent],
        [Permissions.Views.ManageShared] = [Role.Owner, Role.Admin],
        [Permissions.TeamsManage] = [Role.Owner, Role.Admin],
        [Permissions.SlaManage] = [Role.Owner, Role.Admin],
        [Permissions.SettingsManage] = [Role.Owner, Role.Admin],
        [Permissions.UsersManage] = [Role.Owner, Role.Admin],
        [Permissions.UsersManageAdmins] = [Role.Owner],
        [Permissions.BillingManage] = [Role.Owner],
    };

    public static TheoryData<Role, string, bool> Matriz()
    {
        var data = new TheoryData<Role, string, bool>();
        foreach (var (permission, roles) in Esperado)
        {
            foreach (var role in Enum.GetValues<Role>())
            {
                data.Add(role, permission, roles.Contains(role));
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Matriz))]
    public void RolePermissions_CoincideConLaMatriz(Role role, string permission, bool esperado) =>
        RolePermissions.Has(role, permission).Should().Be(esperado);

    [Fact]
    public void All_ContieneLosQuincePermisosSinRepetir()
    {
        Permissions.All.Should().HaveCount(15).And.OnlyHaveUniqueItems();
        Permissions.All.Should().BeEquivalentTo(Esperado.Keys);
    }

    [Fact]
    public void Matriz_CubreTodasLasCombinaciones() => Matriz().Count.Should().Be(60);
}
