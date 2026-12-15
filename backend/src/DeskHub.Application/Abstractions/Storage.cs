namespace DeskHub.Application.Abstractions;

/// <summary>
/// Almacenamiento de archivos del tenant del scope actual. Cada tenant tiene su propia carpeta: una
/// clave de otro tenant, leída desde este scope, simplemente no existe.
/// </summary>
public interface IFileStorage
{
    Task SaveAsync(string key, Stream content, CancellationToken cancellationToken);

    /// <summary>El contenido, o null si la clave no existe en el almacenamiento de este tenant.</summary>
    Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken);

    /// <summary>Borra el archivo si existe (idempotente).</summary>
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}

/// <summary>Configuración de la sección <c>Storage</c>.</summary>
public sealed class StorageOptions
{
    public const string Section = "Storage";

    /// <summary>Carpeta raíz de los adjuntos; relativa a la raíz de la aplicación si no es absoluta.</summary>
    public string AttachmentsPath { get; set; } = "App_Data/attachments";

    public int MaxFileSizeMb { get; set; } = 10;

    public long MaxFileSizeBytes => MaxFileSizeMb * 1024L * 1024L;
}
