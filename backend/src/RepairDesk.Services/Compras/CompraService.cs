using RepairDesk.Services.Clientes;
using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Entities;
using RepairDesk.Core.Enums;
using RepairDesk.Core.Exceptions;
using RepairDesk.Services.Fiscal;

namespace RepairDesk.Services.Compras;

public interface ICompraService
{
    Task<PagedResult<CompraDocumentoDto>> SearchAsync(CompraFiltro filtro, int page, int pageSize, CancellationToken ct = default);
    Task<CompraDocumentoDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<CompraDocumentoDto> CreateAsync(CompraDocumentoWriteRequest req, CancellationToken ct = default);
    /// <summary>Aprova uma fatura lida por IA (upload/email) como compra: cria o documento e fecha a importação.</summary>
    Task<CompraDocumentoDto> CreateFromImportAsync(Guid importId, CompraDocumentoWriteRequest req, CancellationToken ct = default);
    Task<CompraDocumentoDto> UpdateAsync(Guid id, CompraDocumentoWriteRequest req, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<InventarioLinhaDto>> InventarioAsync(CancellationToken ct = default, bool incluirSemStock = false);
    /// <summary>Sprint 671: muda o lucro de um lote (e, se pedido, o preço do artigo ligado).</summary>
    Task<InventarioLinhaDto> AlterarPrecoLoteAsync(Guid documentoId, Guid linhaId, LotePrecoRequest req, CancellationToken ct = default);
    Task<ResumoComprasDto> ResumoAsync(CancellationToken ct = default);
    SimuladorResponse Simular(SimuladorRequest req);
}

/// <summary>
/// Compras a fornecedores = stock por lote (Doc 94 Fase 3, SPEC compras §2–§5).
/// O que se guarda é só o introduzido; tudo o resto vem do <see cref="IvaEngine"/>.
/// </summary>
public class CompraService : ICompraService
{
    private const int MaxLinhas = 500;

    private readonly ICompraRepository _repo;
    private readonly IFornecedorRepository _fornecedores;
    private readonly ISupplierInvoiceImportRepository _imports;
    private readonly ITenantContext _tenant;
    private readonly IAuditLogger _audit;

    private readonly IArtigoRepository? _artigos;

    public CompraService(ICompraRepository repo, IFornecedorRepository fornecedores, ISupplierInvoiceImportRepository imports,
        ITenantContext tenant, IAuditLogger audit, IArtigoRepository? artigos = null)
    {
        _repo = repo;
        _fornecedores = fornecedores;
        _imports = imports;
        _tenant = tenant;
        _audit = audit;
        _artigos = artigos;
    }

    private static decimal TaxaVenda => FiscalDefaults.TaxaIvaNormal;

    public async Task<PagedResult<CompraDocumentoDto>> SearchAsync(CompraFiltro filtro, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var (items, total) = await _repo.SearchAsync(filtro, page, pageSize, ct);
        return new PagedResult<CompraDocumentoDto>(items.Select(ToDto).ToList(), page, pageSize, total);
    }

    public async Task<CompraDocumentoDto> GetAsync(Guid id, CancellationToken ct = default)
        => await ComVendasAsync(ToDto(await _repo.FindByIdAsync(id, ct) ?? throw new NotFoundException("CompraDocumento", id)), ct);

    /// <summary>Sprint 589: junta a cada linha as vendas que a tiraram do stock, com o lucro que deram de facto.</summary>
    private async Task<CompraDocumentoDto> ComVendasAsync(CompraDocumentoDto dto, CancellationToken ct)
    {
        var itens = await _repo.VendasDosLotesAsync(dto.Linhas.Select(l => l.Id).ToList(), ct);
        if (itens.Count == 0) return dto;
        var porLote = itens.GroupBy(i => i.CompraLinhaId!.Value).ToDictionary(g => g.Key, g => (IReadOnlyList<CompraLinhaVendaDto>)g
            .OrderBy(i => i.Venda!.Data)
            .Select(i => new CompraLinhaVendaDto(i.VendaId, i.Venda!.Numero, i.Venda.Data, i.Quantidade, i.CobradoCents / 100m,
                IvaEngine.Euros(Vendas.VendaService.Calcular(i, i.Venda.ForaApuramento).Lucro), i.Venda.InvoiceNumber, i.Venda.Estado == VendaEstado.Entregue))
            .ToList());
        return dto with { Linhas = dto.Linhas.Select(l => porLote.TryGetValue(l.Id, out var v) ? l with { Vendas = v } : l).ToList() };
    }

    public Task<CompraDocumentoDto> CreateAsync(CompraDocumentoWriteRequest req, CancellationToken ct = default)
        => CreateInternalAsync(req, null, ct);

    public async Task<CompraDocumentoDto> CreateFromImportAsync(Guid importId, CompraDocumentoWriteRequest req, CancellationToken ct = default)
    {
        var import = await _imports.FindByIdAsync(importId, ct) ?? throw new NotFoundException("SupplierInvoiceImport", importId);
        if (import.TenantId != _tenant.TenantId) throw new NotFoundException("SupplierInvoiceImport", importId);
        if (import.Status is SupplierInvoiceImportStatus.Approved or SupplierInvoiceImportStatus.Rejected)
            throw new ConflictException("importacao_fechada", "Esta fatura já foi aprovada ou rejeitada.");
        return await CreateInternalAsync(req, import, ct);
    }

    private async Task<CompraDocumentoDto> CreateInternalAsync(CompraDocumentoWriteRequest req, SupplierInvoiceImport? import, CancellationToken ct)
    {
        if (_tenant.TenantId is not { } tenantId)
            throw new ValidationException("no_tenant_context", "Sem contexto de tenant.");

        var fornecedor = await RequireFornecedorAsync(req.FornecedorId, ct);
        req = Normalizar(req);
        var (numeroFatura, encomendas) = Validate(req);
        await EnsureNotDuplicateAsync(req, fornecedor.Id, numeroFatura, encomendas, null, ct);

        var doc = new CompraDocumento { TenantId = tenantId, FornecedorId = fornecedor.Id, Fornecedor = fornecedor };
        ApplyHeader(doc, req, numeroFatura, encomendas);
        foreach (var l in req.Linhas)
            doc.Linhas.Add(NewLinha(tenantId, l, fornecedor));
        await LigarArtigosAsync(doc.Linhas.Zip(req.Linhas).ToList(), fornecedor, ct);

        if (import is not null)
        {
            // Mesmo DbContext (scoped): documento + fecho da importação gravam na mesma transação.
            doc.SupplierInvoiceImportId = import.Id;
            import.Status = SupplierInvoiceImportStatus.Approved;
            import.ProcessedAt = DateTime.UtcNow;
            import.FornecedorId ??= fornecedor.Id;
            // Sprint 649: fornecedor ainda sem tipo definido → as faturas dele passam a vir marcadas como compra.
            if (fornecedor.DefaultImportAction == DefaultImportAction.Auto) fornecedor.DefaultImportAction = DefaultImportAction.Stock;
        }

        await _repo.AddAsync(doc, ct);
        await _repo.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Create, nameof(CompraDocumento), doc.Id,
            new { fornecedor = fornecedor.Name, doc.NumeroFatura, linhas = doc.Linhas.Count, importId = import?.Id }, ct: ct);
        return ToDto(doc);
    }

    public async Task<CompraDocumentoDto> UpdateAsync(Guid id, CompraDocumentoWriteRequest req, CancellationToken ct = default)
    {
        var doc = await _repo.FindByIdAsync(id, ct) ?? throw new NotFoundException("CompraDocumento", id);
        var fornecedor = doc.FornecedorId == req.FornecedorId ? doc.Fornecedor! : await RequireFornecedorAsync(req.FornecedorId, ct);
        req = Normalizar(req);
        var (numeroFatura, encomendas) = Validate(req);
        var faturada = !doc.FaturaEmFalta && !doc.StockInicial;
        if (faturada && !req.CorrigirDadosDaFatura && MudaDadosDaFatura(doc, req, fornecedor, numeroFatura, encomendas) is { } campo)
            throw new ConflictException("fatura_bloqueada",
                $"Esta compra tem a fatura {doc.NumeroFatura} registada — {campo} vem da fatura e não se altera. " +
                "Podes mudar o lucro, a localização, o pagamento e as notas.");
        await EnsureNotDuplicateAsync(req, fornecedor.Id, numeroFatura, encomendas, doc.Id, ct);

        doc.FornecedorId = fornecedor.Id;
        doc.Fornecedor = fornecedor;
        ApplyHeader(doc, req, numeroFatura, encomendas);

        // Linhas: com Id = atualiza; sem Id = nova; ausentes = removidas (só se ainda não venderam nada).
        var ligar = new List<(CompraLinha Linha, CompraLinhaWriteRequest Pedido)>();
        var pedidas = req.Linhas.Where(l => l.Id is not null).Select(l => l.Id!.Value).ToHashSet();
        foreach (var existente in doc.Linhas.Where(l => !pedidas.Contains(l.Id)).ToList())
        {
            if (existente.QuantidadeVendida > 0 || existente.QuantidadeAbatida > 0)
                throw new ConflictException("linha_com_movimentos",
                    $"\"{existente.Descricao}\" já tem unidades vendidas ou abatidas — não pode ser removida.");
            doc.Linhas.Remove(existente);
            _repo.RemoveLinha(existente);
        }
        foreach (var l in req.Linhas)
        {
            if (l.Id is null)
            {
                var nova = NewLinha(doc.TenantId, l, fornecedor);
                nova.CompraDocumentoId = doc.Id;
                _repo.AddLinha(nova); // o fixup do EF junta-a a doc.Linhas
                ligar.Add((nova, l));
                continue;
            }
            var linha = doc.Linhas.FirstOrDefault(x => x.Id == l.Id)
                ?? throw new ValidationException("linha_inexistente", "Linha não pertence a este documento.");
            if (l.Quantidade < linha.QuantidadeVendida + linha.QuantidadeAbatida)
                throw new ConflictException("quantidade_abaixo_vendido",
                    $"\"{linha.Descricao}\": já saíram {linha.QuantidadeVendida + linha.QuantidadeAbatida} unidades.");
            linha.Descricao = l.Descricao.Trim();
            linha.Quantidade = l.Quantidade;
            linha.PrecoUnitarioPago = l.PrecoUnitarioPago;
            linha.TaxaIvaCompra = l.TaxaIvaCompra ?? fornecedor.TaxaIvaCompraPorDefeito(TaxaVenda);
            linha.LucroUnitario = l.LucroUnitario ?? FiscalDefaults.LucroPorDefeito(l.Descricao);
            linha.Localizacao = Clean(l.Localizacao, 100);
            linha.SkuFornecedor = CleanSku(l.SkuFornecedor) ?? linha.SkuFornecedor;
            if (l.PecaReparacao is { } peca) linha.PecaReparacao = peca;
            linha.Imei = l.Imei;
            if (l.CustoPreparacao is { } prep) linha.CustoPreparacao = Math.Round(Math.Max(0m, prep), 2);
            ligar.Add((linha, l));
        }
        await LigarArtigosAsync(ligar, fornecedor, ct);

        await _repo.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(CompraDocumento), doc.Id,
            new { fornecedor = fornecedor.Name, doc.NumeroFatura, linhas = doc.Linhas.Count,
                operation = faturada && req.CorrigirDadosDaFatura ? "corrigir_dados_fatura" : "update" }, ct: ct);
        return await ComVendasAsync(ToDto(doc), ct);
    }

    /// <summary>
    /// Sprint 574: o que vem da fatura do fornecedor (fornecedor, data, nºs, portes, total e as linhas: descrição,
    /// quantidade, preço pago, IVA) não muda depois de registada. Devolve o primeiro campo alterado, ou null.
    /// </summary>
    private static string? MudaDadosDaFatura(CompraDocumento doc, CompraDocumentoWriteRequest req, Fornecedor fornecedor,
        string? numeroFatura, IReadOnlyList<string> encomendas)
    {
        if (doc.FornecedorId != fornecedor.Id) return "o fornecedor";
        if (doc.Data.Date != req.Data.Date) return "a data";
        if (!string.Equals(doc.NumeroFatura, numeroFatura, StringComparison.Ordinal)) return "o nº da fatura";
        // Sprint 662: o valor gravado passa pela mesma normalização que o pedido — compras antigas guardaram
        // «MWPT, 11404» (prefixo sem dígitos e espaço) e qualquer gravação dava «o nº da encomenda não se altera».
        var antes = NormalizarEncomendas([doc.NumerosEncomenda ?? string.Empty]);
        if (!antes.OrderBy(x => x).SequenceEqual(encomendas.OrderBy(x => x))) return "o nº da encomenda";
        if (doc.PortesPagos != req.PortesPagos || doc.PortesIva != req.PortesIva) return "os portes";
        if (doc.TotalDocumento != req.TotalDocumento) return "o total do documento";
        if (req.Linhas.Any(l => l.Id is null) || doc.Linhas.Count != req.Linhas.Count) return "a lista de linhas";
        foreach (var l in req.Linhas)
        {
            var linha = doc.Linhas.FirstOrDefault(x => x.Id == l.Id);
            if (linha is null) return "a lista de linhas";
            var taxa = l.TaxaIvaCompra ?? fornecedor.TaxaIvaCompraPorDefeito(TaxaVenda);
            if (linha.Descricao.Trim() != l.Descricao.Trim() || linha.Quantidade != l.Quantidade
                || linha.PrecoUnitarioPago != l.PrecoUnitarioPago || linha.TaxaIvaCompra != taxa)
                return $"a linha \"{linha.Descricao}\"";
        }
        return null;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var doc = await _repo.FindByIdAsync(id, ct) ?? throw new NotFoundException("CompraDocumento", id);
        if (doc.Linhas.Any(l => l.QuantidadeVendida > 0 || l.QuantidadeAbatida > 0))
            throw new ConflictException("documento_com_movimentos", "Há unidades deste documento já vendidas — não pode ser apagado.");
        // Sprint 579: a fatura de onde a compra veio volta às faturas por tratar — pode ser lançada como
        // despesa ou noutra compra. Antes ficava "aprovada" sem nada ligado (e ia para o export como compra).
        if (doc.SupplierInvoiceImportId is { } importId
            && await _imports.FindByIdAsync(importId, ct) is { Status: SupplierInvoiceImportStatus.Approved, DespesaId: null } import)
        {
            import.Status = SupplierInvoiceImportStatus.Pending;
            import.ProcessedAt = null;
        }
        _repo.Remove(doc);
        await _repo.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Delete, nameof(CompraDocumento), id, new { doc.NumeroFatura }, ct: ct);
    }

    public async Task<IReadOnlyList<InventarioLinhaDto>> InventarioAsync(CancellationToken ct = default, bool incluirSemStock = false)
    {
        // 18/11 (Bruno): a pesquisa no Stock tem de encontrar também o que acabou (aparece com stock 0).
        var todas = await _repo.ListLinhasAsync(soComStock: false, ct);
        var linhas = incluirSemStock ? todas : todas.Where(l => l.QuantidadeEmStock > 0).ToList();
        // 18/11 (Bruno): portes da compra repartidos pelas unidades (pelo valor) — para os ver ao vender.
        var unidadesPorDoc = todas.GroupBy(l => l.CompraDocumentoId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantidade));
        // 22/11: o mesmo envio (fornecedor + dia) divide os portes de todas as faturas pelas unidades de todas.
        var envioPorDoc = new Dictionary<Guid, (decimal Portes, decimal Iva, int Unidades)>();
        foreach (var envio in todas.Select(l => l.Documento!).DistinctBy(d => d.Id).GroupBy(d => (d.FornecedorId, d.Data.Date)))
        {
            var e = (envio.Sum(d => d.PortesPagos), envio.Sum(d => d.PortesIva ?? 0m), envio.Sum(d => unidadesPorDoc.GetValueOrDefault(d.Id)));
            foreach (var d in envio) envioPorDoc[d.Id] = e;
        }
        // AsNoTracking: cada linha pode ter a sua instância do documento — preenche todas.
        foreach (var l in todas)
            if (l.Documento is { } d && envioPorDoc.TryGetValue(d.Id, out var e)) { d.EnvioPortes = e.Portes; d.EnvioPortesIva = e.Iva; d.EnvioUnidades = e.Unidades; }
        // Sprint 570: lotes de um artigo vendem ao preço do artigo (próprio ou da categoria, ex.: películas a 15 €).
        var precosCategoria = _artigos is null ? new Dictionary<string, int>()
            : (await _artigos.ListCategoriasAsync(ct)).Where(c => c.PrecoVendaCents is not null)
                .GroupBy(c => c.Nome.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First().PrecoVendaCents!.Value);
        int? PrecoArtigo(CompraLinha l) => l.Artigo is not { } a ? null
            : a.PrecoVendaCents ?? (a.Categoria is { } c && precosCategoria.TryGetValue(c.Trim().ToLowerInvariant(), out var p) ? p : null);
        return linhas.Select(l =>
        {
            var u = Calc(l);
            var q = l.QuantidadeEmStock;
            var doc = l.Documento!;
            return new InventarioLinhaDto(
                l.Id, l.Numero, doc.Id, doc.Fornecedor?.Name ?? "—", doc.Data, Referencia(doc), doc.FaturaEmFalta,
                l.Descricao, l.Localizacao, q, l.PrecoUnitarioPago,
                q * l.PrecoUnitarioPago, q * u.CustoSemIva, u.PrecoFinalComIva, q * u.LucroQueSobra, q * u.IvaAPagarEstado, l.TaxaIvaCompra, l.ArtigoId, l.Artigo?.Sku, PrecoArtigo(l) is { } pa ? pa / 100m : null, TextoVenda(l),
                l.LucroUnitario, doc.Autoliquidacao, l.Artigo?.Nome,
                PortesDoDocumento(doc, unidadesPorDoc.GetValueOrDefault(doc.Id)), doc.RegimeMargem);
        }).ToList();
    }

    public async Task<InventarioLinhaDto> AlterarPrecoLoteAsync(Guid documentoId, Guid linhaId, LotePrecoRequest req, CancellationToken ct = default)
    {
        if (req.LucroUnitario < 0)
            throw new ValidationException("lucro_invalido", "O preço não pode ficar abaixo do custo (lucro negativo).");
        if (req.LucroUnitario > 100_000)
            throw new ValidationException("lucro_invalido", "Lucro demasiado alto.");
        var doc = await _repo.FindByIdAsync(documentoId, ct) ?? throw new NotFoundException("CompraDocumento", documentoId);
        var linha = doc.Linhas.FirstOrDefault(x => x.Id == linhaId) ?? throw new NotFoundException("CompraLinha", linhaId);
        var antes = linha.LucroUnitario;
        linha.LucroUnitario = Math.Round(req.LucroUnitario, 4, MidpointRounding.AwayFromZero);
        int? precoArtigoAntes = null;
        if (req.AtualizarArtigo && linha.Artigo is { } artigo)
        {
            precoArtigoAntes = artigo.PrecoVendaCents;
            artigo.PrecoVendaCents = (int)Math.Round(Calc(linha).PrecoFinalComIva * 100m, MidpointRounding.AwayFromZero);
        }
        await _repo.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(CompraLinha), linha.Id,
            new { operation = "preco_lote", lote = linha.Numero, lucroAntes = antes, lucro = linha.LucroUnitario,
                  artigo = req.AtualizarArtigo ? linha.Artigo?.Sku : null, precoArtigoAntes, precoArtigo = linha.Artigo?.PrecoVendaCents }, ct: ct);
        return (await InventarioAsync(ct)).FirstOrDefault(x => x.LinhaId == linhaId)
            ?? throw new NotFoundException("CompraLinha", linhaId);
    }

    public async Task<ResumoComprasDto> ResumoAsync(CancellationToken ct = default)
    {
        var linhas = await _repo.ListLinhasAsync(soComStock: false, ct);
        var documentos = await _repo.ListDocumentosAsync(ct);

        var entradas = linhas.Select(ToResumoLinha).ToList();
        var posicao = ResumoIva.Posicao(entradas,
            documentos.Select(d => new ResumoIva.Documento(d.PortesPagos,
                (d.Fornecedor?.RegimeIva ?? RegimeIvaFornecedor.Nacional) == RegimeIvaFornecedor.Nacional ? IvaEngine.PortesIvaNacional(d.PortesPagos, d.PortesIva) : d.PortesIva)),
            ivaLiquidadoVendas: 0m, ivaDespesasDedutiveis: 0m, TaxaVenda);

        var linhasPorDoc = linhas.GroupBy(l => l.CompraDocumentoId).ToDictionary(g => g.Key, g => g.ToList());
        var comDiferenca = documentos.Count(d =>
            IvaEngine.Reconciliar(linhasPorDoc.GetValueOrDefault(d.Id)?.Sum(l => l.Quantidade * l.PrecoUnitarioPago) ?? 0m,
                d.PortesPagos, d.TotalDocumento).TemDiferenca);

        var porFornecedor = documentos
            .GroupBy(d => d.FornecedorId)
            .Select(g =>
            {
                var ls = g.SelectMany(d => linhasPorDoc.GetValueOrDefault(d.Id) ?? []).ToList();
                var totalPecas = ls.Sum(l => l.Quantidade * l.PrecoUnitarioPago);
                var ivaPecas = ls.Sum(l => l.Quantidade * Calc(l).IvaPagoNaCompra);
                var portes = g.Sum(d => d.PortesPagos);
                var f = g.First().Fornecedor;
                return new ResumoFornecedorDto(g.Key, f?.Name ?? "—", f?.RegimeIva ?? RegimeIvaFornecedor.Nacional,
                    g.Count(), totalPecas, ivaPecas, portes, totalPecas + portes, g.Count(d => d.FaturaEmFalta));
            })
            .OrderByDescending(x => x.TotalGasto)
            .ToList();

        return new ResumoComprasDto(
            TaxaVenda,
            ToColuna(ResumoIva.JaVendido(entradas, TaxaVenda)),
            ToColuna(ResumoIva.EmStock(entradas, TaxaVenda)),
            posicao.AutoliquidacaoUe,
            posicao.IvaComprasNacionais,
            posicao.IvaPortesNacionais,
            documentos.Sum(d => d.PortesPagos),
            documentos.Count(d => d.FaturaEmFalta),
            comDiferenca,
            porFornecedor);
    }

    public SimuladorResponse Simular(SimuladorRequest req)
    {
        if (req.PrecoPago < 0 || req.Lucro < 0)
            throw new ValidationException("valores_invalidos", "Preço e lucro não podem ser negativos.");
        var taxaCompra = req.Regime == RegimeIvaFornecedor.Nacional ? TaxaVenda : 0m;
        var u = IvaEngine.Unidade(req.PrecoPago, taxaCompra, req.Lucro, TaxaVenda, req.Regime == RegimeIvaFornecedor.UeAutoliquidacao);
        CalculoVenda? venda = req.PrecoVendaComIva is { } p and >= 0
            ? IvaEngine.VendaAPreco(1, p, req.PrecoPago, taxaCompra, TaxaVenda)
            : null;
        return new SimuladorResponse(u.CustoSemIva, u.IvaPagoNaCompra, u.AutoliquidacaoUe, u.PrecoVendaSemIva,
            u.IvaDaVenda, u.PrecoFinalComIva, u.IvaAPagarEstado, u.LucroQueSobra, venda?.IvaAPagarEstado, venda?.Lucro);
    }

    // ---------- helpers ----------

    private async Task<Fornecedor> RequireFornecedorAsync(Guid id, CancellationToken ct)
        => await _fornecedores.FindByIdAsync(id, ct)
           ?? throw new ValidationException("fornecedor_inexistente", "Escolhe um fornecedor válido.");

    /// <summary>30/11: no stock inicial não há fatura nem IVA de entrada — qualquer valor que venha é ignorado.</summary>
    private static CompraDocumentoWriteRequest Normalizar(CompraDocumentoWriteRequest req)
    {
        if (req.StockInicial && req.RegimeMargem)
            throw new ValidationException("margem_stock_inicial", "Escolhe «Stock anterior à atividade» OU «Compra a particular (regime da margem)», não os dois.");
        if (req.RegimeMargem)
        {
            // 15/12: o particular não cobra IVA — nada a deduzir; o IMEI identifica cada bem (prova da compra).
            var linhas = req.Linhas?.Select(l => l with { TaxaIvaCompra = 0m, Imei = NormalizarImei(l.Imei) }).ToList() ?? [];
            if (linhas.Any(l => l.Quantidade != 1))
                throw new ValidationException("margem_uma_unidade", "Em regime da margem cada telemóvel é uma linha (quantidade 1) com o seu IMEI.");
            return req with { PortesIva = 0m, Linhas = linhas };
        }
        return !req.StockInicial ? req : req with
        {
            NumeroFatura = null,
            PortesIva = 0m,
            Linhas = req.Linhas?.Select(l => l with { TaxaIvaCompra = 0m }).ToList() ?? [],
        };
    }

    private static string? NormalizarImei(string? imei)
    {
        if (string.IsNullOrWhiteSpace(imei)) return null;
        var n = RepairDesk.Common.Helpers.ImeiValidator.Normalize(imei);
        if (string.IsNullOrEmpty(n) || !RepairDesk.Common.Helpers.ImeiValidator.IsValid(n))
            throw new ValidationException("imei_invalido", $"IMEI inválido: {imei.Trim()} — confirma os 15 dígitos (*#06#).");
        return n;
    }

    private static (string? NumeroFatura, IReadOnlyList<string> Encomendas) Validate(CompraDocumentoWriteRequest req)
    {
        if (req.Data == default)
            throw new ValidationException("data_obrigatoria", "Data do documento obrigatória.");
        if (req.Linhas is null || req.Linhas.Count == 0)
            throw new ValidationException("sem_linhas", "Adiciona pelo menos uma linha.");
        if (req.Linhas.Count > MaxLinhas)
            throw new ValidationException("demasiadas_linhas", $"Máximo {MaxLinhas} linhas por documento.");
        if (req.PortesPagos < 0 || req.PortesIva < 0 || req.TotalDocumento < 0)
            throw new ValidationException("valores_invalidos", "Portes e total não podem ser negativos.");
        if (req.PortesIva > req.PortesPagos)
            throw new ValidationException("iva_portes_invalido", "O IVA dos portes não pode ser maior que os portes.");

        foreach (var l in req.Linhas)
        {
            if (string.IsNullOrWhiteSpace(l.Descricao))
                throw new ValidationException("linha_sem_descricao", "Todas as linhas precisam de descrição.");
            if (l.Quantidade is < 1 or > 100_000)
                throw new ValidationException("quantidade_invalida", $"\"{l.Descricao}\": quantidade inválida.");
            if (l.PrecoUnitarioPago < 0)
                throw new ValidationException("preco_invalido", $"\"{l.Descricao}\": preço não pode ser negativo.");
            if (l.TaxaIvaCompra is < 0 or > 1)
                throw new ValidationException("taxa_invalida", $"\"{l.Descricao}\": taxa de IVA entre 0 e 1 (ex.: 0,23).");
            if (l.LucroUnitario < 0)
                throw new ValidationException("lucro_invalido", $"\"{l.Descricao}\": lucro não pode ser negativo.");
        }

        var numero = Clean(req.NumeroFatura, 100);
        var encomendas = NormalizarEncomendas(req.NumerosEncomenda);
        return (numero, encomendas);
    }

    private async Task EnsureNotDuplicateAsync(CompraDocumentoWriteRequest req, Guid fornecedorId, string? numeroFatura,
        IReadOnlyList<string> encomendas, Guid? excluirId, CancellationToken ct)
    {
        if (req.IgnorarDuplicado || (numeroFatura is null && encomendas.Count == 0)) return;
        var dups = await _repo.FindPossiveisDuplicadosAsync(fornecedorId, numeroFatura, encomendas, excluirId, ct);
        if (dups.Count == 0) return;
        var d = dups[0];
        var data = d.Data.ToString("dd/MM/yyyy");
        throw new ConflictException("compra_duplicada",
            d.NumeroFatura is not null && string.Equals(d.NumeroFatura, numeroFatura, StringComparison.OrdinalIgnoreCase)
                ? $"Já existe a fatura {d.NumeroFatura} deste fornecedor (registada a {data})."
                : $"Já existe um documento deste fornecedor com a mesma encomenda ({d.NumerosEncomenda}, {data}).");
    }

    /// <summary>"#165048, 165227" → ["165048","165227"] (sem '#', sem prefixo "Enc.", sem repetidos).</summary>
    public static IReadOnlyList<string> NormalizarEncomendas(IEnumerable<string>? encomendas)
        => (encomendas ?? [])
            .SelectMany(e => (e ?? string.Empty).Split([',', ';', '+', ' '], StringSplitOptions.RemoveEmptyEntries))
            .Select(e => e.Trim().TrimStart('#'))
            // Sprint 642: prefixos sem dígitos ("MWPT", "Enc.") não são números de encomenda — davam falsos duplicados.
            .Where(e => e.Any(char.IsDigit))
            .Select(e => e.Length > 60 ? e[..60] : e)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static void ApplyHeader(CompraDocumento doc, CompraDocumentoWriteRequest req, string? numeroFatura, IReadOnlyList<string> encomendas)
    {
        doc.Data = DateTime.SpecifyKind(req.Data.Date, DateTimeKind.Utc);
        doc.NumeroFatura = numeroFatura;
        doc.NumerosEncomenda = encomendas.Count == 0 ? null : string.Join(',', encomendas);
        doc.MetodoPagamento = Clean(req.MetodoPagamento, 50);
        doc.PortesPagos = req.PortesPagos;
        doc.PortesIva = req.PortesIva;
        doc.TotalDocumento = req.TotalDocumento;
        doc.Notas = Clean(req.Notas, 2000);
        doc.StockInicial = req.StockInicial;
        doc.RegimeMargem = req.RegimeMargem;
    }

    private static CompraLinha NewLinha(Guid tenantId, CompraLinhaWriteRequest l, Fornecedor fornecedor) => new()
    {
        TenantId = tenantId,
        Descricao = l.Descricao.Trim().Length > 500 ? l.Descricao.Trim()[..500] : l.Descricao.Trim(),
        Quantidade = l.Quantidade,
        PrecoUnitarioPago = l.PrecoUnitarioPago,
        TaxaIvaCompra = l.TaxaIvaCompra ?? fornecedor.TaxaIvaCompraPorDefeito(TaxaVenda),
        LucroUnitario = l.LucroUnitario ?? FiscalDefaults.LucroPorDefeito(l.Descricao),
        Localizacao = Clean(l.Localizacao, 100),
        SkuFornecedor = CleanSku(l.SkuFornecedor),
        PecaReparacao = l.PecaReparacao ?? false,
        Imei = l.Imei,
        CustoPreparacao = Math.Round(Math.Max(0m, l.CustoPreparacao ?? 0m), 2),
    };

    private static string? CleanSku(string? sku)
    {
        var s = sku?.Trim().ToUpperInvariant();
        return string.IsNullOrEmpty(s) ? null : s.Length > 64 ? s[..64] : s;
    }

    /// <summary>
    /// Sprint 581: liga cada lote ao artigo da loja: o escolhido na linha, ou o que este fornecedor vende com este SKU
    /// (confirmado antes, quando alguém ligou um lote com esse SKU). A mesma descrição NÃO liga sozinha — fica como
    /// sugestão em Artigos → Stock por ligar (uma descrição engana: "privacy hydrogel" é privacidade ou hidrogel?).
    /// Quando a linha tem SKU e artigo escolhido, o Mender aprende "fornecedor + SKU → artigo".
    /// </summary>
    private async Task LigarArtigosAsync(IReadOnlyList<(CompraLinha Linha, CompraLinhaWriteRequest Pedido)> linhas, Fornecedor fornecedor, CancellationToken ct)
    {
        if (_artigos is null || linhas.Count == 0) return;
        foreach (var (linha, pedido) in linhas)
        {
            if (pedido.ArtigoId is { } escolhido)
            {
                var artigo = await _artigos.FindByIdAsync(escolhido, ct) ?? throw new NotFoundException("Artigo", escolhido);
                linha.ArtigoId = artigo.Id;
                linha.PecaReparacao = false;
                if (linha.SkuFornecedor is { } skuAprender)
                    await _artigos.AprenderSkuFornecedorAsync(artigo.Id, fornecedor.Id, skuAprender, ct);
            }
            else if (linha.ArtigoId is null
                && linha.SkuFornecedor is { } sku && await _artigos.ArtigoPorSkuFornecedorAsync(fornecedor.Id, sku, ct) is { } porSku)
            {
                linha.ArtigoId = porSku;
            }
        }
    }

    /// <summary>
    /// Sprint 585: o que a linha da venda diz ao cliente (português): artigo agrupado → "Película… – modelo"; artigo →
    /// o nome na fatura; peça de reparação → "Ecrã iPhone 14 Pro Max". A descrição do fornecedor fica no lote.
    /// </summary>
    /// <summary>
    /// 18/11 (Bruno: «paguei 5 € de portes e o Mender só mostra 27 €»). Parte dos portes que cabe a UMA unidade,
    /// repartida pelo valor de cada linha. Só informação de custo (para recuperar na venda) — não mexe no IVA.
    /// </summary>
    /// <summary>20/11 (Bruno): os portes dividem-se por igual pelas unidades da compra (6,95 € e 2 ecrãs → 3,475 € cada).</summary>
    public static decimal PortesPorUnidade(decimal portes, int unidadesDoDocumento)
        => portes <= 0 || unidadesDoDocumento <= 0 ? 0m : Math.Round(portes / unidadesDoDocumento, 4, MidpointRounding.AwayFromZero);

    /// <summary>22/11: portes por unidade do envio inteiro (faturas do mesmo fornecedor no mesmo dia) ou, sem envio, do documento.</summary>
    public static decimal PortesDoDocumento(CompraDocumento d, int unidadesDoc)
        => d.EnvioUnidades is > 0 and var u ? PortesPorUnidade(d.EnvioPortes ?? 0m, u) : PortesPorUnidade(d.PortesPagos, unidadesDoc);

    public static decimal PortesSemIvaDoDocumento(CompraDocumento d, int unidadesDoc)
        => d.EnvioUnidades is > 0 and var u ? PortesSemIvaPorUnidade(d.EnvioPortes ?? 0m, d.EnvioPortesIva, u) : PortesSemIvaPorUnidade(d.PortesPagos, d.PortesIva, unidadesDoc);

    /// <summary>Parte dos portes por unidade sem o IVA dedutível (o que pesa mesmo no lucro). UE/sem IVA = tudo.</summary>
    public static decimal PortesSemIvaPorUnidade(decimal portes, decimal? portesIva, int unidadesDoDocumento)
        => PortesPorUnidade(portes - Math.Clamp(portesIva ?? 0m, 0m, Math.Max(0m, portes)), unidadesDoDocumento);

    private static string TextoVenda(CompraLinha l)
    {
        if (l.Artigo is { } a)
        {
            var nome = string.IsNullOrWhiteSpace(a.NomeFatura) ? a.Nome : a.NomeFatura;
            return a.Agrupado ? Artigos.ModeloDispositivo.TextoFatura(nome, l.Descricao) : nome;
        }
        return Artigos.ModeloDispositivo.NomePeca(l.Descricao) ?? l.Descricao;
    }

    private static CalculoUnidade Calc(CompraLinha l)
        => l.Documento?.RegimeMargem == true
            ? IvaEngine.UnidadeMargem(l.PrecoUnitarioPago, l.LucroUnitario, TaxaVenda)
            : IvaEngine.Unidade(l.PrecoUnitarioPago, l.TaxaIvaCompra, l.LucroUnitario, TaxaVenda, l.Documento?.Autoliquidacao == true);

    private static ResumoIva.Linha ToResumoLinha(CompraLinha l)
        => new(l.Quantidade, l.QuantidadeVendida, l.QuantidadeAbatida, l.PrecoUnitarioPago, l.TaxaIvaCompra, l.LucroUnitario,
            l.Documento?.Autoliquidacao == true);

    private static ResumoColunaDto ToColuna(ResumoIva.Coluna c)
        => new(c.Unidades, c.ValorCobradoComIva, c.ValorPecasPago, c.IvaDaVenda, c.IvaJaPagoFornecedores,
            c.IvaAPagarEstado, c.IvaAPagarNacionais, c.IvaAPagarUe, c.Lucro);

    private static string Referencia(CompraDocumento d)
        => d.NumeroFatura ?? (d.NumerosEncomenda is { } e ? $"Enc. {e.Replace(",", ", ")}" : "—");

    private static string? Clean(string? v, int max)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var t = v.Trim();
        return t.Length > max ? t[..max] : t;
    }

    private static CompraDocumentoDto ToDto(CompraDocumento d)
    {
        var fornecedor = d.Fornecedor;
        var ue = d.Autoliquidacao;
        var unidadesDoc = d.Linhas.Sum(l => l.Quantidade);
        var linhas = d.Linhas.OrderBy(l => l.Numero).ThenBy(l => l.CreatedAt).Select(l =>
        {
            var u = d.RegimeMargem ? IvaEngine.UnidadeMargem(l.PrecoUnitarioPago, l.LucroUnitario, TaxaVenda)
                : IvaEngine.Unidade(l.PrecoUnitarioPago, l.TaxaIvaCompra, l.LucroUnitario, TaxaVenda, ue);
            return new CompraLinhaDto(l.Id, l.Numero, l.Descricao, l.Quantidade, l.QuantidadeVendida, l.QuantidadeAbatida,
                l.QuantidadeEmStock, l.PrecoUnitarioPago, l.TaxaIvaCompra, l.LucroUnitario, l.Localizacao,
                u.CustoSemIva, u.IvaPagoNaCompra, u.AutoliquidacaoUe, u.LucroComIva, u.PrecoVendaSemIva,
                u.IvaDaVenda, u.PrecoFinalComIva, u.IvaAPagarEstado,
                l.Quantidade * l.PrecoUnitarioPago, l.Quantidade * u.CustoSemIva,
                l.SkuFornecedor, l.ArtigoId, l.Artigo?.Nome, l.PecaReparacao,
                PortesDoDocumento(d, unidadesDoc), Imei: l.Imei, CustoPreparacao: l.CustoPreparacao);
        }).ToList();

        var totalLinhas = linhas.Sum(l => l.TotalPago);
        var rec = IvaEngine.Reconciliar(totalLinhas, d.PortesPagos, d.TotalDocumento);
        return new CompraDocumentoDto(
            d.Id, d.Numero, d.FornecedorId, fornecedor?.Name ?? "—", fornecedor?.RegimeIva ?? RegimeIvaFornecedor.Nacional,
            d.Data, d.NumeroFatura,
            (d.NumerosEncomenda ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries),
            d.MetodoPagamento, d.PortesPagos, d.PortesIva, d.TotalDocumento, d.Notas, d.FaturaEmFalta,
            d.SupplierInvoiceImportId,
            linhas.Sum(l => l.Quantidade), linhas.Sum(l => l.QuantidadeEmStock),
            totalLinhas, rec.TotalCalculado, rec.Diferenca, rec.TemDiferenca, linhas, d.StockInicial, d.RegimeMargem);
    }
}
