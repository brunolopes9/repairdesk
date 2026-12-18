using RepairDesk.Core.Entities;

namespace RepairDesk.Core.Abstractions;

/// <summary>14/12/2026: códigos de desconto da loja online.</summary>
public interface ICodigoDescontoRepository
{
    Task<CodigoDesconto?> FindAsync(Guid id, CancellationToken ct = default);
    /// <summary>Código já normalizado (maiúsculas, sem espaços).</summary>
    Task<CodigoDesconto?> FindByCodigoAsync(string codigo, CancellationToken ct = default);
    Task<IReadOnlyList<CodigoDesconto>> ListAsync(CancellationToken ct = default);
    /// <summary>Usos por código = encomendas PAGAS que o usaram (as canceladas depois de pagas também contam).</summary>
    Task<IReadOnlyDictionary<Guid, int>> UsosAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default, string? excluirPendentesDoEmail = null);
    Task AddAsync(CodigoDesconto codigo, CancellationToken ct = default);
    void Remove(CodigoDesconto codigo);
    Task SaveAsync(CancellationToken ct = default);
}
