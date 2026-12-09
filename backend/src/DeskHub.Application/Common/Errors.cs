namespace DeskHub.Application.Common;

/// <summary>Base de los errores de aplicación que la API traduce a ProblemDetails.</summary>
public abstract class ApplicationErrorException : Exception
{
    protected ApplicationErrorException()
    {
    }

    protected ApplicationErrorException(string message)
        : base(message)
    {
    }

    protected ApplicationErrorException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>404: no existe o no es visible para quien pregunta.</summary>
public sealed class NotFoundException : ApplicationErrorException
{
    public NotFoundException()
        : base("El recurso no existe.")
    {
    }

    public NotFoundException(string message)
        : base(message)
    {
    }

    public NotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>409: conflicto con el estado actual (duplicado o concurrencia).</summary>
public sealed class ConflictException : ApplicationErrorException
{
    public ConflictException()
        : base("La operación entra en conflicto con el estado actual.")
    {
    }

    public ConflictException(string message)
        : base(message)
    {
    }

    public ConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>401: credenciales o sesión inválidas.</summary>
public sealed class UnauthorizedException : ApplicationErrorException
{
    public UnauthorizedException()
        : base("No autenticado.")
    {
    }

    public UnauthorizedException(string message)
        : base(message)
    {
    }

    public UnauthorizedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>403: autenticado pero sin permiso.</summary>
public sealed class ForbiddenException : ApplicationErrorException
{
    public ForbiddenException()
        : base("No tiene permiso para realizar esta acción.")
    {
    }

    public ForbiddenException(string message)
        : base(message)
    {
    }

    public ForbiddenException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
