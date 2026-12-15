using RepairDesk.Core.Abstractions;

namespace RepairDesk.Core.Entities;

/// <summary>
/// Documento de compra a um fornecedor — uma fatura (ou, enquanto a fatura não chega, a encomenda).
/// Cada <see cref="CompraLinha"/> é um lote de stock com o seu custo e IVA de compra.
/// SPEC compras §2.2. Valores monetários em euros com 4 casas decimais (arredonda-se só na apresentação).
/// </summary>
public class CompraDocumento : BaseEntity, ITenantEntity
{
    public Guid TenantId { get; set; }

    /// <summary>Nº sequencial por tenant, visível na UI ("Compra 13"). Atribuído ao gravar; nunca reutilizado.</summary>
    public int Numero { get; set; }

    public Guid FornecedorId { get; set; }
    public Fornecedor? Fornecedor { get; set; }

    /// <summary>Data da fatura (ou da encomenda, se ainda não há fatura).</summary>
    public DateTime Data { get; set; }

    /// <summary>
    /// 22/11 (Bruno): faturas do mesmo fornecedor no mesmo dia vieram no mesmo envio — os portes de todas dividem-se
    /// pelas unidades de todas (ex.: Tudo4Mobile, 2 faturas, portes só numa). Preenchido pelo repositório; não é gravado.
    /// </summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped] public decimal? EnvioPortes { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped] public decimal? EnvioPortesIva { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped] public int? EnvioUnidades { get; set; }

    /// <summary>Nº da fatura do fornecedor. Null = fatura em falta (só há encomenda/resumo).</summary>
    public string? NumeroFatura { get; set; }

    /// <summary>
    /// Nº(s) de encomenda no site do fornecedor, normalizados e separados por vírgula
    /// (uma fatura pode juntar várias encomendas — ex.: "165048,165227").
    /// </summary>
    public string? NumerosEncomenda { get; set; }

    public string? MetodoPagamento { get; set; }

    /// <summary>Portes pagos (valor bruto, como saiu da conta).</summary>
    public decimal PortesPagos { get; set; }

    /// <summary>IVA incluído nos portes que é dedutível (nacional). UE = 0. Null = desconhecido.</summary>
    public decimal? PortesIva { get; set; }

    /// <summary>Total impresso no documento — serve para reconciliar com a soma das linhas + portes.</summary>
    public decimal? TotalDocumento { get; set; }

    public string? Notas { get; set; }

    /// <summary>Importação (PDF lido pela IA / email) que originou este documento, se existir.</summary>
    public Guid? SupplierInvoiceImportId { get; set; }

    public List<CompraLinha> Linhas { get; set; } = new();

    /// <summary>
    /// 30/11 (Bruno): stock comprado ANTES do início de atividade — não há fatura em nome da empresa nem IVA de
    /// entrada a deduzir. As linhas ficam com IVA de compra 0 % (a venda entrega o IVA todo), não conta como
    /// «compra sem fatura» nem entra no apuramento (IVA/IRS) — só serve para ter o stock e o custo para o lucro.
    /// </summary>
    public bool StockInicial { get; set; }

    /// <summary>
    /// 15/12/2026 (Bruno): compra a um PARTICULAR de bens em segunda mão (telemóveis usados) — regime da margem
    /// (DL 199/96). Sem IVA de compra; o <see cref="NumeroFatura"/> é o nº da declaração de venda assinada pelo
    /// particular (prova da compra, IV 29562). As vendas destes lotes pagam IVA só sobre a margem.
    /// </summary>
    public bool RegimeMargem { get; set; }

    public bool FaturaEmFalta => !StockInicial && string.IsNullOrWhiteSpace(NumeroFatura);

    /// <summary>Autoliquidação UE só para compras reais a fornecedores intracomunitários (o stock inicial não tem IVA nenhum).</summary>
    public bool Autoliquidacao => !StockInicial && Fornecedor?.RegimeIva == Enums.RegimeIvaFornecedor.UeAutoliquidacao;
}
