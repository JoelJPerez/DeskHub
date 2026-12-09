using System.Diagnostics;
using Mediator;
using Microsoft.Extensions.Logging;

namespace DeskHub.Application.Behaviors;

/// <summary>Registra cada mensaje con su duración. Los datos del mensaje no se registran (pueden traer contraseñas).</summary>
public sealed partial class LoggingBehavior<TMessage, TResponse>(ILogger<LoggingBehavior<TMessage, TResponse>> logger)
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : notnull, IMessage
{
    public async ValueTask<TResponse> Handle(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(next);

        var name = typeof(TMessage).Name;
        var start = Stopwatch.GetTimestamp();
        try
        {
            var response = await next(message, cancellationToken);
            var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            LogHandled(logger, name, elapsedMs);
            return response;
        }
        catch (Exception ex)
        {
            var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var exceptionType = ex.GetType().Name;
            LogFailed(logger, name, elapsedMs, exceptionType);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{MessageName} procesado en {ElapsedMs:0.0} ms")]
    private static partial void LogHandled(ILogger logger, string messageName, double elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{MessageName} falló en {ElapsedMs:0.0} ms con {ExceptionType}")]
    private static partial void LogFailed(ILogger logger, string messageName, double elapsedMs, string exceptionType);
}
