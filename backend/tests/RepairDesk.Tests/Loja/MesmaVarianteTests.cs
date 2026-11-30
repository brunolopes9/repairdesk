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
    // Cor: a tampa azul não fica com as fotos da preta; sem cor num dos lados não se compara.
    [InlineData("Tampa traseira Samsung Galaxy S9 azul", "Samsung Galaxy S9 G960 Battery Cover Black", false)]
    [InlineData("Tampa traseira Samsung Galaxy S9 azul", "Back Cover Samsung Galaxy S9/G960 Blue", true)]
    [InlineData("Ecrã Samsung A16 5G azul / preto", "Samsung Galaxy A16 5G Display Black", true)]
    [InlineData("Tampa traseira iPhone 13", "iPhone 13 Back Glass Blue", true)]
    // Tipo de peça: o ecrã não fica com a película do mesmo modelo.
    [InlineData("Ecrã Huawei P Smart 2019 / 2020 com frame preto", "Vidro Temperado Hoco G5 Huawei P Smart 2019/2020 Preto", false)]
    [InlineData("Película de vidro Samsung A15", "Samsung Galaxy A15 Tempered Glass", true)]
    [InlineData("Tampa traseira Samsung A16 azul", "Samsung Galaxy A16 Battery Cover Blue", true)]
    [InlineData("Bateria iPhone 13", "iPhone 13 Battery Cover Blue", false)]
    public void So_aceita_a_mesma_variante(string nome, string titulo, bool esperado)
        => FichaFornecedor.MesmaVariante(nome, titulo).Should().Be(esperado);

    [Theory]
    [InlineData("N/A", "Tampa traseira Samsung Galaxy S9 azul", "Samsung")]
    [InlineData("n/a", "Ecrã Huawei P Smart 2019", "Huawei")]
    [InlineData("Hoco", "Carregador Hoco N83", "Hoco")]
    public void Marca_ignora_NA(string fornecedor, string titulo, string esperado)
        => ProdutoAutomatico.Marca(fornecedor, titulo).Should().Be(esperado);
}
