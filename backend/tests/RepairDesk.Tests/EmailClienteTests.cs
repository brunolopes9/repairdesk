using FluentAssertions;
using RepairDesk.Core.Validation;
using Xunit;

namespace RepairDesk.Tests;

public class EmailClienteTests
{
    [Theory]
    [InlineData("andre_felgar@hotmail.com", true)]
    [InlineData("andre_felgar@hotmail.combia te", false)]
    [InlineData("nome@gmail", false)]
    [InlineData("nome gmail.com", false)]
    [InlineData("a.b+c@sapo.pt", true)]
    public void Valido(string email, bool ok) => EmailCliente.Valido(email).Should().Be(ok);

    [Fact]
    public void Sugestao_CortaOLixoDepoisDoDominioConhecido()
        => EmailCliente.Sugestao("andre_felgar@hotmail.combia te").Should().Be("andre_felgar@hotmail.com");

    [Fact]
    public void Sugestao_JuntaEspacos()
        => EmailCliente.Sugestao("joao silva@gmail.com").Should().Be("joaosilva@gmail.com");

    [Fact]
    public void Sugestao_NaoAdivinhaErrosDeEscrita()
        => EmailCliente.Sugestao("nome@gmial.com").Should().BeNull();
}
