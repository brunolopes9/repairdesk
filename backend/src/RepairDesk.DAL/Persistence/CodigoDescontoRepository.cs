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

    public async Task<IReadOnlyDictionary<Guid, int>> UsosAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default, string? excluirPendentesDoEmail = null)
    {
        if (ids.Count == 0) return new Dictionary<Guid, int>();
        var lista = ids.ToList();
        // 18/12: também contam as encomendas por pagar ainda válidas — sem isto, um código de uso único servia em N
        // referências Multibanco abertas ao mesmo tempo (todas passavam no checkout e eram pagas depois).
        var agora = DateTime.UtcNow;
        var mb = agora - ReservaEncomendaLoja.Multibanco; var mbway = agora - ReservaEncomendaLoja.MbWay; var link = agora - ReservaEncomendaLoja.Link;
        return await _db.EncomendasLoja.AsNoTracking()
            .Where(e => e.CodigoDescontoId != null && lista.Contains(e.CodigoDescontoId.Value)
                && (e.PagaEm != null || (e.Estado == RepairDesk.Core.Enums.EncomendaLojaEstado.AguardaPagamento && e.Email != excluirPendentesDoEmail
                    && (e.MetodoPagamento == "mb" ? e.CreatedAt > mb : e.MetodoPagamento == "mbway" ? e.CreatedAt > mbway : e.CreatedAt > link))))
            .GroupBy(e => e.CodigoDescontoId!.Value)
            .Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);
    }

    public async Task AddAsync(CodigoDesconto codigo, CancellationToken ct = default) => await _db.CodigosDesconto.AddAsync(codigo, ct);

    public void Remove(CodigoDesconto codigo) => _db.CodigosDesconto.Remove(codigo);

    public Task SaveAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
}
