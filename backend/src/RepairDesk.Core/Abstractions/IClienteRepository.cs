using RepairDesk.Core.Entities;

namespace RepairDesk.Core.Abstractions;

public sealed record ClienteEquipamentoRow(
    string Nome,
    string? Imei,
    DateTime PrimeiroRegistoEm,
    DateTime UltimoRegistoEm,
    int ReparacoesCount,
    int VendasCount,
    Guid? UltimaReparacaoId,
    int? UltimaReparacaoNumero,
    Guid? UltimaVendaId,
    int? UltimaVendaNumero);

public interface IClienteRepository
{
    Task<Cliente?> FindByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<ClienteEquipamentoRow>> ListEquipamentosAsync(Guid clienteId, int take, CancellationToken ct = default);
    Task<bool> NifExistsAsync(string nif, Guid? exceptId = null, CancellationToken ct = default);
    Task<Cliente?> FindByNifAsync(string nif, CancellationToken ct = default);
    /// <summary>Sprint 568: cliente ligado a este cliente do Moloni ON.</summary>
    Task<Cliente?> FindByMoloniCustomerIdAsync(int moloniCustomerId, CancellationToken ct = default);
    Task<Cliente?> FindByTelefoneAsync(string telefoneNormalizado, CancellationToken ct = default);
    /// <summary>22/12: cliente com este email (sem distinguir maiúsculas) — clientes das encomendas da loja.</summary>
    Task<Cliente?> FindByEmailAsync(string email, CancellationToken ct = default);
    Task<(IReadOnlyList<Cliente> Items, int Total)> SearchAsync(string? query, int page, int pageSize, Guid? tagId = null, CancellationToken ct = default, Ordenacao? ordem = null);
    Task<bool> AnyAsync(CancellationToken ct = default);
    Task<IReadOnlyList<Cliente>> ExportAllAsync(CancellationToken ct = default);
    Task AddAsync(Cliente cliente, CancellationToken ct = default);
    void Remove(Cliente cliente);
    Task SaveAsync(CancellationToken ct = default);
}
