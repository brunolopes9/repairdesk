using FluentAssertions;
using RepairDesk.Services.Loja;
using Xunit;

namespace RepairDesk.Tests.Loja;

public class TituloSeoTests
{
    [Fact]
    public void TituloCurto_LevaAMarca()
        => LojaService.TituloSeo("Bateria iPhone 13").Should().Be("Bateria iPhone 13 | LopesTech");

    [Fact]
    public void TituloLongo_CortaNoFimDeUmaPalavra_SemMarca()
    {
        var t = LojaService.TituloSeo("Película de Vidro Temperado Samsung Galaxy A14 (A145) Preta com moldura");
        t.Length.Should().BeLessThanOrEqualTo(60);
        t.Should().Be("Película de Vidro Temperado Samsung Galaxy A14 (A145) Preta");
    }

    [Fact]
    public void SemEspacos_CortaNoLimite()
        => LojaService.CortaPalavra(new string('a', 80), 60).Length.Should().Be(60);
}
