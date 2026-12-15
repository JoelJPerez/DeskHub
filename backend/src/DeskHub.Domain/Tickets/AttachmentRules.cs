using System.Text;

namespace DeskHub.Domain.Tickets;

/// <summary>Tipo de archivo permitido: su content type canónico y cómo se reconoce su contenido.</summary>
public sealed record AttachmentType(string Extension, string ContentType, byte[][] Signatures, bool IsText);

/// <summary>
/// Reglas de los adjuntos: lista blanca de extensiones (sin SVG ni HTML, que pueden ejecutar scripts),
/// verificación de la firma del contenido y nombre de archivo saneado. El content type que se guarda
/// sale de la lista blanca, nunca del cliente.
/// </summary>
public static class AttachmentRules
{
    /// <summary>Bytes iniciales que se leen para verificar la firma.</summary>
    public const int HeaderLength = 512;

    private const string FallbackName = "archivo";

    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04];
    private static readonly byte[] ZipEmpty = [0x50, 0x4B, 0x05, 0x06];

    private static readonly Dictionary<string, AttachmentType> Types = new AttachmentType[]
    {
        new(".png", "image/png", [[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]], IsText: false),
        new(".jpg", "image/jpeg", [[0xFF, 0xD8, 0xFF]], IsText: false),
        new(".jpeg", "image/jpeg", [[0xFF, 0xD8, 0xFF]], IsText: false),
        new(".gif", "image/gif", [Encoding.ASCII.GetBytes("GIF87a"), Encoding.ASCII.GetBytes("GIF89a")], IsText: false),
        new(".webp", "image/webp", [Encoding.ASCII.GetBytes("RIFF")], IsText: false),
        new(".pdf", "application/pdf", [Encoding.ASCII.GetBytes("%PDF-")], IsText: false),
        new(".txt", "text/plain", [], IsText: true),
        new(".csv", "text/csv", [], IsText: true),
        new(".log", "text/plain", [], IsText: true),
        new(".docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", [Zip], IsText: false),
        new(".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", [Zip], IsText: false),
        new(".pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation", [Zip], IsText: false),
        new(".zip", "application/zip", [Zip, ZipEmpty], IsText: false),
    }.ToDictionary(t => t.Extension, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyCollection<string> AllowedExtensions => Types.Keys;

    /// <summary>Tipo permitido según la extensión del nombre, o null si no está en la lista blanca.</summary>
    public static AttachmentType? Resolve(string fileName)
    {
        var extension = Path.GetExtension(SanitizeFileName(fileName));
        return Types.GetValueOrDefault(extension);
    }

    /// <summary>
    /// El contenido corresponde al tipo: los binarios por su firma (magic bytes); el texto, porque
    /// no tiene bytes nulos. Así un .exe renombrado a .pdf no pasa.
    /// </summary>
    public static bool MatchesContent(AttachmentType type, ReadOnlySpan<byte> header)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (type.IsText)
        {
            return !header.Contains((byte)0);
        }

        foreach (var signature in type.Signatures)
        {
            if (header.StartsWith(signature) && (type.Extension != ".webp" || IsWebp(header)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Deja solo el nombre (sin ruta), sin caracteres de control ni reservados, en Unicode normalizado
    /// y con 255 caracteres como máximo, conservando la extensión.
    /// </summary>
    public static string SanitizeFileName(string? fileName)
    {
        var name = (fileName ?? string.Empty).Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..].Normalize(NormalizationForm.FormC);

        var builder = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            if (!char.IsControl(c) && !IsReserved(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)
            {
                builder.Append(c);
            }
        }

        name = builder.ToString().Trim().Trim('.').Trim();
        if (name.Length == 0 || name.StartsWith('.'))
        {
            name = FallbackName + name;
        }

        if (name.Length > Attachment.FileNameMaxLength)
        {
            var extension = Path.GetExtension(name);
            if (extension.Length >= Attachment.FileNameMaxLength)
            {
                extension = string.Empty;
            }

            name = name[..(Attachment.FileNameMaxLength - extension.Length)] + extension;
        }

        return name;
    }

    private static bool IsReserved(char c) => c is '<' or '>' or ':' or '"' or '|' or '?' or '*' or '/';

    private static bool IsWebp(ReadOnlySpan<byte> header) =>
        header.Length >= 12 && header[8..12].SequenceEqual("WEBP"u8);
}
