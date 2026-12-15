using FluentValidation;
using FluentValidation.Results;

namespace DeskHub.Api.Endpoints;

/// <summary>
/// Valores de la query string que son enums: se aceptan sin distinguir mayúsculas ("open" u "Open"),
/// pero nunca como número. Un valor desconocido da 400 con el nombre del campo, igual que el validador.
/// </summary>
internal static class QueryValues
{
    public static TEnum? Enum<TEnum>(string? value, string field)
        where TEnum : struct, Enum =>
        string.IsNullOrWhiteSpace(value) ? null : Parse<TEnum>(value, field);

    public static IReadOnlyList<TEnum> Enums<TEnum>(string[]? values, string field)
        where TEnum : struct, Enum =>
        values is null
            ? []
            : [.. values.SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Select(v => Parse<TEnum>(v, field)).Distinct()];

    private static TEnum Parse<TEnum>(string value, string field)
        where TEnum : struct, Enum
    {
        var text = value.Trim();
        if (text.Length > 0 && !char.IsDigit(text[0]) && text[0] != '-'
            && System.Enum.TryParse<TEnum>(text, ignoreCase: true, out var parsed) && System.Enum.IsDefined(parsed))
        {
            return parsed;
        }

        var allowed = string.Join(", ", System.Enum.GetNames<TEnum>());
        throw new ValidationException([new ValidationFailure(field, $"'{value}' no es un valor válido. Valores permitidos: {allowed}.")]);
    }
}
