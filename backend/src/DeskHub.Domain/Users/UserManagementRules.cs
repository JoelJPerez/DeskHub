using DeskHub.Domain.Common;

namespace DeskHub.Domain.Users;

/// <summary>
/// Quién puede administrar a quién (§6). El Owner administra a todos los demás; un Admin solo a
/// Agents y Customers. Nadie otorga el rol de Owner ni se desactiva o cambia el rol a sí mismo.
/// </summary>
public static class UserManagementRules
{
    public static bool CanManage(Role actorRole, Role targetRole) => actorRole switch
    {
        Role.Owner => targetRole != Role.Owner,
        Role.Admin => targetRole is Role.Agent or Role.Customer,
        _ => false,
    };

    /// <summary>Si el actor puede otorgar el rol. El de Owner no lo otorga nadie.</summary>
    public static bool CanGrant(Role actorRole, Role newRole) => newRole != Role.Owner && actorRole switch
    {
        Role.Owner => true,
        Role.Admin => newRole is Role.Agent or Role.Customer,
        _ => false,
    };

    /// <summary>El rol de Owner es único y se asigna solo al registrar el helpdesk.</summary>
    public static void EnsureNotOwnerRole(Role newRole)
    {
        if (newRole == Role.Owner)
        {
            throw new DomainException("El rol de Owner no se puede otorgar: cada helpdesk tiene un único Owner.");
        }
    }

    public static void EnsureNotSelf(Guid actorId, Guid targetId)
    {
        if (actorId == targetId)
        {
            throw new DomainException("No puede desactivarse ni cambiar su propio rol.");
        }
    }
}
