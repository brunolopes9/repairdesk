using FluentAssertions;
using RepairDesk.Services.Vendas;

namespace RepairDesk.Tests.Vendas;

/// <summary>
/// Faturas emitidas no Portal das Finanças — texto sintético com a ordem em que o PdfPig lê o PDF da AT
/// (nome do cliente depois do NIF, números das linhas partidos), sem dados reais.
/// </summary>
public class AtFaturaParserTests
{
    private static string Fatura(string numero, string[] adquirente, string[] itens, string[] quadroIva, string total)
    {
        var via = string.Join('\n', new[]
        {
            $"Fatura <{numero}>", "emitida em 27/11/2026", "{VIA}", "ATCUD:ABCD1234-4",
            "DADOS DO TRANSMITENTE DE BENS OU DO PRESTADOR DE SERVIÇOS", "NOME EMITENTE DE TESTE",
            "DOMICÍLIO RUA DO TESTE 1  1000-001 LISBOA", "NÚMERO DE IDENTIFICAÇÃO FISCAL (NIF) - 100000002",
        }.Concat(adquirente).Concat(new[]
        {
            "DADOS DO ADQUIRENTE DE BENS OU DE SERVIÇOS", "Documento emitido a título de: Pagamento dos bens ou dos serviços",
            "DADOS DA TRANSMISSÃO DE BENS OU DA PRESTAÇÃO DE SERVIÇOS", "DESCRIÇÃO QTD VALOR", "UNITÁRIO DESCONTO TAXA IVA TOTAL C/IMPOSTO",
        }).Concat(itens).Concat(new[] { "IVA", "Taxa |  Motivo de isenção/não sujeição/não tributação Valor Tributável Valor IVA" })
          .Concat(quadroIva).Concat(new[]
        {
            "Valor ilíquido 400,00 €", $"TOTAL DO DOCUMENTO {total}", "Imposto do Selo 0,00 €", "TOTAIS DO DOCUMENTO",
            "Documento emitido eletronicamente. Disponível para consulta no Portal das Finanças (https://www.portaldasfinancas.gov.pt). de 1Página 1",
        }));
        return via.Replace("{VIA}", "Original") + "\n\n" + via.Replace("{VIA}", "Duplicado");
    }

    private static readonly string Website = Fatura("FT ATSIRE01FT/4",
        ["NOME", "SEDE OU DOMICÍLIO RUA DAS FLORES 2, 3500-000 VISEU, PORTUGAL", "NÚMERO DE IDENTIFICAÇÃO FISCAL 500000000", "EMPRESA EXEMPLO LDA"],
        ["OUT - SOFTWARE-IB", "Serviço", "Design e programação do website à medida, adaptado a", "telemóvel e computador",
         "1 N/A S/IVA", "550,00 € 150,00 € IVA", "23 % 492,00 €"],
        ["23,00% - Taxa Normal - Continente 400,00 € 92,00 €"], "492,00 €");

    [Fact]
    public void Le_Numero_Data_ClienteBaralhado_EODescontoJaAplicado()
    {
        AtFaturaParser.Matches(Website).Should().BeTrue();
        var f = AtFaturaParser.Parse(Website)!;
        f.Numero.Should().Be("FT ATSIRE01FT/4");
        f.Data.Should().Be(new DateTime(2026, 11, 27));
        f.ClienteNome.Should().Be("EMPRESA EXEMPLO LDA");
        f.ClienteNif.Should().Be("500000000");
        f.ClienteMorada.Should().Be("RUA DAS FLORES 2, 3500-000 VISEU, PORTUGAL");
        f.Linhas.Should().ContainSingle().Which.Should().BeEquivalentTo(new FaturaVendaLinha(
            "Design e programação do website à medida, adaptado a telemóvel e computador", 1, 40000, 23m));
        f.TotalCents.Should().Be(49200);
        f.MotivoIsencao.Should().BeNull();
    }

    [Fact]
    public void DuasTaxas_UmaLinhaPorTaxa_EMotivoDaIsencao()
    {
        var texto = Fatura("FR ATSIRE01FR/2",
            ["NOME CLIENTE PARTICULAR", "NÚMERO DE IDENTIFICAÇÃO FISCAL 200000004"],
            ["Reparação de ecrã", "1 UN 81,30 € 0,00 €", "23 % 100,00 €", "Formação", "1 UN 50,00 € 0,00 € 50,00 €"],
            ["23,00% - Taxa Normal - Continente 81,30 € 18,70 €", "0,00% - M07 - Isento artigo 9.º do CIVA 50,00 € 0,00 €"],
            "150,00 €").Replace("Fatura <", "Fatura-Recibo <");
        var f = AtFaturaParser.Parse(texto)!;
        f.Numero.Should().Be("FR ATSIRE01FR/2");
        f.ClienteNome.Should().Be("CLIENTE PARTICULAR");
        f.ClienteMorada.Should().BeNull();
        f.Linhas.Select(l => (l.PrecoUnitarioSemIvaCents, l.IvaRate)).Should().Equal((8130, 23m), (5000, 0m));
        f.MotivoIsencao.Should().Be("M07 - Isento artigo 9.º do CIVA");
        f.TotalCents.Should().Be(15000);
    }

    [Fact]
    public void ConsumidorFinal_PeloNifGenerico()
    {
        var texto = Fatura("FT ATSIRE01FT/5", ["NOME", "NÚMERO DE IDENTIFICAÇÃO FISCAL 999999990"],
            ["Substituição de bateria", "1 UN 45,00 € 0,00 €", "23 % 55,35 €"],
            ["23,00% - Taxa Normal - Continente 45,00 € 10,35 €"], "55,35 €");
        var f = AtFaturaParser.Parse(texto)!;
        f.ConsumidorFinal.Should().BeTrue();
        f.ClienteNif.Should().BeNull();
    }

    [Fact]
    public void TotalQueNaoBate_DevolveNull()
        => AtFaturaParser.Parse(Website.Replace("TOTAL DO DOCUMENTO 492,00 €", "TOTAL DO DOCUMENTO 500,00 €")).Should().BeNull();

    [Fact]
    public void FaturaDoMoloni_NaoEAt()
        => AtFaturaParser.Matches("Powered by Moloni ON\nFatura FT SOFTWARE/11\nData de emissão: 11/10/2026").Should().BeFalse();
}
