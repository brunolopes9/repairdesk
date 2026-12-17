using RepairDesk.Core.Enums;

namespace RepairDesk.Services.Compras;

/// <summary>Linha de compra (= lote de stock) com todos os valores calculados por unidade e totais.</summary>
public sealed record CompraLinhaDto(
    Guid Id,
    int Numero,
    string Descricao,
    int Quantidade,
    int QuantidadeVendida,
    int QuantidadeAbatida,
    int QuantidadeEmStock,
    decimal PrecoUnitarioPago,
    decimal TaxaIvaCompra,
    decimal LucroUnitario,
    string? Localizacao,
    // Por unidade (motor de IVA, SPEC §3).
    decimal CustoSemIva,
    decimal IvaPagoNaCompra,
    decimal AutoliquidacaoUe,
    decimal LucroComIva,
    decimal PrecoVendaSemIva,
    decimal IvaDaVenda,
    decimal PrecoFinalComIva,
    decimal IvaAPagarEstado,
    // Totais da linha.
    decimal TotalPago,
    decimal TotalSemIva,
    /// <summary>Sprint 581: código do produto no fornecedor, artigo da loja a que o lote pertence e se é peça de reparação.</summary>
    string? SkuFornecedor = null,
    Guid? ArtigoId = null,
    string? ArtigoNome = null,
    bool PecaReparacao = false,
    /// <summary>18/11: portes da compra que cabem a uma unidade (repartidos pelo valor). Informativo.</summary>
    decimal PortesUnidade = 0m,
    /// <summary>Sprint 589: as vendas que tiraram unidades deste lote, com o lucro real de cada uma.</summary>
    IReadOnlyList<CompraLinhaVendaDto>? Vendas = null,
    /// <summary>15/12: IMEI do equipamento (compras em regime da margem).</summary>
    string? Imei = null,
    /// <summary>17/12: peças gastas a preparar o equipamento (por unidade, sem IVA).</summary>
    decimal CustoPreparacao = 0m);

/// <summary>Sprint 589: uma venda de um lote — preço cobrado (c/ IVA) e lucro real (depois da peça e do IVA).</summary>
public sealed record CompraLinhaVendaDto(Guid VendaId, int Numero, DateTime Data, int Quantidade, decimal TotalComIva, decimal Lucro,
    string? Fatura, bool Entregue);

public sealed record CompraDocumentoDto(
    Guid Id,
    int Numero,
    Guid FornecedorId,
    string FornecedorNome,
    RegimeIvaFornecedor RegimeIva,
    DateTime Data,
    string? NumeroFatura,
    IReadOnlyList<string> NumerosEncomenda,
    string? MetodoPagamento,
    decimal PortesPagos,
    decimal? PortesIva,
    decimal? TotalDocumento,
    string? Notas,
    bool FaturaEmFalta,
    Guid? SupplierInvoiceImportId,
    int Unidades,
    int UnidadesEmStock,
    decimal TotalLinhasPago,
    decimal TotalCalculado,
    decimal? Diferenca,
    bool TemDiferenca,
    IReadOnlyList<CompraLinhaDto> Linhas,
    /// <summary>30/11: stock anterior ao início de atividade (sem fatura, sem IVA de entrada).</summary>
    bool StockInicial = false,
    /// <summary>15/12: compra a particular em regime da margem (nº da fatura = nº da declaração de venda).</summary>
    bool RegimeMargem = false);

public sealed record CompraLinhaWriteRequest(
    Guid? Id,
    string Descricao,
    int Quantidade,
    decimal PrecoUnitarioPago,
    // Null → taxa do regime do fornecedor (23% nacional, 0% UE).
    decimal? TaxaIvaCompra,
    // Null → 1 € películas/vidros, 5 € resto (FiscalDefaults).
    decimal? LucroUnitario,
    string? Localizacao,
    /// <summary>Sprint 581: código do produto no catálogo do fornecedor (como vem na fatura).</summary>
    string? SkuFornecedor = null,
    /// <summary>Sprint 581: artigo da loja a que o lote fica ligado. Null = automático (SKU/descrição já conhecidos) ou mantém.</summary>
    Guid? ArtigoId = null,
    /// <summary>Sprint 581: peça de reparação (sem artigo). Null = mantém.</summary>
    bool? PecaReparacao = null,
    /// <summary>15/12: IMEI (obrigatório em regime da margem).</summary>
    string? Imei = null,
    /// <summary>17/12: peças gastas a preparar o equipamento (por unidade, sem IVA). Null = mantém.</summary>
    decimal? CustoPreparacao = null);

public sealed record CompraDocumentoWriteRequest(
    Guid FornecedorId,
    DateTime Data,
    string? NumeroFatura,
    IReadOnlyList<string>? NumerosEncomenda,
    string? MetodoPagamento,
    decimal PortesPagos,
    decimal? PortesIva,
    decimal? TotalDocumento,
    string? Notas,
    IReadOnlyList<CompraLinhaWriteRequest> Linhas,
    // true = gravar mesmo havendo um documento com o mesmo nº de fatura/encomenda.
    bool IgnorarDuplicado = false,
    // Sprint 574: com fatura registada, os dados da fatura ficam bloqueados; true = corrigir um erro de
    // leitura (só Admin, fica na auditoria).
    bool CorrigirDadosDaFatura = false,
    // 30/11: stock comprado antes do início de atividade — sem nº de fatura, IVA de compra 0 %, fora do apuramento.
    bool StockInicial = false,
    // 15/12: compra a um particular de bens em segunda mão — regime da margem (DL 199/96).
    bool RegimeMargem = false);

public sealed record CompraDuplicadoDto(Guid Id, DateTime Data, string? NumeroFatura, string? NumerosEncomenda);

/// <summary>Linha de inventário (lote com stock &gt; 0) — SPEC §4.5.</summary>
public sealed record InventarioLinhaDto(
    Guid LinhaId,
    int Numero,
    Guid DocumentoId,
    string Fornecedor,
    DateTime Data,
    string Referencia,
    bool FaturaEmFalta,
    string Descricao,
    string? Localizacao,
    int QuantidadeEmStock,
    decimal PrecoUnitarioPago,
    decimal TotalPago,
    decimal TotalSemIva,
    decimal PrecoFinalComIva,
    // Totais do que está em stock (quantidade × por unidade).
    decimal Lucro,
    decimal IvaAPagarEstado,
    decimal TaxaIvaCompra,
    // Sprint 566: artigo da loja a que o lote pertence.
    Guid? ArtigoId = null,
    string? ArtigoSku = null,
    /// <summary>Sprint 570: preço de venda do artigo (próprio ou da categoria) — o editor de vendas propõe este.</summary>
    decimal? PrecoVendaArtigo = null,
    /// <summary>Sprint 585: texto proposto para a linha da venda/fatura, em português ("Ecrã iPhone 14 Pro Max").</summary>
    string? TextoVenda = null,
    /// <summary>Sprint 671: lucro por unidade (s/ IVA) gravado no lote e se o IVA da compra foi autoliquidado (UE).</summary>
    decimal LucroUnitario = 0m,
    bool AutoliquidacaoUe = false,
    string? ArtigoNome = null,
    /// <summary>18/11: portes da compra que cabem a uma unidade (repartidos pelo valor). Informativo.</summary>
    decimal PortesUnidade = 0m,
    /// <summary>15/12: lote comprado a particular em regime da margem.</summary>
    bool RegimeMargem = false);

/// <summary>
/// Sprint 671: muda só o preço de um lote (lucro por unidade, s/ IVA). Não é dado da fatura — muda sempre.
/// <paramref name="AtualizarArtigo"/>: o artigo ligado passa a vender ao mesmo preço final (loja e balcão).
/// </summary>
public sealed record LotePrecoRequest(decimal LucroUnitario, bool AtualizarArtigo = false);

public sealed record ResumoColunaDto(
    int Unidades,
    decimal ValorCobradoComIva,
    decimal ValorPecasPago,
    decimal IvaDaVenda,
    decimal IvaJaPagoFornecedores,
    decimal IvaAPagarEstado,
    decimal IvaAPagarNacionais,
    decimal IvaAPagarUe,
    decimal Lucro);

public sealed record ResumoFornecedorDto(
    Guid FornecedorId,
    string Nome,
    RegimeIvaFornecedor RegimeIva,
    int Documentos,
    decimal TotalPecas,
    decimal IvaPecas,
    decimal Portes,
    decimal TotalGasto,
    int FaturasEmFalta);

public sealed record ResumoComprasDto(
    decimal TaxaIvaVenda,
    ResumoColunaDto JaVendido,
    ResumoColunaDto EmStock,
    decimal AutoliquidacaoUeDeclarada,
    decimal IvaComprasNacionais,
    decimal IvaPortesNacionais,
    decimal PortesPagos,
    int DocumentosComFaturaEmFalta,
    int DocumentosComDiferenca,
    IReadOnlyList<ResumoFornecedorDto> PorFornecedor);

public sealed record SimuladorRequest(decimal PrecoPago, RegimeIvaFornecedor Regime, decimal Lucro, decimal? PrecoVendaComIva);

public sealed record SimuladorResponse(
    decimal CustoSemIva,
    decimal IvaPagoNaCompra,
    decimal AutoliquidacaoUe,
    decimal PrecoVendaSemIva,
    decimal IvaDaVenda,
    decimal PrecoFinalComIva,
    decimal IvaAPagarEstado,
    decimal LucroQueSobra,
    // Preenchidos quando se simula um preço de venda escolhido.
    decimal? VendaIvaAPagar,
    decimal? VendaLucro);
