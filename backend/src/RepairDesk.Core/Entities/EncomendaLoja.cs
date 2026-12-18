using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Enums;

namespace RepairDesk.Core.Entities;

/// <summary>
/// Sprint 656: encomenda feita na loja do lopestech.pt. O preço de cada linha é o do servidor no momento do checkout
/// (nunca o que o browser mandou). Paga → cria a venda no Mender (o stock sai) e fica por faturar para o dono.
/// </summary>
public class EncomendaLoja : BaseEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    /// <summary>Nº visível por empresa.</summary>
    public int Numero { get; set; }
    /// <summary>Código público mostrado ao cliente (ex.: «LT-7K3QX9»).</summary>
    public required string Referencia { get; set; }
    /// <summary>SHA-256 do token secreto do link de seguimento (o token em claro só existe no link do cliente).</summary>
    public required string TokenHash { get; set; }
    /// <summary>14/12: o mesmo token, cifrado (ISecretProtector) — para os emails seguintes levarem o link de seguimento.
    /// Null nas encomendas antigas.</summary>
    public string? TokenCifrado { get; set; }

    public EncomendaLojaEstado Estado { get; set; }

    public required string Nome { get; set; }
    public required string Email { get; set; }
    public required string Telefone { get; set; }
    public string? Nif { get; set; }
    public required string Morada { get; set; }
    public required string CodigoPostal { get; set; }
    public required string Localidade { get; set; }
    public string? Notas { get; set; }
    /// <summary>15/12: morada de faturação diferente da de entrega (null = a mesma). O nome é opcional (null = <see cref="Nome"/>).</summary>
    public string? FaturacaoNome { get; set; }
    public string? FaturacaoMorada { get; set; }
    public string? FaturacaoCodigoPostal { get; set; }
    public string? FaturacaoLocalidade { get; set; }

    public required string Transportadora { get; set; }
    public long PortesCents { get; set; }
    /// <summary>Soma dos produtos ANTES do desconto.</summary>
    public long SubtotalCents { get; set; }
    /// <summary>14/12: desconto do código (só nos produtos). Total = Subtotal − Desconto + Portes.</summary>
    public long DescontoCents { get; set; }
    public Guid? CodigoDescontoId { get; set; }
    /// <summary>Texto do código usado (fica mesmo que o código seja apagado).</summary>
    public string? CodigoDesconto { get; set; }
    public long TotalCents { get; set; }

    public string? StripeSessionId { get; set; }
    public string? StripePaymentIntentId { get; set; }
    public DateTime? PagaEm { get; set; }
    /// <summary>17/12: quando passou a «Em preparação» (histórico na página do cliente).</summary>
    public DateTime? EmPreparacaoEm { get; set; }
    /// <summary>18/12: lembrete de pagamento Multibanco enviado (só um por encomenda).</summary>
    public DateTime? LembretePagamentoEm { get; set; }
    /// <summary>18/12: token de concorrência — o callback do ifthenpay, o polling do site e o job podem confirmar o
    /// mesmo pagamento ao mesmo tempo; só quem grava primeiro cria a venda (o outro recebe conflito e sai).</summary>
    public Guid Versao { get; set; } = Guid.NewGuid();
    public DateTime? EnviadaEm { get; set; }
    public DateTime? EntregueEm { get; set; }
    public DateTime? CanceladaEm { get; set; }
    public string? NumeroSeguimento { get; set; }

    /// <summary>23/11: pagamento dentro do site — «mbway», «mb» (referência Multibanco) ou «link» (página do ifthenpay: cartão,
    /// Apple/Google Pay). Null = encomendas antigas (Pay by Link / Stripe).</summary>
    public string? MetodoPagamento { get; set; }
    /// <summary>RequestId do ifthenpay (MB WAY ou Multibanco) — serve para perguntar o estado sem depender do callback.</summary>
    public string? PagamentoPedidoId { get; set; }
    public string? MbEntidade { get; set; }
    public string? MbReferencia { get; set; }
    public DateTime? MbValidade { get; set; }

    /// <summary>Sprint 659: conta de cliente que fez a encomenda (null = compra sem conta).</summary>
    public Guid? ClienteLojaId { get; set; }

    /// <summary>Venda criada quando ficou paga (stock e faturação seguem por aí).</summary>
    public Guid? VendaId { get; set; }
    /// <summary>Pago mas a venda não foi criada (ex.: vendido ao balcão entretanto) — o dono tem de resolver/reembolsar.</summary>
    public string? Problema { get; set; }

    /// <summary>14/12: fatura emitida (fica na venda) e enviada ao cliente por email.</summary>
    public DateTime? FaturaEnviadaEm { get; set; }

    public List<EncomendaLojaLinha> Linhas { get; set; } = new();
}

public class EncomendaLojaLinha : BaseEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid EncomendaId { get; set; }
    public EncomendaLoja? Encomenda { get; set; }
    public Guid ProdutoLojaId { get; set; }
    public Guid? ArtigoId { get; set; }
    public required string Slug { get; set; }
    public required string Titulo { get; set; }
    public int Quantidade { get; set; }
    public long PrecoUnitarioCents { get; set; }
    /// <summary>14/12: parte do desconto do código nesta linha (total da linha, cêntimos).</summary>
    public long DescontoCents { get; set; }
}
