namespace DeskHub.Domain.Users;

/// <summary>Permisos granulares. Las policies de la API se nombran <c>perm:{permiso}</c>.</summary>
public static class Permissions
{
    public static class Tickets
    {
        public const string Create = "tickets.create";
        public const string ViewOwn = "tickets.view.own";
        public const string ViewAll = "tickets.view.all";
        public const string Update = "tickets.update";
        public const string Assign = "tickets.assign";
    }

    public static class Comments
    {
        public const string Public = "comments.public";
        public const string Internal = "comments.internal";
    }

    public static class Views
    {
        public const string ManageOwn = "views.manage.own";
        public const string ManageShared = "views.manage.shared";
    }

    public const string TeamsManage = "teams.manage";
    public const string SlaManage = "sla.manage";
    public const string SettingsManage = "settings.manage";
    public const string UsersManage = "users.manage";
    public const string UsersManageAdmins = "users.manage.admins";
    public const string BillingManage = "billing.manage";

    /// <summary>Todos los permisos; las policies <c>perm:*</c> solo se construyen para estos valores.</summary>
    public static readonly IReadOnlyList<string> All =
    [
        Tickets.Create,
        Tickets.ViewOwn,
        Tickets.ViewAll,
        Tickets.Update,
        Tickets.Assign,
        Comments.Public,
        Comments.Internal,
        Views.ManageOwn,
        Views.ManageShared,
        TeamsManage,
        SlaManage,
        SettingsManage,
        UsersManage,
        UsersManageAdmins,
        BillingManage,
    ];
}

/// <summary>
/// Matriz estática rol → permisos. Los permisos no viajan en el JWT: se derivan aquí,
/// así que cambiar la matriz no obliga a reemitir tokens.
/// </summary>
public static class RolePermissions
{
    private static readonly string[] CustomerPermissions =
    [
        Permissions.Tickets.Create,
        Permissions.Tickets.ViewOwn,
        Permissions.Comments.Public,
    ];

    private static readonly string[] AgentPermissions =
    [
        .. CustomerPermissions,
        Permissions.Tickets.ViewAll,
        Permissions.Tickets.Update,
        Permissions.Tickets.Assign,
        Permissions.Comments.Internal,
        Permissions.Views.ManageOwn,
    ];

    private static readonly string[] AdminPermissions =
    [
        .. AgentPermissions,
        Permissions.Views.ManageShared,
        Permissions.TeamsManage,
        Permissions.SlaManage,
        Permissions.SettingsManage,
        Permissions.UsersManage,
    ];

    private static readonly string[] OwnerPermissions =
    [
        .. AdminPermissions,
        Permissions.UsersManageAdmins,
        Permissions.BillingManage,
    ];

    public static IReadOnlyList<string> For(Role role) => role switch
    {
        Role.Owner => OwnerPermissions,
        Role.Admin => AdminPermissions,
        Role.Agent => AgentPermissions,
        Role.Customer => CustomerPermissions,
        _ => [],
    };

    public static bool Has(Role role, string permission) => For(role).Contains(permission);
}
