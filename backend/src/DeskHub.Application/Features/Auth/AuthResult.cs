using DeskHub.Application.Abstractions;
using DeskHub.Domain.Users;

namespace DeskHub.Application.Features.Auth;

public sealed record UserSummaryDto(Guid Id, string Email, string FullName, string Role)
{
    public static UserSummaryDto From(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new(user.Id, user.Email, user.FullName, user.Role.ToString());
    }
}

/// <summary>
/// Resultado de login y refresh. El refresh token no viaja en el cuerpo:
/// el endpoint lo pone en una cookie httpOnly.
/// </summary>
public sealed record AuthResult(AccessToken AccessToken, IssuedRefreshToken RefreshToken, UserSummaryDto User);
