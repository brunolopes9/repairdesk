using FluentAssertions;
using RepairDesk.Services.Vendas;
using Xunit;

namespace RepairDesk.Tests.Vendas;

public class NomeDocumentoPdfTests
{
    [Fact]
    public void Data_numero_e_cliente()
        => NomeDocumentoPdf.Criar(new DateTime(2026, 12, 28), "FT EQUIPAMENTOS/1", "Junta de Freguesia de São Pedro de France", "fatura")
            .Should().Be("2026-12-28 FT EQUIPAMENTOS-1 - Junta de Freguesia de São Pedro de France.pdf");

    [Fact]
    public void Sem_cliente_nem_numero_usa_o_fallback()
        => NomeDocumentoPdf.Criar(new DateTime(2026, 1, 5), null, null, "orcamento").Should().Be("2026-01-05 orcamento.pdf");

    [Fact]
    public void Tira_caracteres_que_o_Windows_nao_aceita()
        => NomeDocumentoPdf.Criar(null, "FR A/2", "Loja: \"Sol\" | Lda?", "x").Should().Be("FR A-2 - Loja- -Sol- - Lda-.pdf");
}
