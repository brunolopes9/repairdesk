using FluentAssertions;
using RepairDesk.Services.Loja;

namespace RepairDesk.Tests.Loja;

/// <summary>14/12: os emails do cliente levam miniaturas JPG, rodapé com ícones e nunca dizem «Mender».</summary>
public class EmailsEncomendaLojaTests
{
    [Fact]
    public void Confirmada_TemMiniaturas_DadosDeFaturacao_Rodape_ESemMender()
    {
        var e = EmailsEncomendaLoja.Exemplo();
        var m = EmailsEncomendaLoja.Confirmada(e, "https://lopestech.pt/loja/encomenda?ref=LT-170&t=x");
        m.Html.Should().Contain("/assets/loja/iphone-13-128gb-luz-das-estrelas-recondicionado/1-email.jpg");
        m.Html.Should().Contain("/assets/email/whatsapp.png").And.Contain("NIF 123456789").And.Contain("MB WAY");
        m.Html.Should().Contain("Desconto (EXEMPLO8)");
        (m.Html + m.Texto + m.Assunto).Should().NotContain("Mender");
        var pasta = Environment.GetEnvironmentVariable("EMAIL_PREVIEW");
        if (!string.IsNullOrEmpty(pasta)) File.WriteAllText(Path.Combine(pasta, "confirmada.html"), m.Html);
    }
}
