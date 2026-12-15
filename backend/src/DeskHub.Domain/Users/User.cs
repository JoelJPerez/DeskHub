using DeskHub.Domain.Common;

namespace DeskHub.Domain.Users;

public enum Role
{
    Owner,
    Admin,
    Agent,
    Customer,
}

/// <summary>
/// Usuario de un tenant. Vive en el schema del tenant: el mismo email puede existir
/// en otro tenant como un usuario independiente.
/// </summary>
public sealed class User : Entity
{
    public const int EmailMaxLength = 256;
    public const int FullNameMaxLength = 100;

    private User()
    {
    }

    public string Email { get; private set; } = null!;

    public string FullName { get; private set; } = null!;

    public string PasswordHash { get; private set; } = null!;

    public Role Role { get; private set; }

    public bool IsActive { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? LastLoginAt { get; private set; }

    /// <summary>Owner, Admin y Agent cuentan como agentes para los límites del plan.</summary>
    public bool IsAgent => Role != Role.Customer;

    public static User Create(string email, string fullName, string passwordHash, Role role, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        return new User
        {
            Email = NormalizeEmail(email),
            FullName = fullName.Trim(),
            PasswordHash = passwordHash,
            Role = role,
            IsActive = true,
            CreatedAt = now,
        };
    }

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public void RecordLogin(DateTimeOffset now) => LastLoginAt = now;

    public void Rename(string fullName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        FullName = fullName.Trim();
    }

    /// <summary>Cambia el rol. El de Owner no se otorga (ver <see cref="UserManagementRules"/>).</summary>
    public void ChangeRole(Role role)
    {
        UserManagementRules.EnsureNotOwnerRole(role);
        if (Role == Role.Owner)
        {
            throw new DomainException("El rol del Owner no se puede cambiar.");
        }

        Role = role;
    }

    /// <summary>Desactiva el usuario: no podrá iniciar sesión. No hay borrado físico.</summary>
    public void Deactivate()
    {
        if (Role == Role.Owner)
        {
            throw new DomainException("El Owner no se puede desactivar.");
        }

        IsActive = false;
    }

    public void Activate() => IsActive = true;

    public void ChangePasswordHash(string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        PasswordHash = passwordHash;
    }
}
