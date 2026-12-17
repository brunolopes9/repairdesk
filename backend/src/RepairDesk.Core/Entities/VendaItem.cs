using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Enums;

namespace RepairDesk.Core.Entities;

public class VendaItem : BaseEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    public Guid VendaId { get; set; }
    public Venda? Venda { get; set; }


    /// <summary>Doc 94 Fase 4: lote de stock de onde saiu (null = serviço / mão de obra).</summary>
    public Guid? CompraLinhaId { get; set; }
    public CompraLinha? CompraLinha { get; set; }
    /// <summary>Snapshot do lote no momento da venda (SPEC §2.4): preço pago por unidade c/ IVA.</summary>
    public decimal? CustoUnitarioPago { get; set; }
    /// <summary>Snapshot do lote: taxa de IVA da compra (fração, 0.23 / 0).</summary>
    public decimal? TaxaIvaCompra { get; set; }
    /// <summary>20/11: parte dos portes da compra por unidade, sem o IVA dedutível — conta no custo e no lucro.</summary>
    public decimal? PortesUnitarioSemIva { get; set; }
    /// <summary>20/11: o mesmo, como foi pago (com IVA) — para mostrar o custo total c/ IVA.</summary>
    public decimal? PortesUnitario { get; set; }
    /// <summary>17/12: peças gastas a preparar o equipamento (snapshot da compra, por unidade, sem IVA) — só no lucro.</summary>
    public decimal? CustoPreparacaoUnitario { get; set; }
    public required string Descricao { get; set; }
    public int Quantidade { get; set; }
    public int PrecoUnitarioCents { get; set; }
    public int DescontoCents { get; set; }
    public decimal IvaRate { get; set; }

    /// <summary>
    /// Sprint 642: parte recebida «por fora» da fatura (tratada à parte com a contabilista). Não vai ao Moloni nem
    /// ao IVA, mas conta no dinheiro recebido e no lucro. Também serve para custos extra sem fatura (preço 0).
    /// </summary>
    public bool PorFora { get; set; }

    /// <summary>Sprint 647: posição da linha na venda (as linhas gravadas juntas têm o mesmo CreatedAt).</summary>
    public int Ordem { get; set; }

    /// <summary>IMEI principal (15 dígitos) quando o artigo é um telemóvel. Validado com Luhn.</summary>
    public string? Imei { get; set; }

    /// <summary>
    /// Sprint 594: peça por encomendar/encomendada (sem lote ainda). O custo estimado fica em
    /// <see cref="CustoUnitarioPago"/> (c/ IVA) para o lucro aparecer; ao ligar o lote do stock volta a null.
    /// </summary>
    public PecaEncomendaEstado? Encomenda { get; set; }
    /// <summary>Onde/quando ("LC Phones, chega dia 6").</summary>
    public string? EncomendaNota { get; set; }
    /// <summary>IMEI secundário para equipamentos dual-SIM.</summary>
    public string? Imei2 { get; set; }

    /// <summary>
    /// Fornecedor B2B do artigo (texto livre — entity Fornecedor será promovida quando volume justificar).
    /// Snapshot no momento da venda. UI sugere autocomplete com fornecedores já usados pelo tenant.
    /// </summary>
    public string? FornecedorNome { get; set; }

    /// <summary>Condição do artigo. Snapshot — Part.CondicaoDefault pode mudar depois.</summary>
    public CondicaoArtigo Condicao { get; set; } = CondicaoArtigo.NaoAplicavel;

    /// <summary>
    /// Data até quando o fornecedor cobre garantia B2B (ex: 60d → DataVenda + 60).
    /// Útil em reparações em garantia: se está dentro, RMA ao fornecedor (€0 a teu cargo);
    /// se está fora, absorves o custo. Ver reference_garantia_imei_nc_pt em memory.
    /// </summary>
    public DateTime? GarantiaFornecedorAteAo { get; set; }

    /// <summary>
    /// Sprint 680: parte desta linha recebida por fora da fatura (total da linha, cêntimos, sem IVA). O preço
    /// unitário passa a ser o FATURADO; o cliente paga <see cref="CobradoCents"/>. Ex.: carregador cobrado a 16,90 €,
    /// faturado a 12 € → PrecoUnitario 1200, PorForaCents 490.
    /// </summary>
    public int PorForaCents { get; set; }

    /// <summary>
    /// 15/12/2026: linha de um lote comprado em regime da margem (snapshot do documento de compra). IVA = margem ×
    /// 23/123; na fatura sai sem IVA com o motivo M13 («Regime da margem de lucro – Bens em segunda mão»).
    /// </summary>
    public bool RegimeMargem { get; set; }

    /// <summary>Valor faturado da linha (o que vai à fatura e ao IVA).</summary>
    public int TotalCents => Math.Max(0, Quantidade * PrecoUnitarioCents - DescontoCents);

    /// <summary>Sprint 680: o que o cliente paga por esta linha (faturado + parte por fora).</summary>
    public int CobradoCents => TotalCents + PorForaCents;
}
