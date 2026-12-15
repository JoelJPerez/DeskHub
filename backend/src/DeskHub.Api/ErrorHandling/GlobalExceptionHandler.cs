using System.Text.Json;
using DeskHub.Application.Common;
using DeskHub.Domain.Common;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace DeskHub.Api.ErrorHandling;

/// <summary>
/// Traduce las excepciones a ProblemDetails (RFC 9457) con textos en español.
/// Los errores inesperados no exponen detalles internos.
/// </summary>
public sealed partial class GlobalExceptionHandler(IProblemDetailsService problems, ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public const string PlanFeatureUnavailableType = "urn:deskhub:problem:plan-feature-unavailable";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var (status, title, detail) = exception switch
        {
            ValidationException => (StatusCodes.Status400BadRequest, "Datos inválidos", "Uno o más campos no son válidos."),
            BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } =>
                (StatusCodes.Status413PayloadTooLarge, "Solicitud demasiado grande", "El archivo o el cuerpo de la solicitud supera el tamaño permitido."),
            BadHttpRequestException => (StatusCodes.Status400BadRequest, "Solicitud inválida", "El cuerpo de la solicitud no es válido."),
            UnauthorizedException => (StatusCodes.Status401Unauthorized, "No autenticado", exception.Message),
            PlanFeatureUnavailableException => (StatusCodes.Status403Forbidden, "Función no incluida en el plan", exception.Message),
            ForbiddenException => (StatusCodes.Status403Forbidden, "Acceso denegado", exception.Message),
            NotFoundException => (StatusCodes.Status404NotFound, "No encontrado", exception.Message),
            ConflictException => (StatusCodes.Status409Conflict, "Conflicto", exception.Message),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "Conflicto de edición",
                "Otra persona modificó este recurso al mismo tiempo. Recárguelo e intente de nuevo."),
            DomainException => (StatusCodes.Status422UnprocessableEntity, "Regla de negocio", exception.Message),
            _ => (StatusCodes.Status500InternalServerError, "Error interno", "Ocurrió un error inesperado. Intente de nuevo más tarde."),
        };

        if (status == StatusCodes.Status500InternalServerError)
        {
            LogUnhandled(logger, exception);
        }

        httpContext.Response.StatusCode = status;
        var context = new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = { Status = status, Title = title, Detail = detail },
        };

        if (exception is PlanFeatureUnavailableException plan)
        {
            context.ProblemDetails.Type = PlanFeatureUnavailableType;
            context.ProblemDetails.Extensions["feature"] = JsonNamingPolicy.CamelCase.ConvertName(plan.Feature.ToString());
        }

        if (exception is ValidationException validation)
        {
            context.ProblemDetails.Extensions["errors"] = validation.Errors
                .GroupBy(e => ToCamelCasePath(e.PropertyName))
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray());
        }

        return await problems.TryWriteAsync(context);
    }

    /// <summary><c>Lines[0].Quantity</c> → <c>lines[0].quantity</c>, igual que los nombres JSON.</summary>
    private static string ToCamelCasePath(string propertyName) =>
        string.Join('.', propertyName.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));

    [LoggerMessage(Level = LogLevel.Error, Message = "Excepción no controlada")]
    private static partial void LogUnhandled(ILogger logger, Exception exception);
}
