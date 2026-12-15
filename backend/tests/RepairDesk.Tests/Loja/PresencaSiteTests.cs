using FluentAssertions;
using RepairDesk.Services.Loja;
using Xunit;

namespace RepairDesk.Tests.Loja;

public class PresencaSiteTests
{
    private static readonly Guid T = Guid.NewGuid();

    [Fact]
    public void MostraPaginaAtual_TempoNaPagina_EAvisaCheckoutSoUmaVez()
    {
        var p = new PresencaSite();
        var t0 = new DateTime(2026, 12, 15, 18, 0, 0, DateTimeKind.Utc);
        p.Registar(T, "s1", "v1", "pagina", "/loja/", "Loja", null, null, null, "Telemóvel", "iOS", "facebook", t0);
        p.Registar(T, "s1", "v1", "pagina", "/loja/finalizar", "Finalizar encomenda", null, null, null, null, null, null, t0.AddSeconds(30));
        p.Registar(T, "s1", "v1", "ativo", "/loja/finalizar", "Finalizar encomenda", null, null, null, null, null, null, t0.AddSeconds(50));
        p.Registar(T, "s1", "v1", "checkout", "/loja/finalizar", null, 262.6m, null, null, null, null, null, t0.AddSeconds(51)).Should().BeTrue();
        p.Registar(T, "s1", "v1", "checkout", "/loja/finalizar", null, 262.6m, null, null, null, null, null, t0.AddSeconds(52)).Should().BeFalse("só um aviso por visita");
        p.Registar(T, "s1", "v1", "pagamento", "/loja/finalizar", null, 262.6m, "LT-176", "Ana Teste", null, null, null, t0.AddSeconds(60));

        var agora = p.Agora(T, t0.AddSeconds(70)).Single();
        agora.Ativo.Should().BeTrue();
        agora.Caminho.Should().Be("/loja/finalizar");
        agora.PaginaDesde.Should().Be(t0.AddSeconds(30));
        agora.Paginas.Should().Be(2);
        agora.Cliente.Should().Be("Ana Teste");
        agora.Encomenda.Should().Be("LT-176");
        agora.Origem.Should().Be("facebook");
        p.Agora(Guid.NewGuid(), t0.AddSeconds(70)).Should().BeEmpty("outra empresa não vê");

        p.Agora(T, t0.AddMinutes(3)).Single().Ativo.Should().BeFalse("sem sinal há mais de 90 s");
        p.Agora(T, t0.AddMinutes(20)).Should().BeEmpty("esquecida ao fim de 15 min");
    }

    [Fact]
    public void SeparadorEscondido_DeixaDeEstarAtivo_EVoltaComOSinal()
    {
        var p = new PresencaSite();
        var t0 = DateTime.UtcNow;
        p.Registar(T, "s2", "v2", "pagina", "/", "Início", null, null, null, null, null, null, t0);
        p.Registar(T, "s2", "v2", "saida", "/", null, null, null, null, null, null, null, t0.AddSeconds(5));
        p.Agora(T, t0.AddSeconds(6)).Single(x => x.Sessao == "s2").Ativo.Should().BeFalse();
        p.Registar(T, "s2", "v2", "ativo", "/", "Início", null, null, null, null, null, null, t0.AddSeconds(20));
        p.Agora(T, t0.AddSeconds(21)).Single(x => x.Sessao == "s2").Ativo.Should().BeTrue();
    }
}
