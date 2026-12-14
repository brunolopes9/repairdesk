using RepairDesk.Core.Abstractions;

namespace RepairDesk.Core.Entities;

/// <summary>
/// 14/12/2026: código de desconto da loja online (criado pelo dono no Mender, usado no carrinho do lopestech.pt).
/// O desconto aplica-se só aos produtos (os portes ficam iguais) e reparte-se pelas linhas — vai para a venda e
/// para a fatura do Moloni como desconto de cada linha. Os usos contam-se pelas encomendas PAGAS que o usaram:
/// um pagamento falhado ou abandonado não gasta o código.
/// </summary>
public class CodigoDesconto : BaseEntity, ITenantEntity
{
    public Guid TenantId { get; set; }
    /// <summary>Guardado em maiúsculas, sem espaços (ex.: «MARIA8»). Único por empresa.</summary>
    public required string Codigo { get; set; }
    public bool Percentagem { get; set; }
    /// <summary>Percentagem (1–90) quando <see cref="Percentagem"/>; senão cêntimos de desconto.</summary>
    public long Valor { get; set; }
    /// <summary>Null = sem limite; 1 = uso único.</summary>
    public int? UtilizacoesMax { get; set; }
    /// <summary>Último dia em que vale (inclusive, hora de Lisboa). Null = sem validade.</summary>
    public DateOnly? ValidoAte { get; set; }
    /// <summary>Valor mínimo dos produtos (cêntimos) para o código valer. Null = sem mínimo.</summary>
    public long? MinimoCents { get; set; }
    public bool Ativo { get; set; } = true;
    /// <summary>Nota interna (ex.: «Cliente do iPhone 13»). Nunca aparece ao cliente.</summary>
    public string? Nota { get; set; }
}
