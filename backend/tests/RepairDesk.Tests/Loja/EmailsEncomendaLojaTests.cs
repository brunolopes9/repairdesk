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

    [Fact]
    public void LembretePagamento_TrocaAIntroducao_EMantemAReferencia()
    {
        var e = EmailsEncomendaLoja.Exemplo();
        var m = EmailsEncomendaLoja.LembretePagamento(e, "12537", "544 241 017", 20m, new DateTime(2026, 12, 20), "https://lopestech.pt/loja/encomenda?ref=x&t=y");
        m.Assunto.Should().StartWith("Ainda vais a tempo");
        m.Html.Should().Contain("ainda está à espera do pagamento").And.Contain("544 241 017").And.Contain("20/12");
        m.Html.Should().NotContain("está registada e fica reservada até ao pagamento");
    }
}
