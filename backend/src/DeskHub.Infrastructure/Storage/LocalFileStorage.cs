using DeskHub.Application.Abstractions;

namespace DeskHub.Infrastructure.Storage;

/// <summary>
/// Adjuntos en disco: <c>{AttachmentsPath}/{tenantId}/{clave}</c>. La raíz depende del tenant del scope,
/// y una clave que intente salir de esa carpeta (<c>..</c>, ruta absoluta) se rechaza.
/// </summary>
public sealed class LocalFileStorage(ITenantContext tenantContext, StorageOptions options) : IFileStorage
{
    private string Root => Path.GetFullPath(Path.Combine(options.AttachmentsPath, tenantContext.Tenant.Id.ToString("N")));

    public async Task SaveAsync(string key, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // CreateNew: una clave nunca se sobrescribe.
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 81920, useAsync: true);
        await content.CopyToAsync(file, cancellationToken);
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        var path = Resolve(key);
        Stream? stream = File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 81920, useAsync: true)
            : null;
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        File.Delete(Resolve(key));
        return Task.CompletedTask;
    }

    private string Resolve(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var root = Root;
        var path = Path.GetFullPath(Path.Combine(root, key));
        if (Path.IsPathRooted(key) || !path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("La clave de almacenamiento no es válida.", nameof(key));
        }

        return path;
    }
}
