using Microsoft.EntityFrameworkCore;
using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Entities;
using RepairDesk.Core.Enums;

namespace RepairDesk.DAL.Persistence;

public class CompraRepository : ICompraRepository
{
    private readonly AppDbContext _db;
    public CompraRepository(AppDbContext db) => _db = db;

    public async Task<(IReadOnlyList<CompraDocumento> Items, int Total)> SearchAsync(CompraFiltro filtro, int page, int pageSize, CancellationToken ct = default)
    {
        var q = _db.ComprasDocumentos.AsNoTracking().Include(d => d.Fornecedor).Include(d => d.Linhas).ThenInclude(l => l.Artigo).AsQueryable();

        if (filtro.FornecedorId is { } fid) q = q.Where(d => d.FornecedorId == fid);
        if (filtro.SoFaturaEmFalta) q = q.Where(d => !d.StockInicial && (d.NumeroFatura == null || d.NumeroFatura == ""));
        if (filtro.DeUtc is { } de) q = q.Where(d => d.Data >= de);
        if (filtro.AteUtc is { } ate) q = q.Where(d => d.Data < ate);
        if (!string.IsNullOrWhiteSpace(filtro.Query))
        {
            // "13" encontra a compra nº 13 ou a que tem o lote nº 13.
            var numero = int.TryParse(filtro.Query.Trim().TrimStart('#'), out var n) ? n : -1;
            if (numero >= 0)
                q = q.Where(d => d.Numero == numero || d.Linhas.Any(l => l.Numero == numero)
                    || (d.NumeroFatura != null && d.NumeroFatura.Contains(filtro.Query.Trim()))
                    || (d.NumerosEncomenda != null && d.NumerosEncomenda.Contains(filtro.Query.Trim())));
            else
                foreach (var variantes in PesquisaTexto.TermosComSinonimos(filtro.Query))
                {
                    // 18/11: com sinónimos PT/EN («magnet» → «Magnetic Car Mount»).
                    q = q.Where(PesquisaTexto.Qualquer<CompraDocumento>(variantes, (d, t) =>
                        PesquisaTexto.Contem(d.NumeroFatura, t) ||
                        PesquisaTexto.Contem(d.NumerosEncomenda, t) ||
                        PesquisaTexto.Contem(d.Fornecedor!.Name, t) ||
                        d.Linhas.Any(l => PesquisaTexto.Contem(l.Descricao, t))));
                }
        }

        var total = await q.CountAsync(ct);
        var desc = filtro.Ordem?.Desc ?? true;
        IOrderedQueryable<CompraDocumento> ordenada = filtro.Ordem?.Campo switch
        {
            "numero" => q.OrdenarPor(d => d.Numero, desc),
            "fornecedor" => q.OrdenarPor(d => d.Fornecedor!.Name, desc).DepoisPor(d => d.Data, true),
            "documento" => q.OrdenarPor(d => d.NumeroFatura ?? d.NumerosEncomenda, desc),
            "unidades" => q.OrdenarPor(d => d.Linhas.Sum(l => l.Quantidade), desc),
            "total" => q.OrdenarPor(d => d.Linhas.Sum(l => l.Quantidade * l.PrecoUnitarioPago) + d.PortesPagos, desc),
            _ => q.OrdenarPor(d => d.Data, desc),
        };
        var items = await ordenada.DepoisPor(d => d.Numero, desc)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .AsSplitQuery()
            .ToListAsync(ct);
        return (items, total);
    }

    public async Task<IReadOnlyList<VendaItem>> VendasDosLotesAsync(IReadOnlyCollection<Guid> loteIds, CancellationToken ct = default)
    {
        if (loteIds.Count == 0) return [];
        // Orçamentos não tiram stock e as canceladas devolvem-no — ficam de fora (espelha VendaService.ConsomeStock).
        return await _db.VendaItems.AsNoTracking().Include(i => i.Venda)
            .Where(i => i.CompraLinhaId != null && loteIds.Contains(i.CompraLinhaId.Value)
                && (i.Venda!.Estado == VendaEstado.EmCurso || i.Venda.Estado == VendaEstado.AEsperaPeca
                    || i.Venda.Estado == VendaEstado.Pronta || i.Venda.Estado == VendaEstado.Entregue))
            .ToListAsync(ct);
    }

    public Task<CompraDocumento?> FindByNumeroAsync(int numero, CancellationToken ct = default)
        => _db.ComprasDocumentos.FirstOrDefaultAsync(d => d.Numero == numero, ct);

    public async Task<CompraDocumento?> FindByIdAsync(Guid id, CancellationToken ct = default)
    {
        var d = await _db.ComprasDocumentos
            .Include(d => d.Fornecedor)
            .Include(d => d.Linhas).ThenInclude(l => l.Artigo)
            .FirstOrDefaultAsync(d => d.Id == id, ct);
        if (d is not null) await PreencherEnvioAsync([d], ct);
        return d;
    }

    /// <summary>22/11: soma portes e unidades de todas as compras do mesmo fornecedor no mesmo dia (o mesmo envio).</summary>
    private async Task PreencherEnvioAsync(IEnumerable<CompraDocumento> docs, CancellationToken ct)
    {
        foreach (var g in docs.GroupBy(d => (d.FornecedorId, d.Data.Date)))
        {
            var dia = g.Key.Date;
            var irmaos = await _db.ComprasDocumentos.AsNoTracking().Include(d => d.Linhas)
                .Where(d => d.FornecedorId == g.Key.FornecedorId && d.Data >= dia && d.Data < dia.AddDays(1)).ToListAsync(ct);
            var portes = irmaos.Sum(d => d.PortesPagos);
            var iva = irmaos.Sum(d => d.PortesIva ?? 0m);
            var unidades = irmaos.Sum(d => d.Linhas.Sum(l => l.Quantidade));
            foreach (var d in g) { d.EnvioPortes = portes; d.EnvioPortesIva = iva; d.EnvioUnidades = unidades; }
        }
    }

    public async Task<IReadOnlyList<CompraDocumento>> FindPossiveisDuplicadosAsync(
        Guid fornecedorId, string? numeroFatura, IReadOnlyCollection<string> encomendas, Guid? excluirId, CancellationToken ct = default)
    {
        var candidatos = await _db.ComprasDocumentos.AsNoTracking()
            .Where(d => d.FornecedorId == fornecedorId && (excluirId == null || d.Id != excluirId))
            .Where(d => (numeroFatura != null && d.NumeroFatura != null && d.NumeroFatura.ToUpper() == numeroFatura.ToUpper()) || d.NumerosEncomenda != null)
            .ToListAsync(ct);

        // A comparação de encomendas é feita em memória: a coluna guarda uma lista separada por vírgulas.
        return candidatos.Where(d =>
                (numeroFatura != null && string.Equals(d.NumeroFatura, numeroFatura, StringComparison.OrdinalIgnoreCase)) ||
                (d.NumerosEncomenda ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Any(e => encomendas.Contains(e, StringComparer.OrdinalIgnoreCase)))
            .ToList();
    }

    public async Task<IReadOnlyList<CompraLinha>> ListLinhasAsync(bool soComStock, CancellationToken ct = default)
    {
        var q = _db.ComprasLinhas.AsNoTracking().Include(l => l.Artigo).Include(l => l.Documento).ThenInclude(d => d!.Fornecedor).AsQueryable();
        if (soComStock) q = q.Where(l => l.Quantidade - l.QuantidadeVendida - l.QuantidadeAbatida > 0);
        return await q.OrderBy(l => l.Documento!.Data).ThenBy(l => l.Numero).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<CompraDocumento>> ListDocumentosAsync(CancellationToken ct = default)
        => await _db.ComprasDocumentos.AsNoTracking().Include(d => d.Fornecedor).ToListAsync(ct);

    public async Task<IReadOnlyList<CompraDocumento>> ListDocumentosPeriodoAsync(DateTime from, DateTime to, CancellationToken ct = default)
        => await _db.ComprasDocumentos.AsNoTracking().Include(d => d.Fornecedor).Include(d => d.Linhas)
            .Where(d => d.Data >= from && d.Data < to).OrderBy(d => d.Data).ThenBy(d => d.Numero).ToListAsync(ct);

    public async Task<IReadOnlyList<CompraDocumento>> FindCandidatosFaturaAsync(
        Guid fornecedorId, string? numero, string? encomenda, DateTime de, DateTime ate, CancellationToken ct = default)
    {
        var num = numero?.Trim().ToUpper();
        var enc = encomenda?.Trim().ToUpper();
        var candidatos = await _db.ComprasDocumentos
            .Include(d => d.Fornecedor)
            .Include(d => d.Linhas)
            .Where(d => d.FornecedorId == fornecedorId && !d.StockInicial)
            .Where(d =>
                (num != null && d.NumeroFatura != null && d.NumeroFatura.ToUpper() == num) ||
                (num != null && d.NumerosEncomenda != null && d.NumerosEncomenda.Contains(num)) ||
                (enc != null && d.NumerosEncomenda != null && d.NumerosEncomenda.Contains(enc)) ||
                ((d.NumeroFatura == null || d.NumeroFatura == "") && d.Data >= de && d.Data <= ate))
            .AsSplitQuery()
            .ToListAsync(ct);

        // A coluna de encomendas é uma lista separada por vírgulas: confirma o nº exato em memória.
        return candidatos.Where(d =>
                (num != null && string.Equals(d.NumeroFatura, num, StringComparison.OrdinalIgnoreCase)) ||
                (d.NumerosEncomenda ?? string.Empty).Split(',').Any(e =>
                    (num != null && string.Equals(e, num, StringComparison.OrdinalIgnoreCase)) ||
                    (enc != null && string.Equals(e, enc, StringComparison.OrdinalIgnoreCase))) ||
                (string.IsNullOrWhiteSpace(d.NumeroFatura) && d.Data >= de && d.Data <= ate))
            .ToList();
    }

    public Task AddAsync(CompraDocumento doc, CancellationToken ct = default) => _db.ComprasDocumentos.AddAsync(doc, ct).AsTask();
    public void Remove(CompraDocumento doc) => _db.ComprasDocumentos.Remove(doc);
    public async Task<IReadOnlyList<CompraLinha>> FindLinhasAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        var linhas = await _db.ComprasLinhas.Include(l => l.Documento).ThenInclude(d => d!.Fornecedor).Include(l => l.Documento).ThenInclude(d => d!.Linhas)
            .Where(l => ids.Contains(l.Id)).ToListAsync(ct);
        await PreencherEnvioAsync(linhas.Select(l => l.Documento!).Where(d => d is not null).Distinct(), ct);
        return linhas;
    }

    public void AddLinha(CompraLinha linha) => _db.ComprasLinhas.Add(linha);
    public void RemoveLinha(CompraLinha linha) => _db.ComprasLinhas.Remove(linha);
    /// <summary>
    /// Grava e atribui o nº visível (por tenant) a documentos e lotes novos. Dois pedidos em
    /// simultâneo podem calcular o mesmo nº: o índice único rejeita um deles e tenta-se outra vez.
    /// </summary>
    public async Task SaveAsync(CancellationToken ct = default)
    {
        const int maxAttempts = 5;
        for (var attempt = 1; ; attempt++)
        {
            var atribuidos = await AtribuirNumerosAsync(ct);
            try
            {
                await _db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateException) when (attempt < maxAttempts && atribuidos.Count > 0)
            {
                foreach (var reset in atribuidos) reset();
            }
        }
    }

    private async Task<List<Action>> AtribuirNumerosAsync(CancellationToken ct)
    {
        var resets = new List<Action>();

        var docs = _db.ChangeTracker.Entries<CompraDocumento>()
            .Where(e => e.State == EntityState.Added && e.Entity.Numero == 0).Select(e => e.Entity).ToList();
        foreach (var grupo in docs.GroupBy(d => d.TenantId))
        {
            var max = await _db.ComprasDocumentos.IgnoreQueryFilters()
                .Where(d => d.TenantId == grupo.Key).Select(d => (int?)d.Numero).MaxAsync(ct) ?? 0;
            foreach (var d in grupo.OrderBy(d => d.Data))
            {
                d.Numero = ++max;
                resets.Add(() => d.Numero = 0);
            }
        }

        var linhas = _db.ChangeTracker.Entries<CompraLinha>()
            .Where(e => e.State == EntityState.Added && e.Entity.Numero == 0).Select(e => e.Entity).ToList();
        foreach (var grupo in linhas.GroupBy(l => l.TenantId))
        {
            var max = await _db.ComprasLinhas.IgnoreQueryFilters()
                .Where(l => l.TenantId == grupo.Key).Select(l => (int?)l.Numero).MaxAsync(ct) ?? 0;
            foreach (var l in grupo.OrderBy(l => l.Documento?.Data ?? DateTime.MaxValue))
            {
                l.Numero = ++max;
                resets.Add(() => l.Numero = 0);
            }
        }
        return resets;
    }
}
