using DeskHub.Domain.Users;
using FluentValidation;

namespace DeskHub.Application.Common;

/// <summary>Reglas de validación compartidas entre casos de uso.</summary>
public static class ValidationRules
{
    public const int PasswordMinLength = 8;
    public const int PasswordMaxLength = 128;

    /// <summary>Al menos 8 caracteres, con letras y números.</summary>
    public static IRuleBuilderOptions<T, string> StrongPassword<T>(this IRuleBuilder<T, string> rule) =>
        rule
            .NotEmpty().WithMessage("La contraseña es obligatoria.")
            .MinimumLength(PasswordMinLength).WithMessage($"La contraseña debe tener al menos {PasswordMinLength} caracteres.")
            .MaximumLength(PasswordMaxLength).WithMessage($"La contraseña no puede superar {PasswordMaxLength} caracteres.")
            .Must(p => p is not null && p.Any(char.IsLetter) && p.Any(char.IsDigit))
            .WithMessage("La contraseña debe combinar letras y números.");

    public static IRuleBuilderOptions<T, string> ValidEmail<T>(this IRuleBuilder<T, string> rule) =>
        rule
            .NotEmpty().WithMessage("El correo es obligatorio.")
            .MaximumLength(User.EmailMaxLength).WithMessage($"El correo no puede superar {User.EmailMaxLength} caracteres.")
            .EmailAddress().WithMessage("El correo no tiene un formato válido.");

    public static IRuleBuilderOptions<T, string> PersonName<T>(this IRuleBuilder<T, string> rule) =>
        rule
            .NotEmpty().WithMessage("El nombre es obligatorio.")
            .MaximumLength(User.FullNameMaxLength).WithMessage($"El nombre no puede superar {User.FullNameMaxLength} caracteres.");
}
