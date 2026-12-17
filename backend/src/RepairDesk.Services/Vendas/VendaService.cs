using System.Globalization;
using RepairDesk.Common.Helpers;
using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Entities;
using RepairDesk.Core.Enums;
using RepairDesk.Core.Exceptions;
using RepairDesk.Services.Compras;
using RepairDesk.Services.Clientes;
using RepairDesk.Services.Fiscal;
using RepairDesk.Services.TenantPreferences;

namespace RepairDesk.Services.Vendas;

public interface IVendaService
{
    Task<PagedResult<VendaDto>> SearchAsync(VendaFiltro filtro, int page, int pageSize, CancellationToken ct = default);
    Task<VendaImeiLookupDto?> ImeiLookupAsync(string imei, CancellationToken ct = default);
    Task<VendaDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<VendaDto> CreateAsync(VendaWriteRequest req, CancellationToken ct = default);
    Task<VendaDto> UpdateAsync(Guid id, VendaWriteRequest req, CancellationToken ct = default);
    Task<VendaDto> MudarEstadoAsync(Guid id, MudarEstadoVendaRequest req, CancellationToken ct = default);
    Task<VendaDto> RegistarFaturaAsync(Guid id, RegistarFaturaRequest req, CancellationToken ct = default);
    Task<VendaDto> ForaApuramentoAsync(Guid id, ForaApuramentoRequest req, CancellationToken ct = default);
    /// <summary>Sprint 650: venda entregue paga / ainda por receber (cobranças).</summary>
    Task<VendaDto> PagamentoAsync(Guid id, PagamentoVendaRequest req, CancellationToken ct = default);
    Task<VendaDto> AdiantamentoRecebidoAsync(Guid id, AdiantamentoRecebidoRequest req, CancellationToken ct = default);
    /// <summary>Sprint 594: peças por encomendar/encomendadas das reparações em curso.</summary>
    Task<IReadOnlyList<PecaEncomendaDto>> PecasEncomendaAsync(CancellationToken ct = default);
    /// <summary>Sprint 594: "já encomendei" / "afinal ainda não" numa peça em falta, sem abrir a venda.</summary>
    Task<VendaDto> MarcarEncomendaAsync(Guid vendaId, Guid itemId, MarcarEncomendaRequest req, CancellationToken ct = default);
    /// <summary>Sprint 563: corrige preços/IVA de uma venda entregue (erro de lançamento). Só valores; auditado.</summary>
    Task<VendaDto> CorrigirPrecosAsync(Guid id, CorrigirPrecosRequest req, CancellationToken ct = default);
    Task<VendaDto> TrocarLoteAsync(Guid vendaId, Guid itemId, TrocarLoteRequest req, CancellationToken ct = default);
    Task<byte[]> ExportCsvAsync(DateTime? fromUtc, DateTime? toUtc, CancellationToken ct = default);
}

/// <summary>
/// Vendas unificadas (Doc 94 Fase 4, SPEC §2.4 + §5.3 + §5.5): reparação, serviço ou produto, com
/// linhas de serviço ou de lote de stock.
///
/// Stock: Orçamento não mexe no stock. Nos estados À espera de peça / Pronta / Entregue as unidades
/// estão fora dos lotes (<c>CompraLinha.QuantidadeVendida</c>); Cancelada devolve-as. Ao editar,
/// liberta as linhas antigas e volta a consumir as novas — tudo no mesmo SaveChanges.
///
/// Snapshot: custo e taxa de IVA do lote são copiados para a linha e refrescados ao passar a
/// Entregue, para os relatórios não mudarem se a compra for editada depois (SPEC §2.4).
///
/// "Não existe venda sem fatura": Entregue sem nº de fatura fica em "Fatura por registar" (alerta).
/// </summary>
public class VendaService : IVendaService
{
    private const int MaxLinhas = 200;

    private readonly IVendaRepository _vendas;
    private readonly ICompraRepository _compras;
    private readonly IClienteRepository _clientes;
    private readonly ITenantContext _tenant;
    private readonly IGarantiaRepository _garantias;
    private readonly ITenantRepository _tenants;
    private readonly ITenantPreferencesService _preferences;
    private readonly IAuditLogger _audit;
    private readonly Push.IPushNotificationQueue _push;
    private readonly IVendaFichaRepository? _fichas;

    public VendaService(
        IVendaRepository vendas,
        ICompraRepository compras,
        IClienteRepository clientes,
        ITenantContext tenant,
        IGarantiaRepository garantias,
        ITenantRepository tenants,
        ITenantPreferencesService preferences,
        IAuditLogger audit,
        Push.IPushNotificationQueue push,
        IVendaFichaRepository? fichas = null)
    {
        _fichas = fichas;
        _vendas = vendas;
        _compras = compras;
        _clientes = clientes;
        _tenant = tenant;
        _garantias = garantias;
        _tenants = tenants;
        _preferences = preferences;
        _audit = audit;
        _push = push;
    }

    private static decimal TaxaVendaNormalPct => FiscalDefaults.TaxaIvaNormal * 100m;

    public static bool ConsomeStock(VendaEstado estado)
        => estado is VendaEstado.EmCurso or VendaEstado.AEsperaPeca or VendaEstado.Pronta or VendaEstado.Entregue;

    public async Task<PagedResult<VendaDto>> SearchAsync(VendaFiltro filtro, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var (items, total) = await _vendas.SearchAsync(filtro, page, pageSize, ct);
        return new PagedResult<VendaDto>(items.Select(v => ToDto(v)).ToList(), page, pageSize, total);
    }

    public async Task<VendaImeiLookupDto?> ImeiLookupAsync(string imei, CancellationToken ct = default)
    {
        var clean = ImeiValidator.Normalize(imei);
        if (string.IsNullOrEmpty(clean) || !ImeiValidator.IsValid(clean)) return null;
        var row = await _vendas.FindVendaByImeiAsync(clean, ct);
        if (row is null) return null;
        return new VendaImeiLookupDto(row.VendaId, row.Numero, row.Data, row.Descricao, row.ClienteNome);
    }

    public async Task<VendaDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var venda = await _vendas.FindByIdWithItemsAsync(id, ct) ?? throw new NotFoundException("Venda", id);
        var garantia = await _garantias.FindByVendaAsync(id, ct);
        return ToDto(venda, garantia?.Slug);
    }

    public async Task<VendaDto> CreateAsync(VendaWriteRequest req, CancellationToken ct = default)
    {
        if (_tenant.TenantId is not { } tenantId)
            throw new ValidationException("no_tenant_context", "Sem contexto de tenant.");
        var estado = req.Estado ?? VendaEstado.Orcamento;
        if (estado == VendaEstado.Cancelada)
            throw new ValidationException("estado_invalido", "Uma venda nova não pode nascer cancelada.");
        if (estado == VendaEstado.Entregue && req.Linhas.Count == 0)
            throw new ValidationException("venda_sem_linhas", "Adiciona pelo menos uma linha antes de entregar.");

        var venda = new Venda { TenantId = tenantId, Estado = estado };
        await ApplyHeaderAsync(venda, req, ct);
        if (venda.Tipo == VendaTipo.Reparacao) venda.PublicSlug = PublicSlugGenerator.New();
        venda.Timeline.Add(new VendaEstadoLog { TenantId = tenantId, EstadoTo = estado, MudouEm = DateTime.UtcNow });
        var lotes = await LoadLotesAsync(req.Linhas, [], ct);
        ApplyLinhas(venda, req.Linhas, lotes);
        if (ConsomeStock(estado)) ConsumirStock(venda, lotes);
        if (estado == VendaEstado.Entregue) MarcarEntregue(venda, req.PaymentMethod, lotes);
        RecalculateTotals(venda);

        await _vendas.CreateWithNextNumeroAsync(venda, tenantId, ct);
        string? garantiaSlug = null;
        if (estado == VendaEstado.Entregue) garantiaSlug = await EmitirGarantiaSeAplicavelAsync(venda, ct);
        await _audit.LogAsync(AuditAction.Create, nameof(Venda), venda.Id,
            new { venda.Numero, venda.Tipo, venda.Estado, venda.TotalCents }, ct: ct);
        return ToDto(venda, garantiaSlug);
    }

    public async Task<VendaDto> UpdateAsync(Guid id, VendaWriteRequest req, CancellationToken ct = default)
    {
        var venda = await _vendas.FindByIdWithItemsAsync(id, ct) ?? throw new NotFoundException("Venda", id);
        if (venda.Estado is VendaEstado.Entregue or VendaEstado.Cancelada)
            throw new ConflictException("venda_fechada",
                "Venda entregue ou cancelada não pode ser alterada (a fatura já foi emitida). Cancela e cria outra se for preciso.");

        await ApplyHeaderAsync(venda, req, ct);
        var lotes = await LoadLotesAsync(req.Linhas, venda.Items, ct);
        var consome = ConsomeStock(venda.Estado);
        if (consome) LibertarStock(venda, lotes);
        var existentes = venda.Items.Select(i => i.Id).ToHashSet();
        ApplyLinhas(venda, req.Linhas, lotes);
        // Linhas novas já trazem Id (BaseEntity) — sem isto o EF tenta atualizá-las e falha (concorrência).
        foreach (var novo in venda.Items.Where(i => !existentes.Contains(i.Id)))
        {
            novo.VendaId = venda.Id;
            _vendas.AddItem(novo);
        }
        if (consome) ConsumirStock(venda, lotes);
        RecalculateTotals(venda);

        await _vendas.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Venda), venda.Id, new { venda.Numero, venda.TotalCents }, ct: ct);
        return ToDto(venda);
    }

    public async Task<VendaDto> MudarEstadoAsync(Guid id, MudarEstadoVendaRequest req, CancellationToken ct = default)
    {
        var venda = await _vendas.FindByIdWithItemsAsync(id, ct) ?? throw new NotFoundException("Venda", id);
        var de = venda.Estado;
        var para = req.Estado;
        if (de == para) return ToDto(venda);
        if (de == VendaEstado.Cancelada)
            throw new ConflictException("venda_cancelada", "Venda cancelada não pode mudar de estado.");
        if (de == VendaEstado.Entregue && para != VendaEstado.Cancelada)
            throw new ConflictException("venda_entregue",
                "Venda entregue só pode ser cancelada (emite a nota de crédito no programa de faturação).");
        if (para == VendaEstado.Entregue && venda.Items.Count == 0)
            throw new ValidationException("venda_sem_linhas", "Adiciona pelo menos uma linha antes de entregar.");

        var lotes = await LoadLotesAsync([], venda.Items, ct);
        if (ConsomeStock(de) && !ConsomeStock(para)) LibertarStock(venda, lotes);
        if (!ConsomeStock(de) && ConsomeStock(para)) ConsumirStock(venda, lotes);

        venda.Estado = para;
        _vendas.AddEstadoLog(new VendaEstadoLog { TenantId = venda.TenantId, VendaId = venda.Id, EstadoFrom = de, EstadoTo = para, MudouEm = DateTime.UtcNow });
        if (para == VendaEstado.Entregue)
        {
            MarcarEntregue(venda, req.PaymentMethod, lotes);
            RecalculateTotals(venda);
            venda.PorReceber = req.PorReceber;
            venda.RecebidoEm = null;
        }
        else if (para == VendaEstado.Cancelada) venda.PorReceber = false; // cancelada não é dívida
        // Sprint 595: a senha do equipamento só é precisa enquanto está na loja (RGPD) — apaga-se ao fechar.
        if (para is VendaEstado.Entregue or VendaEstado.Cancelada && _fichas is not null
            && await _fichas.FindByVendaAsync(venda.Id, ct) is { } ficha)
            ficha.SenhaCifrada = null;

        await _vendas.SaveAsync(ct);
        string? garantiaSlug = para == VendaEstado.Entregue
            ? await EmitirGarantiaSeAplicavelAsync(venda, ct)
            : (await _garantias.FindByVendaAsync(venda.Id, ct))?.Slug;
        await _audit.LogAsync(AuditAction.Update, nameof(Venda), venda.Id, new { venda.Numero, de, para }, ct: ct);
        // Reparações: avisa o cliente (web push do portal) — o worker filtra pelos estados permitidos.
        if (venda.Tipo == VendaTipo.Reparacao && venda.PublicSlug is not null)
            await _push.EnqueueStatusChangedAsync(new Push.RepairStatusChangedPushJob(venda.Id), ct);
        return ToDto(venda, garantiaSlug);
    }

    public async Task<VendaDto> CorrigirPrecosAsync(Guid id, CorrigirPrecosRequest req, CancellationToken ct = default)
    {
        var venda = await _vendas.FindByIdWithItemsAsync(id, ct) ?? throw new NotFoundException("Venda", id);
        if (venda.Estado != VendaEstado.Entregue)
            throw new ConflictException("venda_nao_entregue", "Só se corrigem valores de vendas entregues — nas outras edita normalmente.");
        if (req.Linhas is null || req.Linhas.Count == 0)
            throw new ValidationException("sem_linhas", "Indica as linhas a corrigir.");

        var antes = venda.Items.Select(i => new { i.Id, i.PrecoUnitarioCents, i.IvaRate }).ToList();
        foreach (var l in req.Linhas)
        {
            var item = venda.Items.FirstOrDefault(i => i.Id == l.Id)
                ?? throw new ValidationException("linha_inexistente", "Linha não pertence a esta venda.");
            if (l.PrecoUnitarioCents is < 0 or > 100_000_000)
                throw new ValidationException("preco_invalido", "Preço inválido.");
            if (l.IvaRate is < 0 or > 100)
                throw new ValidationException("iva_invalido", "Taxa de IVA entre 0 e 100%.");
            // Linhas de stock têm a taxa normal; só os serviços/mão de obra podem mudar de taxa.
            if (item.CompraLinhaId is not null && l.IvaRate != item.IvaRate)
                throw new ValidationException("iva_linha_stock", "A taxa de IVA de uma peça do stock não se altera.");
            item.PrecoUnitarioCents = l.PrecoUnitarioCents;
            item.IvaRate = l.IvaRate;
        }
        RecalculateTotals(venda);

        await _vendas.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Venda), venda.Id, new
        {
            operation = "corrigir_precos",
            venda.Numero,
            motivo = Clean(req.Motivo, 300),
            antes,
            depois = venda.Items.Select(i => new { i.Id, i.PrecoUnitarioCents, i.IvaRate }),
            venda.TotalCents,
        }, ct: ct);
        return ToDto(venda);
    }

    /// <summary>
    /// 18/11 (Bruno): «faturei um suporte mas o que saiu foi o outro, ao mesmo preço». Troca o lote da linha:
    /// o antigo volta a ter a unidade, o novo perde-a. A fatura não muda (descrição e preço ficam); o custo e o lucro
    /// passam a ser os do lote certo. Funciona também em vendas entregues; auditado.
    /// </summary>
    public async Task<VendaDto> TrocarLoteAsync(Guid vendaId, Guid itemId, TrocarLoteRequest req, CancellationToken ct = default)
    {
        var venda = await _vendas.FindByIdWithItemsAsync(vendaId, ct) ?? throw new NotFoundException("Venda", vendaId);
        if (venda.Estado == VendaEstado.Cancelada)
            throw new ConflictException("venda_cancelada", "A venda está cancelada — já não tem stock a acertar.");
        var item = venda.Items.FirstOrDefault(i => i.Id == itemId)
            ?? throw new ValidationException("linha_inexistente", "Linha não pertence a esta venda.");
        if (item.CompraLinhaId is not { } antigoId)
            throw new ValidationException("linha_sem_lote", "Esta linha não é uma peça do stock.");
        if (antigoId == req.CompraLinhaId)
            throw new ValidationException("mesmo_lote", "Escolhe um lote diferente do atual.");
        var lotes = (await _compras.FindLinhasAsync([antigoId, req.CompraLinhaId], ct)).ToDictionary(l => l.Id);
        if (!lotes.TryGetValue(req.CompraLinhaId, out var novo)) throw new NotFoundException("CompraLinha", req.CompraLinhaId);
        lotes.TryGetValue(antigoId, out var antigo);
        // O stock só saiu se a venda já não está em orçamento.
        var saiu = venda.Estado != VendaEstado.Orcamento;
        if (saiu && novo.QuantidadeEmStock < item.Quantidade)
            throw new ValidationException("stock_insuficiente",
                $"O lote {novo.Numero} só tem {novo.QuantidadeEmStock} em stock e esta linha leva {item.Quantidade}.");
        if (saiu)
        {
            if (antigo is not null) antigo.QuantidadeVendida = Math.Max(0, antigo.QuantidadeVendida - item.Quantidade);
            novo.QuantidadeVendida += item.Quantidade;
        }
        item.CompraLinhaId = novo.Id;
        if (venda.Estado == VendaEstado.Entregue) SnapshotLote(item, novo);
        RecalculateTotals(venda);
        await _vendas.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Venda), venda.Id, new
        {
            operation = "trocar_lote", venda.Numero, item = item.Id, de = antigo?.Numero, para = novo.Numero,
            quantidade = item.Quantidade, motivo = Clean(req.Motivo, 300),
        }, ct: ct);
        return ToDto(venda);
    }

    public const string MotivoForaApuramentoPadrao = "Sem fatura (registo interno)";

    public async Task<VendaDto> ForaApuramentoAsync(Guid id, ForaApuramentoRequest req, CancellationToken ct = default)
    {
        var venda = await _vendas.FindByIdWithItemsAsync(id, ct) ?? throw new NotFoundException("Venda", id);
        var motivo = Clean(req.Motivo, 200);
        if (req.Ativo)
        {
            if (venda.InvoiceNumber is not null || venda.MoloniDocumentoId is not null)
                throw new ConflictException("ja_tem_fatura", $"Esta venda tem a fatura {venda.InvoiceNumber}: conta no IVA. Anula a fatura primeiro.");
            motivo ??= MotivoForaApuramentoPadrao;
        }
        venda.ForaApuramento = req.Ativo;
        venda.ForaApuramentoMotivo = req.Ativo ? motivo : null;
        RecalculateTotals(venda);
        await _vendas.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Venda), venda.Id, new
        {
            operation = "fora_apuramento",
            venda.Numero,
            ativo = req.Ativo,
            motivo = venda.ForaApuramentoMotivo,
        }, ct: ct);
        return ToDto(venda);
    }

    public async Task<VendaDto> PagamentoAsync(Guid id, PagamentoVendaRequest req, CancellationToken ct = default)
    {
        var venda = await _vendas.FindByIdWithItemsAsync(id, ct) ?? throw new NotFoundException("Venda", id);
        if (venda.Estado != VendaEstado.Entregue)
            throw new ConflictException("venda_nao_entregue", "Só as vendas entregues ficam pagas ou por receber.");
        if (venda.PorReceber == req.PorReceber) return ToDto(venda); // idempotente

        venda.PorReceber = req.PorReceber;
        // Pago agora: o dinheiro entra nas cobranças deste mês, não no mês da entrega.
        venda.RecebidoEm = req.PorReceber ? null : DateTime.UtcNow;
        await _vendas.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Venda), venda.Id, new
        {
            operation = "pagamento",
            venda.Numero,
            porReceber = req.PorReceber,
            venda.TotalCents,
        }, ct: ct);
        return ToDto(venda);
    }

    /// <summary>
    /// Sprint 679: regista que o cliente pagou o adiantamento (ou desfaz). Auditado — é dinheiro recebido e o IVA
    /// do adiantamento é exigível nesse dia (a fatura do adiantamento é passada fora do Mender).
    /// </summary>
    public async Task<VendaDto> AdiantamentoRecebidoAsync(Guid id, AdiantamentoRecebidoRequest req, CancellationToken ct = default)
    {
        var venda = await _vendas.FindByIdWithItemsAsync(id, ct) ?? throw new NotFoundException("Venda", id);
        if (venda.AdiantamentoCents is null)
            throw new ConflictException("sem_adiantamento", "Esta venda não tem adiantamento pedido.");
        if (venda.Estado == VendaEstado.Cancelada && req.Recebido)
            throw new ConflictException("venda_cancelada", "A venda está cancelada.");
        var fatura = Clean(req.Fatura, 60);
        var antes = new { venda.AdiantamentoRecebidoEm, venda.AdiantamentoFatura };
        if (req.Recebido)
        {
            venda.AdiantamentoRecebidoEm ??= DateTime.UtcNow;
            venda.AdiantamentoFatura = fatura ?? venda.AdiantamentoFatura;
        }
        else
        {
            venda.AdiantamentoRecebidoEm = null;
            venda.AdiantamentoFatura = null;
        }
        await _vendas.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Venda), venda.Id, new
        {
            operation = "adiantamento",
            venda.Numero,
            venda.AdiantamentoCents,
            recebido = req.Recebido,
            venda.AdiantamentoFatura,
            antes,
        }, ct: ct);
        return ToDto(venda);
    }

    public async Task<VendaDto> RegistarFaturaAsync(Guid id, RegistarFaturaRequest req, CancellationToken ct = default)
    {
        var venda = await _vendas.FindByIdWithItemsAsync(id, ct) ?? throw new NotFoundException("Venda", id);
        var numero = Clean(req.InvoiceNumber, 120);
        venda.InvoiceNumber = numero;
        // Com fatura, a venda conta no IVA: deixa de estar «fora do Mender».
        if (numero is not null && venda.ForaApuramento)
        {
            venda.ForaApuramento = false;
            venda.ForaApuramentoMotivo = null;
            RecalculateTotals(venda);
        }
        venda.Atividade = AtividadeDaFatura(numero);
        venda.InvoiceEmittedAt = numero is null
            ? null
            : DateTime.SpecifyKind((req.InvoiceEmittedAt ?? DateTime.UtcNow).Date, DateTimeKind.Utc);
        // Sprint 563: numa venda entregue, a data que conta (IVA do trimestre, relatórios) é a da fatura —
        // ex.: venda lançada em outubro de uma fatura emitida a 28/09 pertence ao 3.º trimestre.
        if (venda.Estado == VendaEstado.Entregue && venda.InvoiceEmittedAt is { } emitida && venda.Data.Date != emitida.Date)
            venda.Data = emitida.Date.AddHours(12);
        await _vendas.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Venda), venda.Id, new { venda.Numero, venda.InvoiceNumber }, ct: ct);
        return ToDto(venda);
    }

    public async Task<IReadOnlyList<PecaEncomendaDto>> PecasEncomendaAsync(CancellationToken ct = default)
    {
        var vendas = await _vendas.ListComPecasEncomendaAsync(ct);
        return vendas.SelectMany(v => v.Items.Where(i => i.Encomenda is not null).OrderBy(i => i.Ordem).ThenBy(i => i.CreatedAt).Select(i => new PecaEncomendaDto(
                v.Id, v.Numero, v.Tipo, v.Estado, v.Cliente?.Nome, v.Equipamento, i.Id, i.Descricao, i.Quantidade,
                i.CustoUnitarioPago ?? 0m, i.PrecoUnitarioCents, i.Encomenda!.Value, i.EncomendaNota, i.UpdatedAt ?? i.CreatedAt)))
            // Primeiro o que falta encomendar; depois o que está a chegar.
            .OrderBy(p => p.Encomenda).ThenBy(p => p.Desde)
            .ToList();
    }

    public async Task<VendaDto> MarcarEncomendaAsync(Guid vendaId, Guid itemId, MarcarEncomendaRequest req, CancellationToken ct = default)
    {
        var venda = await _vendas.FindByIdWithItemsAsync(vendaId, ct) ?? throw new NotFoundException("Venda", vendaId);
        var item = venda.Items.FirstOrDefault(i => i.Id == itemId) ?? throw new NotFoundException("VendaItem", itemId);
        if (item.Encomenda is null)
            throw new ConflictException("nao_e_encomenda", "Esta linha não é uma peça por encomendar.");
        item.Encomenda = req.Encomenda;
        if (req.Nota is not null) item.EncomendaNota = Clean(req.Nota, 300);
        await _vendas.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Venda), venda.Id, new { operation = "peca_encomenda", venda.Numero, item.Descricao, encomenda = req.Encomenda.ToString() }, ct: ct);
        return ToDto(venda);
    }

    // ---------- regras ----------

    /// <summary>Sprint 575: faturas da série TRADING (ex.: "FT TRADING/7") são da atividade de trading.</summary>
    public static VendaAtividade AtividadeDaFatura(string? invoiceNumber)
        => invoiceNumber is not null && invoiceNumber.Contains(" TRADING/", StringComparison.OrdinalIgnoreCase)
            ? VendaAtividade.Trading : VendaAtividade.Loja;

    private async Task ApplyHeaderAsync(Venda venda, VendaWriteRequest req, CancellationToken ct)
    {
        if (req.Linhas is null || req.Linhas.Count > MaxLinhas)
            throw new ValidationException("linhas_invalidas", $"Máximo {MaxLinhas} linhas por venda.");
        if (req.ClienteId is { } clienteId)
        {
            venda.Cliente = await _clientes.FindByIdAsync(clienteId, ct) ?? throw new NotFoundException("Cliente", clienteId);
            venda.ClienteId = clienteId;
        }
        else
        {
            venda.Cliente = null;
            venda.ClienteId = null;
        }
        if (req.Tipo == VendaTipo.Reparacao && venda.ClienteId is null)
            throw new ValidationException("cliente_obrigatorio", "Uma reparação precisa de cliente (para o avisar quando estiver pronta).");

        venda.Tipo = req.Tipo;
        venda.Equipamento = Clean(req.Equipamento, 200);
        venda.Problema = Clean(req.Problema, 2000);
        venda.Notas = Clean(req.Notas, 2000);
        venda.PrevistoPara = req.PrevistoPara is { } p ? DateTime.SpecifyKind(p, DateTimeKind.Utc) : null;
        if (req.AdiantamentoCents is { } ad)
        {
            if (ad < 0) throw new ValidationException("adiantamento_invalido", "O adiantamento não pode ser negativo.");
            if (ad == 0 && venda.AdiantamentoRecebidoEm is not null)
                throw new ConflictException("adiantamento_recebido", "O adiantamento já foi recebido — desmarca «Recebido» antes de o tirar.");
            venda.AdiantamentoCents = ad == 0 ? null : ad;
        }
        if (venda.Tipo == VendaTipo.Reparacao && venda.PublicSlug is null && venda.Id != Guid.Empty)
            venda.PublicSlug = PublicSlugGenerator.New();
    }

    private async Task<Dictionary<Guid, CompraLinha>> LoadLotesAsync(
        IReadOnlyList<VendaLinhaWriteRequest> novas, IEnumerable<VendaItem> atuais, CancellationToken ct)
    {
        var ids = novas.Select(l => l.CompraLinhaId).Concat(atuais.Select(i => i.CompraLinhaId))
            .OfType<Guid>().Distinct().ToList();
        if (ids.Count == 0) return [];
        var lotes = (await _compras.FindLinhasAsync(ids, ct)).ToDictionary(l => l.Id);
        foreach (var pedido in novas.Select(l => l.CompraLinhaId).OfType<Guid>())
            if (!lotes.ContainsKey(pedido)) throw new NotFoundException("CompraLinha", pedido);
        return lotes;
    }

    private static void ApplyLinhas(Venda venda, IReadOnlyList<VendaLinhaWriteRequest> linhas, Dictionary<Guid, CompraLinha> lotes)
    {
        var pedidas = linhas.Where(l => l.Id is not null).Select(l => l.Id!.Value).ToHashSet();
        venda.Items.RemoveAll(i => !pedidas.Contains(i.Id));

        var ordem = 0;
        foreach (var l in linhas)
        {
            Validate(l);
            var item = l.Id is { } itemId
                ? venda.Items.FirstOrDefault(i => i.Id == itemId)
                    ?? throw new ValidationException("linha_inexistente", "Linha não pertence a esta venda.")
                : null;
            if (item is null)
            {
                item = new VendaItem { TenantId = venda.TenantId, Descricao = string.Empty };
                venda.Items.Add(item);
            }

            CompraLinha? lote = l.CompraLinhaId is { } loteId ? lotes[loteId] : null;
            var eraEncomenda = item.Encomenda is not null;
            if (lote is null && l.Encomenda is { } encomenda)
            {
                // Sprint 594: peça que ainda não há — fica com o custo estimado (c/ IVA) para o lucro já se ver.
                item.Encomenda = encomenda;
                item.EncomendaNota = Clean(l.EncomendaNota, 300);
                item.CustoUnitarioPago = (l.CustoEstimadoCents ?? 0) / 100m;
                item.TaxaIvaCompra = FiscalDefaults.TaxaIvaNormal;
            }
            else if (lote is null && l.CustoSemFaturaCents is { } custoSemFatura)
            {
                // Sprint 642: custo sem fatura (transporte, quem fez o trabalho, média do material) — conta no lucro,
                // não tem IVA a deduzir.
                item.Encomenda = null;
                item.EncomendaNota = null;
                item.CustoUnitarioPago = custoSemFatura / 100m / Math.Max(1, l.Quantidade);
                item.TaxaIvaCompra = 0m;
            }
            else
            {
                // Peça do stock (incl. a que chegou e passou a usar o lote) ou serviço.
                item.Encomenda = null;
                item.EncomendaNota = null;
                if (eraEncomenda || item.CompraLinhaId != lote?.Id || item.CustoUnitarioPago is null
                    || (lote is null && item.TaxaIvaCompra == 0m)) SnapshotLote(item, lote);
            }
            item.CompraLinhaId = lote?.Id;
            item.CompraLinha = lote;
            item.Descricao = Clean(l.Descricao, 300) ?? lote?.Descricao
                ?? throw new ValidationException("descricao_obrigatoria", "Linha de serviço precisa de descrição.");
            item.Quantidade = l.Quantidade;
            item.PrecoUnitarioCents = l.PrecoUnitarioCents;
            item.DescontoCents = l.DescontoCents;
            item.Ordem = ordem++;
            // 16/11/2026: o Mender regista as vendas pelo valor total, todo faturado (campos antigos ignorados).
            item.PorFora = false;
            item.PorForaCents = 0;
            item.IvaRate = l.PorFora ? 0m : l.IvaRate ?? TaxaVendaNormalPct;
            item.Imei = NormalizeImei(l.Imei);
        }
    }

    private static void Validate(VendaLinhaWriteRequest l)
    {
        if (l.Quantidade < 1) throw new ValidationException("quantidade_invalida", "Quantidade tem de ser pelo menos 1.");
        if (l.PrecoUnitarioCents < 0) throw new ValidationException("preco_invalido", "Preço não pode ser negativo.");
        if (l.DescontoCents < 0 || l.DescontoCents > l.Quantidade * l.PrecoUnitarioCents)
            throw new ValidationException("desconto_invalido", "Desconto entre 0 e o total da linha.");
        if (l.IvaRate is < 0 or > 100) throw new ValidationException("iva_invalido", "Taxa de IVA entre 0 e 100%.");
        if (l.CustoEstimadoCents is < 0 or > 100_000_000) throw new ValidationException("custo_invalido", "Custo estimado inválido.");
        if (l.CustoSemFaturaCents is < 0 or > 100_000_000) throw new ValidationException("custo_invalido", "Custo sem fatura inválido.");
    }

    private static string? NormalizeImei(string? imei)
    {
        var clean = Clean(imei, 20);
        if (clean is null) return null;
        if (!ImeiValidator.IsValid(clean))
            throw new ValidationException("imei_invalido", "IMEI inválido — verifica os dígitos.");
        return ImeiValidator.Normalize(clean);
    }

    private static void SnapshotLote(VendaItem item, CompraLinha? lote)
    {
        item.CustoUnitarioPago = lote?.PrecoUnitarioPago;
        item.TaxaIvaCompra = lote?.TaxaIvaCompra;
        item.RegimeMargem = lote?.Documento?.RegimeMargem == true;
        item.CustoPreparacaoUnitario = lote is { CustoPreparacao: > 0 } ? lote.CustoPreparacao : null;
        // 20/11 (Bruno): os portes da compra entram no custo de cada unidade (divididos por igual).
        var doc = lote?.Documento;
        var unidades = doc?.Linhas?.Sum(x => x.Quantidade) ?? 0;
        item.PortesUnitario = doc is null || unidades == 0 ? null : CompraService.PortesDoDocumento(doc, unidades);
        item.PortesUnitarioSemIva = doc is null || unidades == 0 ? null : CompraService.PortesSemIvaDoDocumento(doc, unidades);
    }

    private static void ConsumirStock(Venda venda, Dictionary<Guid, CompraLinha> lotes)
    {
        foreach (var grupo in venda.Items.Where(i => i.CompraLinhaId is not null).GroupBy(i => i.CompraLinhaId!.Value))
        {
            var lote = lotes[grupo.Key];
            var qtd = grupo.Sum(i => i.Quantidade);
            if (lote.QuantidadeEmStock < qtd)
            {
                // Sprint 683: diz com o nome que está na venda e o nº do lote, e a UI pinta a linha a vermelho.
                var nome = grupo.First().Descricao;
                var linhas = grupo.Count() > 1 ? $" ({grupo.Count()} linhas com a mesma peça)" : "";
                throw new ValidationException("stock_insuficiente",
                    $"«{nome}» (lote {lote.Numero}): só há {lote.QuantidadeEmStock} em stock e esta venda pede {qtd}{linhas}. " +
                    "Tira as unidades a mais ou troca por outro lote em «Do stock».")
                {
                    Detalhes = new Dictionary<string, object?>
                    {
                        ["compraLinhaId"] = lote.Id, ["lote"] = lote.Numero, ["disponivel"] = lote.QuantidadeEmStock, ["pedido"] = qtd,
                    },
                };
            }
            lote.QuantidadeVendida += qtd;
        }
    }

    private static void LibertarStock(Venda venda, Dictionary<Guid, CompraLinha> lotes)
    {
        foreach (var grupo in venda.Items.Where(i => i.CompraLinhaId is not null).GroupBy(i => i.CompraLinhaId!.Value))
        {
            if (!lotes.TryGetValue(grupo.Key, out var lote)) continue;
            lote.QuantidadeVendida = Math.Max(0, lote.QuantidadeVendida - grupo.Sum(i => i.Quantidade));
        }
    }

    private static void MarcarEntregue(Venda venda, PaymentMethod? metodo, Dictionary<Guid, CompraLinha> lotes)
    {
        venda.Data = DateTime.UtcNow;
        if (metodo is { } m) venda.PaymentMethod = m;
        // Snapshot definitivo: o custo que conta é o do momento da venda.
        foreach (var item in venda.Items.Where(i => i.CompraLinhaId is not null))
            if (lotes.TryGetValue(item.CompraLinhaId!.Value, out var lote)) SnapshotLote(item, lote);
    }

    /// <summary>Garantia automática ao entregar: produto (DL 84/2021) ou reparação (defaults do tenant). Devolve o slug.</summary>
    private async Task<string?> EmitirGarantiaSeAplicavelAsync(Venda venda, CancellationToken ct)
    {
        var prefs = await _preferences.GetAsync(ct);
        if (venda.Tipo == VendaTipo.Produto && prefs.Sales.VendaGarantia == GarantiaAutoMode.Sim)
            return await EmitirGarantiaVendaSeNecessarioAsync(venda, venda.Data, ct);
        if (venda.Tipo == VendaTipo.Reparacao && prefs.Repairs.GarantiaAutomatica == GarantiaAutoMode.Sim)
            return await EmitirGarantiaReparacaoSeNecessarioAsync(venda, venda.Data, ct);
        return null;
    }

    private async Task<string?> EmitirGarantiaReparacaoSeNecessarioAsync(Venda venda, DateTime agora, CancellationToken ct)
    {
        var existente = await _garantias.FindByVendaAsync(venda.Id, ct);
        if (existente is not null) return existente.Slug;
        var tenant = _tenant.TenantId is { } tid ? await _tenants.FindByIdAsync(tid, ct) : await _tenants.FindByIdAsync(venda.TenantId, ct);
        var dias = tenant?.GarantiaDiasDefault ?? 90;
        var g = new Garantia
        {
            TenantId = venda.TenantId,
            VendaId = venda.Id,
            SourceType = GarantiaSourceType.Reparacao,
            Slug = PublicSlugGenerator.New(),
            DataInicio = agora,
            DataFim = agora.AddDays(dias),
            DiasGarantia = dias,
            Cobertura = tenant?.GarantiaCoberturaDefault ?? "Reparação efetuada e peças substituídas.",
            Exclusoes = tenant?.GarantiaExclusoesDefault ?? "Danos por queda, líquidos, uso indevido ou intervenção de terceiros.",
        };
        await _garantias.AddAsync(g, ct);
        await _garantias.SaveAsync(ct);
        return g.Slug;
    }

    /// <summary>Contas da linha pelo motor de IVA (SPEC §3.3). Serviço = custo 0 e IVA de compra 0.</summary>
    public static CalculoVenda Calcular(VendaItem i) => Calcular(i, false);

    /// <summary>Sprint 616: numa venda tratada fora do Mender não há IVA — lucro = cobrado − custo das peças.</summary>
    public static CalculoVenda Calcular(VendaItem i, bool foraApuramento)
    {
        if (foraApuramento || i.PorFora)
            return IvaEngine.VendaPorTotal(i.Quantidade, i.CobradoCents / 100m, i.CustoUnitarioPago ?? 0m, 0m, 0m);
        var c = i.RegimeMargem
            ? IvaEngine.VendaMargem(i.Quantidade, i.TotalCents / 100m, i.CustoUnitarioPago ?? 0m, i.IvaRate / 100m)
            : IvaEngine.VendaPorTotal(i.Quantidade, i.TotalCents / 100m, i.CustoUnitarioPago ?? 0m, i.TaxaIvaCompra ?? 0m, i.IvaRate / 100m);
        if (i.PortesUnitarioSemIva is > 0 and var pu) c = c with { Lucro = c.Lucro - Math.Round(i.Quantidade * pu, 2) };
        // 17/12: peças gastas a preparar o equipamento — custo real, fora da margem do IVA.
        if (i.CustoPreparacaoUnitario is > 0 and var prep) c = c with { Lucro = c.Lucro - Math.Round(i.Quantidade * prep, 2) };
        if (i.PorForaCents <= 0) return c;
        // Sprint 680: a parte por fora não tem IVA — entra inteira no cobrado e no lucro (o custo já está no faturado).
        var pf = i.PorForaCents / 100m;
        return c with { ValorCobradoComIva = c.ValorCobradoComIva + pf, ValorCobradoSemIva = c.ValorCobradoSemIva + pf, Lucro = c.Lucro + pf };
    }

    private static void RecalculateTotals(Venda venda)
    {
        venda.TotalCents = venda.Items.Sum(i => i.CobradoCents);
        venda.IvaCents = venda.Items.Sum(i => CalculateIvaCents(i, venda.ForaApuramento));
    }

    private static int CalculateIvaCents(VendaItem item, bool foraApuramento = false)
        => (int)Math.Round(Calcular(item, foraApuramento).IvaDaVenda * 100m, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Emite garantia automática para a Venda ao ser entregue.
    /// Sprint 127: período é resolvido a partir do <see cref="CondicaoArtigo"/> mais favorável
    /// entre os items (DL 84/2021 — bens móveis consumo). Configurável por tenant.
    /// Idempotente: se já existe, não faz nada.
    /// </summary>
    private async Task<string?> EmitirGarantiaVendaSeNecessarioAsync(Venda venda, DateTime agora, CancellationToken ct)
    {
        var existente = await _garantias.FindByVendaAsync(venda.Id, ct);
        if (existente is not null) return existente.Slug;

        var tenant = _tenant.TenantId is { } tid ? await _tenants.FindByIdAsync(tid, ct) : null;
        var dias = ResolveGarantiaDiasFromItems(venda, tenant);
        var condicaoDominante = ResolveCondicaoDominante(venda, tenant);
        var cobertura = tenant?.GarantiaVendaCoberturaDefault
            ?? "Conformidade do bem com o descrito na fatura (DL 84/2021). O comprador tem direito à reposição da conformidade (reparação ou substituição), redução do preço ou resolução do contrato.";
        var exclusoes = tenant?.GarantiaVendaExclusoesDefault
            ?? "Danos por uso indevido, líquidos, quedas, abertura/desmontagem do equipamento, desgaste normal de baterias e acessórios.";

        var g = new Garantia
        {
            TenantId = venda.TenantId,
            VendaId = venda.Id,
            SourceType = GarantiaSourceType.Venda,
            Slug = PublicSlugGenerator.New(),
            DataInicio = agora,
            DataFim = agora.AddDays(dias),
            DiasGarantia = dias,
            Cobertura = cobertura,
            Exclusoes = exclusoes,
            CondicaoUsada = condicaoDominante,
        };
        await _garantias.AddAsync(g, ct);
        await _garantias.SaveAsync(ct);
        return g.Slug;
    }

    /// <summary>
    /// Sprint 128: identifica a CondicaoArtigo que ditou o período da garantia (a do item
    /// com o Max das dias). Vendas sem items devolvem <see cref="CondicaoArtigo.NaoAplicavel"/>.
    /// </summary>
    public static CondicaoArtigo ResolveCondicaoDominante(Venda venda, Tenant? tenant)
    {
        if (venda.Items is null || venda.Items.Count == 0) return CondicaoArtigo.NaoAplicavel;
        var novo = tenant?.GarantiaVendaDiasDefault ?? 1095;
        var openBox = tenant?.GarantiaVendaOpenBoxDias ?? 730;
        var recond = tenant?.GarantiaVendaRecondicionadoDias ?? 540;
        var usado = tenant?.GarantiaVendaUsadoDias ?? 540;
        return venda.Items
            .Select(it => (cond: it.Condicao, dias: DiasParaCondicao(it.Condicao, novo, openBox, recond, usado)))
            .OrderByDescending(t => t.dias)
            .First().cond;
    }

    /// <summary>
    /// Sprint 127: período de garantia de uma Venda em função das condições dos items — o MAIOR
    /// período entre as condições presentes (favorável ao consumidor, DL 84/2021).
    /// </summary>
    public static int ResolveGarantiaDiasFromItems(Venda venda, Tenant? tenant)
    {
        var defaultDias = tenant?.GarantiaVendaDiasDefault ?? 1095;
        var openBox = tenant?.GarantiaVendaOpenBoxDias ?? 730;
        var recondicionado = tenant?.GarantiaVendaRecondicionadoDias ?? 540;
        var usado = tenant?.GarantiaVendaUsadoDias ?? 540;

        var items = venda.Items;
        if (items is null || items.Count == 0) return defaultDias;
        return items.Max(it => DiasParaCondicao(it.Condicao, defaultDias, openBox, recondicionado, usado));
    }

    public static int DiasParaCondicao(CondicaoArtigo condicao, int novoDias, int openBoxDias, int recondicionadoDias, int usadoDias) => condicao switch
    {
        CondicaoArtigo.Novo => novoDias,
        CondicaoArtigo.OpenBox => openBoxDias,
        CondicaoArtigo.Recondicionado => recondicionadoDias,
        CondicaoArtigo.Usado => usadoDias,
        _ => novoDias, // NaoAplicavel — assume novo, é o caso mais comum (acessórios, peças)
    };

    public async Task<byte[]> ExportCsvAsync(DateTime? fromUtc, DateTime? toUtc, CancellationToken ct = default)
    {
        var (rows, _) = await _vendas.SearchAsync(new VendaFiltro(fromUtc, toUtc, Estado: VendaEstado.Entregue, Atividade: null), 1, 5000, ct); // export: loja e trading
        var csv = new CsvBuilder();
        csv.Row("numero", "data", "tipo", "cliente_nome", "cliente_nif", "total_eur", "iva_eur", "iva_a_pagar_eur",
            "lucro_eur", "metodo_pagamento", "fatura_numero", "fatura_data", "notas");
        foreach (var v in rows)
        {
            var calc = v.Items.Select(Calcular).ToList();
            csv.Row(
                v.Numero,
                v.Data.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                v.Tipo.ToString(),
                v.Cliente?.Nome ?? "",
                v.Cliente?.Nif ?? "",
                (v.TotalCents / 100m).ToString("0.00", CultureInfo.InvariantCulture),
                IvaEngine.Euros(calc.Sum(c => c.IvaDaVenda)).ToString("0.00", CultureInfo.InvariantCulture),
                IvaEngine.Euros(calc.Sum(c => c.IvaAPagarEstado)).ToString("0.00", CultureInfo.InvariantCulture),
                IvaEngine.Euros(calc.Sum(c => c.Lucro)).ToString("0.00", CultureInfo.InvariantCulture),
                v.PaymentMethod.ToString(),
                v.InvoiceNumber ?? "",
                v.InvoiceEmittedAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
                v.Notas ?? "");
        }
        return csv.ToUtf8WithBom();
    }

    private static VendaDto ToDto(Venda venda, string? garantiaSlug = null)
    {
        var cliente = venda.Cliente is null || venda.ClienteId is null
            ? null
            : new VendaClienteResumo(venda.Cliente.Id, venda.Cliente.Nome, venda.Cliente.Telefone ?? string.Empty, venda.Cliente.Nif,
                venda.Cliente.NomeFaturacao, venda.Cliente.Morada, venda.Cliente.CodigoPostal, venda.Cliente.Localidade);
        var items = venda.Items.OrderBy(i => i.Ordem).ThenBy(i => i.CreatedAt).Select(i =>
        {
            var c = Calcular(i, venda.ForaApuramento);
            return new VendaItemDto(i.Id, i.CompraLinhaId, i.Descricao, i.Quantidade, i.PrecoUnitarioCents, i.DescontoCents,
                i.IvaRate, i.TotalCents, CalculateIvaCents(i, venda.ForaApuramento), i.Imei, i.CustoUnitarioPago, i.TaxaIvaCompra,
                c.CustoDasPecas, c.IvaAPagarEstado, c.Lucro, i.Encomenda, i.EncomendaNota, i.PorFora, i.PorForaCents, i.PortesUnitario, i.RegimeMargem);
        }).ToList();

        return new VendaDto(
            venda.Id, venda.Numero, venda.Tipo, venda.Estado, venda.Data, venda.CreatedAt, cliente,
            venda.Equipamento, venda.Problema, venda.TotalCents, venda.IvaCents,
            items.Sum(i => i.IvaAPagarEstado), items.Sum(i => i.Lucro),
            venda.PaymentMethod, venda.InvoiceNumber, venda.InvoiceEmittedAt,
            venda.Estado == VendaEstado.Entregue && venda.InvoiceNumber is null && !venda.ForaApuramento && venda.Items.Any(i => !i.PorFora),
            venda.Notas, items, venda.PublicSlug, venda.PrevistoPara, garantiaSlug, venda.FaturaPdfPath is not null,
            venda.MoloniDocumentoTipo, venda.MoloniReciboNumero, venda.MoloniOrcamentoNumero,
            venda.MoloniDocumentoTipo is null ? null : venda.MoloniDocumentoTipo is "invoiceReceipt" or "simplifiedInvoice" || venda.MoloniReciboId is not null,
            venda.Atividade,
            venda.ForaApuramento,
            venda.ForaApuramentoMotivo,
            venda.PorReceber,
            venda.RecebidoEm,
            venda.AdiantamentoCents,
            venda.AdiantamentoRecebidoEm,
            venda.AdiantamentoFatura);
    }

    private static string? Clean(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        return t.Length > max ? t[..max] : t;
    }
}
