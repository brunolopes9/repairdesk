using Microsoft.EntityFrameworkCore;
using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Entities;

namespace RepairDesk.DAL.Persistence;

public class CodigoDescontoRepository : ICodigoDescontoRepository
{
    private readonly AppDbContext _db;
    public CodigoDescontoRepository(AppDbContext db) => _db = db;

    public Task<CodigoDesconto?> FindAsync(Guid id, CancellationToken ct = default)
        => _db.CodigosDesconto.FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<CodigoDesconto?> FindByCodigoAsync(string codigo, CancellationToken ct = default)
        => _db.CodigosDesconto.FirstOrDefaultAsync(c => c.Codigo == codigo, ct);

    public async Task<IReadOnlyList<CodigoDesconto>> ListAsync(CancellationToken ct = default)
        => await _db.CodigosDesconto.AsNoTracking().OrderByDescending(c => c.CreatedAt).Take(1000).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, int>> UsosAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0) return new Dictionary<Guid, int>();
        var lista = ids.ToList();
        return await _db.EncomendasLoja.AsNoTracking()
            .Where(e => e.CodigoDescontoId != null && lista.Contains(e.CodigoDescontoId.Value) && e.PagaEm != null)
            .GroupBy(e => e.CodigoDescontoId!.Value)
            .Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);
    }

    public async Task AddAsync(CodigoDesconto codigo, CancellationToken ct = default) => await _db.CodigosDesconto.AddAsync(codigo, ct);

    public void Remove(CodigoDesconto codigo) => _db.CodigosDesconto.Remove(codigo);

    public Task SaveAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
}
