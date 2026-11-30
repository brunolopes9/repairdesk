using FluentAssertions;
using RepairDesk.Services.Loja;
using Xunit;

namespace RepairDesk.Tests.Loja;

/// <summary>30/11: a etiqueta de qualidade só diz o que o fornecedor escreveu.</summary>
public class QualidadePecaTests
{
    [Theory]
    [InlineData("Flex de power para iph XS / XS Max (pulled)", "pulled")]
    [InlineData("Flex power iPhone XS com flash e microfone (original)", "original")]
    [InlineData("Touch e lcd com frame Samsung A16 5G azul/preto (Service Pack)", "service-pack")]
    [InlineData("Ecrã completo Samsung A52 / A52 5G com frame (Original Remaded)", "recondicionado")]
    [InlineData("Ecrã iPhone 12 Pro Max Soft-OLED Pixdura", "soft-oled")]
    [InlineData("PIXDURA For Apple iPhone 14 Display And Digitizer In-Cell Premium", "incell")]
    [InlineData("Bateria iPhone 14 (OEM)", "oem")]
    [InlineData("Bateria iPhone 13 Pro (sem placa)", "sem-placa")]
    [InlineData("Quality: Highly Compatible Touch+Display A12", null)]
    [InlineData("Ecrã iPhone 5s preto", null)]
    [InlineData("Touch e lcd iph 5s compatível", "compativel")]
    public void Deteta_so_o_que_esta_escrito(string texto, string? esperado)
        => QualidadePeca.Detetar([texto]).Should().Be(esperado);

    [Fact]
    public void Pulled_vence_original_quando_os_dois_aparecem()
        => QualidadePeca.Detetar(["Flex power iPhone XS (original)", "Flex de power para iph XS (pulled)"]).Should().Be("pulled");

    [Fact]
    public void Escolhida_no_editor_manda_e_nenhuma_esconde()
    {
        QualidadePeca.Efetiva("premium", true, () => "oem").Should().Be("premium");
        QualidadePeca.Efetiva(QualidadePeca.Nenhuma, true, () => "oem").Should().BeNull();
        QualidadePeca.Efetiva(null, true, () => "oem").Should().Be("oem");
        QualidadePeca.Efetiva(null, false, () => "oem").Should().BeNull();
        QualidadePeca.Rotulo("service-pack").Should().Be("Service Pack");
        QualidadePeca.Valida("inventada").Should().BeFalse();
        QualidadePeca.Usada("pulled").Should().BeTrue();
    }
}
