using FluentAssertions;
using RepairDesk.Services.Loja;
using Xunit;

namespace RepairDesk.Tests.Loja;

/// <summary>30/11: a ficha do fornecedor achada pelo nome tem de ser a mesma variante (frame, Service Pack, recondicionado…).</summary>
public class MesmaVarianteTests
{
    [Theory]
    // A05s da LC Phones sem frame ≠ «With Frame Service Pack» do 4Phones.
    [InlineData("Samsung Galaxy A05s A057F - Full Front LCD Digitizer Black", "Samsung Galaxy A05s A057F Display And Digitizer With Frame Black Service Pack", false)]
    // A12 compatível da Tudo4Mobile ≠ Service Pack.
    [InlineData("Touch e lcd com frame Samsung A12 preto", "Samsung Galaxy A12 A125F Display And Digitizer With Frame Black Service Pack", false)]
    [InlineData("Touch e lcd com frame Samsung A12 preto", "Touch+Display+Frame Samsung Galaxy A12/A125 Black", true)]
    [InlineData("Touch e lcd com frame Samsung A16 5G azul/preto (Service Pack)", "Samsung Galaxy A16 5G Display And Digitizer With Frame Black Service Pack", true)]
    // Pedimos Service Pack e o título não o diz → não serve.
    [InlineData("Ecrã Samsung A15 (Service Pack)", "Samsung Galaxy A15 Display And Digitizer With Frame Black", false)]
    [InlineData("Ecrã Samsung A15 com frame", "Samsung Galaxy A15 Display Without Frame Black", false)]
    [InlineData("Ecrã iPhone 13 Soft-OLED", "iPhone 13 Display And Digitizer Black Soft-OLED", true)]
    [InlineData("Ecrã iPhone 13", "iPhone 13 Display And Digitizer Black Refurbished", false)]
    [InlineData("Moldura Samsung A15 azul", "Samsung Galaxy A15 Middle Frame Blue", true)]
    [InlineData("Bateria iPhone 14 (OEM)", "iPhone 14 Battery OEM", true)]
    public void So_aceita_a_mesma_variante(string nome, string titulo, bool esperado)
        => FichaFornecedor.MesmaVariante(nome, titulo).Should().Be(esperado);
}
