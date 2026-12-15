using System.Text;
using DeskHub.Domain.Tickets;

namespace DeskHub.Domain.UnitTests.Tickets;

public sealed class AttachmentRulesTests
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n...");
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13];
    private static readonly byte[] Exe = [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00];
    private static readonly byte[] Docx = [0x50, 0x4B, 0x03, 0x04, 0x14, 0x00];

    [Theory]
    [InlineData("informe.pdf", "application/pdf")]
    [InlineData("CAPTURA.PNG", "image/png")]
    [InlineData("datos.csv", "text/csv")]
    [InlineData("carta.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [InlineData("logs.zip", "application/zip")]
    public void ExtensionesPermitidas_TienenSuContentTypeCanonico(string nombre, string contentType) =>
        AttachmentRules.Resolve(nombre)!.ContentType.Should().Be(contentType);

    [Theory]
    [InlineData("virus.exe")]
    [InlineData("dibujo.svg")]
    [InlineData("pagina.html")]
    [InlineData("pagina.htm")]
    [InlineData("script.js")]
    [InlineData("sin-extension")]
    public void ExtensionesRechazadas(string nombre) => AttachmentRules.Resolve(nombre).Should().BeNull();

    [Fact]
    public void FirmaCorrecta_Pasa()
    {
        AttachmentRules.MatchesContent(AttachmentRules.Resolve("a.pdf")!, Pdf).Should().BeTrue();
        AttachmentRules.MatchesContent(AttachmentRules.Resolve("a.png")!, Png).Should().BeTrue();
        AttachmentRules.MatchesContent(AttachmentRules.Resolve("a.docx")!, Docx).Should().BeTrue();
    }

    [Fact]
    public void ExeRenombradoAPdf_NoPasa() =>
        AttachmentRules.MatchesContent(AttachmentRules.Resolve("factura.pdf")!, Exe).Should().BeFalse();

    [Fact]
    public void Texto_ConBytesNulos_NoPasa()
    {
        var txt = AttachmentRules.Resolve("notas.txt")!;
        AttachmentRules.MatchesContent(txt, "hola, mundo"u8).Should().BeTrue();
        AttachmentRules.MatchesContent(txt, Exe).Should().BeFalse();
    }

    [Theory]
    [InlineData(@"C:\Users\x\Desktop\factura.pdf", "factura.pdf")]
    [InlineData("../../etc/passwd.txt", "passwd.txt")]
    [InlineData("nombre\u0000con\u0007control.pdf", "nombreconcontrol.pdf")]
    [InlineData("a<b>c:d\"e|f?g*.pdf", "abcdefg.pdf")]
    [InlineData("  ...pdf", "pdf")]
    [InlineData("", "archivo")]
    [InlineData("reporte\u202Efdp.exe", "reportefdp.exe")]
    public void NombreSaneado(string original, string esperado) =>
        AttachmentRules.SanitizeFileName(original).Should().Be(esperado);

    [Fact]
    public void NombreLargo_SeRecortaConservandoLaExtension()
    {
        var nombre = AttachmentRules.SanitizeFileName(new string('a', 300) + ".pdf");

        nombre.Should().HaveLength(Attachment.FileNameMaxLength).And.EndWith(".pdf");
    }
}
