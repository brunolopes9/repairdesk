using RepairDesk.Core.Enums;

namespace RepairDesk.Services.Vendas;

/// <summary>
/// Linha de venda. Com <see cref="CompraLinhaId"/> = unidade(s) de um lote de stock; sem = serviço /
/// mão de obra (IVA sobre o valor todo, sem dedução associada — SPEC §5.5).
/// </summary>
public sealed record VendaLinhaWriteRequest(
    Guid? Id,
    Guid? CompraLinhaId,
    string? Descricao,
    int Quantidade,
    /// <summary>Preço unitário cobrado, com IVA. Para lotes, a UI propõe o preço final do motor (SPEC §3.2).</summary>
    int PrecoUnitarioCents,
    int DescontoCents = 0,
    /// <summary>Taxa de IVA da venda em % (23, 13, 6, 0). Null → taxa normal.</summary>
    decimal? IvaRate = null,
    string? Imei = null,
    /// <summary>Sprint 594: peça ainda sem stock — estado da encomenda, custo estimado (c/ IVA, cêntimos) e nota.</summary>
    PecaEncomendaEstado? Encomenda = null,
    int? CustoEstimadoCents = null,
    string? EncomendaNota = null,
    /// <summary>Sprint 642: parte recebida por fora da fatura (sem IVA, não vai ao Moloni, conta no lucro).</summary>
    bool PorFora = false,
    /// <summary>Sprint 642: custo sem fatura desta linha (total, cêntimos) — linhas que não são do stock.</summary>
    int? CustoSemFaturaCents = null,
    /// <summary>Sprint 680: parte da linha por fora (total, cêntimos); o preço unitário acima é o faturado.</summary>
    int? PorForaCents = null);

public sealed record VendaWriteRequest(
    VendaTipo Tipo,
    Guid? ClienteId,
    string? Equipamento,
    string? Problema,
    string? Notas,
    IReadOnlyList<VendaLinhaWriteRequest> Linhas,
    /// <summary>Só na criação: estado inicial (por omissão Orçamento; venda ao balcão = Entregue).</summary>
    VendaEstado? Estado = null,
    PaymentMethod? PaymentMethod = null,
    /// <summary>Previsão de entrega mostrada ao cliente no portal.</summary>
    DateTime? PrevistoPara = null,
    /// <summary>Sprint 679: adiantamento pedido (cêntimos). null = não mexe; 0 = sem adiantamento.</summary>
    int? AdiantamentoCents = null);

/// <summary>Sprint 679: o cliente pagou (ou afinal não) o adiantamento; nº da fatura do adiantamento opcional.</summary>
public sealed record AdiantamentoRecebidoRequest(bool Recebido, string? Fatura = null);

public sealed record MudarEstadoVendaRequest(VendaEstado Estado, PaymentMethod? PaymentMethod = null, bool PorReceber = false);

/// <summary>Sprint 650: marca uma venda entregue como paga (false) ou ainda por receber (true).</summary>
public sealed record PagamentoVendaRequest(bool PorReceber);

/// <summary>Nº da fatura emitida fora do Mender (Moloni). Vazio = limpar.</summary>
public sealed record RegistarFaturaRequest(string? InvoiceNumber, DateTime? InvoiceEmittedAt);

/// <summary>Sprint 616: marcar/desmarcar uma venda como tratada fora do Mender (motivo obrigatório ao marcar).</summary>
public sealed record ForaApuramentoRequest(bool Ativo, string? Motivo);

/// <summary>Sprint 563: corrigir preço/IVA de uma linha de venda já entregue (sem mexer em qtd nem stock).</summary>
public sealed record CorrigirPrecoLinha(Guid Id, int PrecoUnitarioCents, decimal IvaRate);

/// <summary>18/11: a peça que saiu foi outra (ex.: dois suportes ao mesmo preço) — troca o lote, o stock acerta-se.</summary>
public sealed record TrocarLoteRequest(Guid CompraLinhaId, string? Motivo = null);

public sealed record CorrigirPrecosRequest(IReadOnlyList<CorrigirPrecoLinha> Linhas, string? Motivo);

/// <summary>Sprint 571: inclui os dados fiscais para o ecrã de emissão propor "com NIF" já preenchido.</summary>
public sealed record VendaClienteResumo(Guid Id, string Nome, string Telefone, string? Nif = null, string? NomeFaturacao = null,
    string? Morada = null, string? CodigoPostal = null, string? Localidade = null);

public sealed record VendaItemDto(
    Guid Id,
    Guid? CompraLinhaId,
    string Descricao,
    int Quantidade,
    int PrecoUnitarioCents,
    int DescontoCents,
    decimal IvaRate,
    int TotalCents,
    int IvaCents,
    string? Imei,
    // Snapshot do lote e contas do motor de IVA (euros, sem arredondar — a UI arredonda).
    decimal? CustoUnitarioPago,
    decimal? TaxaIvaCompra,
    decimal CustoDasPecas,
    decimal IvaAPagarEstado,
    decimal Lucro,
    /// <summary>Sprint 594: peça por encomendar/encomendada (sem lote ainda); o custo estimado vem em CustoUnitarioPago.</summary>
    PecaEncomendaEstado? Encomenda = null,
    string? EncomendaNota = null,
    bool PorFora = false,
    /// <summary>Sprint 680: parte por fora desta linha (cêntimos); TotalCents é o faturado.</summary>
    int PorForaCents = 0,
    /// <summary>20/11: portes da compra por unidade (como pagos, c/ IVA) — já descontados no Lucro.</summary>
    decimal? PortesUnitario = null,
    /// <summary>15/12: bem em segunda mão — IVA só sobre a margem; na fatura sai com o motivo M13.</summary>
    bool RegimeMargem = false);

/// <summary>Sprint 594: uma peça em falta numa reparação — para saber o que encomendar e o que está a chegar.</summary>
public sealed record PecaEncomendaDto(
    Guid VendaId, int VendaNumero, VendaTipo Tipo, VendaEstado Estado, string? Cliente, string? Equipamento,
    Guid ItemId, string Descricao, int Quantidade, decimal CustoEstimado, int PrecoUnitarioCents,
    PecaEncomendaEstado Encomenda, string? Nota, DateTime Desde);

public sealed record MarcarEncomendaRequest(PecaEncomendaEstado Encomenda, string? Nota = null);

public sealed record VendaDto(
    Guid Id,
    int Numero,
    VendaTipo Tipo,
    VendaEstado Estado,
    DateTime Data,
    DateTime CreatedAt,
    VendaClienteResumo? Cliente,
    string? Equipamento,
    string? Problema,
    int TotalCents,
    int IvaCents,
    decimal IvaAPagarEstado,
    decimal Lucro,
    PaymentMethod PaymentMethod,
    string? InvoiceNumber,
    DateTime? InvoiceEmittedAt,
    bool FaturaPorRegistar,
    string? Notas,
    IReadOnlyList<VendaItemDto> Items,
    /// <summary>Slug do portal do cliente (/r/{slug}) — só reparações.</summary>
    string? PublicSlug = null,
    DateTime? PrevistoPara = null,
    /// <summary>Slug da garantia emitida (/g/{slug}), se existir.</summary>
    string? GarantiaSlug = null,
    /// <summary>Sprint 565: há PDF da fatura (importado do Moloni).</summary>
    bool TemFaturaPdf = false,
    /// <summary>Sprint 567: "invoice" (fatura) ou "invoiceReceipt" (fatura-recibo) emitida pelo Mender no Moloni ON.</summary>
    string? MoloniDocumentoTipo = null,
    string? MoloniReciboNumero = null,
    string? MoloniOrcamentoNumero = null,
    /// <summary>Fatura-recibo, ou fatura com recibo. Null quando não há documento Moloni.</summary>
    bool? Paga = null,
    VendaAtividade Atividade = VendaAtividade.Loja,
    /// <summary>Sprint 616: tratada fora do Mender — sem IVA no Mender, lucro pelo valor inteiro.</summary>
    bool ForaApuramento = false,
    string? ForaApuramentoMotivo = null,
    /// <summary>Sprint 650: entregue mas ainda não paga.</summary>
    bool PorReceber = false,
    DateTime? RecebidoEm = null,
    int? AdiantamentoCents = null,
    DateTime? AdiantamentoRecebidoEm = null,
    string? AdiantamentoFatura = null);

public sealed record VendaImeiLookupDto(
    Guid VendaId,
    int Numero,
    DateTime Data,
    string Descricao,
    string? ClienteNome);

