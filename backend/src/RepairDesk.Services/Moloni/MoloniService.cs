using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using RepairDesk.Common.Helpers;
using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Entities;
using RepairDesk.Core.Enums;
using RepairDesk.Core.Exceptions;
using RepairDesk.Services.Vendas;

namespace RepairDesk.Services.Moloni;

/// <summary>Referências do Moloni ON guardadas por tenant (JSON em <c>Tenant.MoloniConfigJson</c>).</summary>
public sealed class MoloniConfig
{
    public int SerieServico { get; set; }
    public int SerieReparacao { get; set; }
    public int SerieProduto { get; set; }
    public int ClienteConsumidorFinalId { get; set; }
    public int UnidadeId { get; set; }
    public int CategoriaId { get; set; }
    public int? ProdutoServicoId { get; set; }
    public int? ProdutoArtigoId { get; set; }
    /// <summary>Sprint 663: genéricos já recriados sem «Mender» na referência/nome.</summary>
    public bool GenericosSemMarca { get; set; }
    /// <summary>Taxa de IVA em % (ex.: "23") → taxId.</summary>
    public Dictionary<string, int> Impostos { get; set; } = new();
    /// <summary>Nome do método de pagamento (minúsculas) → paymentMethodId.</summary>
    public Dictionary<string, int> MetodosPagamento { get; set; } = new();
}

/// <summary>Sprint 587: <paramref name="AtivaNaAt"/> — série comunicada e ativa na AT (null = o Moloni não disse).</summary>
public sealed record MoloniSerieDto(int Id, string Nome, bool Predefinida, bool? AtivaNaAt = null);

public sealed record MoloniEstadoDto(
    bool Configurado,
    int? CompanyId,
    IReadOnlyList<MoloniSerieDto> Series,
    int? SerieServico,
    int? SerieReparacao,
    int? SerieProduto);

public sealed record MoloniConfigurarRequest(string? ApiKey, int? SerieServico = null, int? SerieReparacao = null, int? SerieProduto = null);

/// <summary>O ecrã envia o nome ("FaturaRecibo"); a API não tem conversor global de enums em texto.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MoloniDocumento>))]
public enum MoloniDocumento
{
    /// <summary>Fatura: fica por pagar até se registar o recibo.</summary>
    Fatura,
    /// <summary>Fatura-recibo: paga na hora.</summary>
    FaturaRecibo,
    /// <summary>
    /// Sprint 686: fatura simplificada (FS) — paga na hora e com os preços das linhas COM IVA incluído (CIVA art. 40.º
    /// n.º 2 c)). Só para consumidor final: bens a retalho até 1000 € (sem IVA) ou, havendo serviços, até 100 €.
    /// </summary>
    FaturaSimplificada,
}

/// <summary>Sprint 571: dados da fatura "com NIF" — o que o cliente pede no momento (nome e morada fiscais).</summary>
public sealed record MoloniDadosFiscais(string Nif, string Nome, string Morada, string CodigoPostal, string Localidade);

public sealed record MoloniEmitirRequest(
    MoloniDocumento Tipo,
    int? SerieId = null,
    PaymentMethod? PaymentMethod = null,
    int VencimentoDias = 0,
    /// <summary>Obrigatório quando há linhas a 0% (ex.: "M40" autoliquidação).</summary>
    string? MotivoIsencao = null,
    string? Notas = null,
    /// <summary>Sprint 571: true = fatura sem NIF (consumidor final), mesmo que o cliente tenha NIF.</summary>
    bool SemNif = false,
    /// <summary>Sprint 571: fatura com NIF — atualiza o cliente (ou cria-o) e o cliente do Moloni.</summary>
    MoloniDadosFiscais? ComNif = null);

/// <summary>22/12: uma linha como vai na fatura (preço e total COM IVA, como o cliente paga).</summary>
public sealed record MoloniPreviaLinhaDto(string Descricao, int Quantidade, decimal PrecoUnitario, decimal Desconto, decimal Taxa,
    string? MotivoIsencao, decimal Total);

/// <summary>
/// 22/12: o que a fatura vai levar, montado com as mesmas regras da emissão mas sem falar com o Moloni nem gravar nada —
/// para rever antes de emitir (uma fatura emitida só se corrige anulando, e fica na AT).
/// </summary>
public sealed record MoloniPreviaDto(string Documento, string ClienteNome, string? Nif, string? Morada, string? CodigoPostal,
    string? Localidade, IReadOnlyList<MoloniPreviaLinhaDto> Linhas, decimal Base, decimal Iva, decimal Total,
    string? Pagamento, string? Notas, IReadOnlyList<string> Avisos);

public sealed record MoloniReciboRequest(PaymentMethod? PaymentMethod = null);

public sealed record MoloniAnularRequest(string Motivo);

public sealed record MoloniOrcamentoRequest(int? SerieId = null, int ValidadeDias = 30, string? MotivoIsencao = null);

public interface IMoloniService
{
    Task<bool> ConfiguradoAsync(CancellationToken ct = default);
    Task<MoloniEstadoDto> EstadoAsync(CancellationToken ct = default);
    Task<MoloniEstadoDto> ConfigurarAsync(MoloniConfigurarRequest req, CancellationToken ct = default);
    Task RemoverAsync(CancellationToken ct = default);
    Task<VendaDto> EmitirAsync(Guid vendaId, MoloniEmitirRequest req, CancellationToken ct = default);
    /// <summary>22/12: a fatura que <see cref="EmitirAsync"/> emitiria com este pedido — não emite nem grava.</summary>
    Task<MoloniPreviaDto> PreVisualizarAsync(Guid vendaId, MoloniEmitirRequest req, CancellationToken ct = default);
    Task<VendaDto> ReciboAsync(Guid vendaId, MoloniReciboRequest req, CancellationToken ct = default);
    Task<VendaDto> AnularAsync(Guid vendaId, MoloniAnularRequest req, CancellationToken ct = default);
    Task<VendaDto> OrcamentoAsync(Guid vendaId, MoloniOrcamentoRequest req, CancellationToken ct = default);
    /// <summary>PDF de um documento da venda, pedido ao Moloni: "fatura", "recibo" ou "orcamento".</summary>
    Task<(byte[] Pdf, string Nome)> PdfAsync(Guid vendaId, string documento, CancellationToken ct = default);
    /// <summary>Cria/atualiza o cliente no Moloni ON (sem efeito se a ligação não estiver configurada).</summary>
    Task SincronizarClienteAsync(Guid clienteId, CancellationToken ct = default);
}

/// <summary>
/// Sprint 567: o Mender emite os documentos fiscais no Moloni ON (fatura, fatura-recibo, recibo, orçamento,
/// anulação). Regras de segurança:
/// <list type="bullet">
/// <item>Cada documento nasce em rascunho; só é finalizado (e comunicado à AT) se o total do Moloni bater com o da venda.
/// Se não bater, o rascunho é apagado e nada fica emitido.</item>
/// <item>Linhas a 0% exigem motivo de isenção explícito — nunca se assume.</item>
/// <item>Anular segue a ordem que o Moloni exige: primeiro o recibo, depois a fatura.</item>
/// <item>Consumidor final = cliente predefinido do Moloni (nunca se cria).</item>
/// </list>
/// </summary>
public partial class MoloniService : IMoloniService
{
    private const decimal ToleranciaTotal = 0.02m;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IMoloniClient _client;
    private readonly ITenantRepository _tenants;
    private readonly ITenantContext _tenant;
    private readonly ISecretProtector _secrets;
    private readonly IVendaRepository _vendas;
    private readonly IVendaService _vendaService;
    private readonly IVendaFaturaService _faturas;
    private readonly IClienteRepository _clientes;
    private readonly IArtigoRepository _artigos;
    private readonly IAuditLogger _audit;
    private readonly ILogger<MoloniService> _logger;

    public MoloniService(IMoloniClient client, ITenantRepository tenants, ITenantContext tenant, ISecretProtector secrets,
        IVendaRepository vendas, IVendaService vendaService, IVendaFaturaService faturas, IClienteRepository clientes,
        IArtigoRepository artigos, IAuditLogger audit, ILogger<MoloniService> logger)
    {
        _client = client;
        _tenants = tenants;
        _tenant = tenant;
        _secrets = secrets;
        _vendas = vendas;
        _vendaService = vendaService;
        _faturas = faturas;
        _clientes = clientes;
        _artigos = artigos;
        _audit = audit;
        _logger = logger;
    }

    // ---------- configuração ----------

    public async Task<bool> ConfiguradoAsync(CancellationToken ct = default)
        => await TenantAsync(ct) is { MoloniApiKeyCipherText: not null, MoloniCompanyId: not null, MoloniConfigJson: not null };

    public async Task<MoloniEstadoDto> EstadoAsync(CancellationToken ct = default)
    {
        var t = await TenantAsync(ct);
        if (t?.MoloniApiKeyCipherText is null || t.MoloniCompanyId is not { } companyId || t.MoloniConfigJson is null)
            return new MoloniEstadoDto(false, null, [], null, null, null);
        var cfg = Config(t);
        var series = await SeriesAsync(_secrets.Unprotect(t.MoloniApiKeyCipherText), companyId, ct);
        return new MoloniEstadoDto(true, companyId, series, cfg.SerieServico, cfg.SerieReparacao, cfg.SerieProduto);
    }

    public async Task<MoloniEstadoDto> ConfigurarAsync(MoloniConfigurarRequest req, CancellationToken ct = default)
    {
        var t = await TenantAsync(ct) ?? throw new ForbiddenException("tenant_required", "Sem tenant no contexto.");
        var key = req.ApiKey?.Trim();
        if (string.IsNullOrEmpty(key))
            key = t.MoloniApiKeyCipherText is { } c ? _secrets.Unprotect(c)
                : throw new ValidationException("chave_obrigatoria", "Cola a chave da API do Moloni ON (começa por \"apik:\").");
        if (!key.StartsWith("apik:", StringComparison.Ordinal))
            throw new ValidationException("chave_invalida", "A chave da API do Moloni ON começa por \"apik:\".");

        var me = await _client.ExecutarAsync(key, "{ me { errors { field msg } data { userCompanies { companyId } } } }", null, "me", ct);
        var empresas = me?["userCompanies"]?.AsArray().Select(c => c!["companyId"]!.GetValue<int>()).ToList() ?? [];
        if (empresas.Count == 0) throw new ValidationException("sem_empresa", "Esta chave não tem acesso a nenhuma empresa no Moloni ON.");
        var companyId = t.MoloniCompanyId is { } atual && empresas.Contains(atual) ? atual : empresas[0];

        var series = await SeriesAsync(key, companyId, ct); // também confirma que o módulo de API está ativo
        var cfg = t.MoloniConfigJson is null ? new MoloniConfig() : Config(t);
        int Serie(int? pedido, int atual, Func<MoloniSerieDto?> omissao)
        {
            if (pedido is { } p)
                return series.Any(s => s.Id == p) ? p : throw new ValidationException("serie_invalida", "Essa série não existe no Moloni ON.");
            return series.Any(s => s.Id == atual) ? atual : omissao()?.Id ?? series[0].Id;
        }
        // Sprint 587: por omissão só séries que podem emitir (ativas na AT).
        MoloniSerieDto? PorNome(string nome) => series.FirstOrDefault(s => s.AtivaNaAt != false && s.Nome.Equals(nome, StringComparison.OrdinalIgnoreCase));
        var predefinida = series.FirstOrDefault(s => s.Predefinida && s.AtivaNaAt != false) ?? series.FirstOrDefault(s => s.AtivaNaAt != false) ?? series[0];
        cfg.SerieServico = Serie(req.SerieServico, cfg.SerieServico, () => predefinida);
        cfg.SerieReparacao = Serie(req.SerieReparacao, cfg.SerieReparacao, () => PorNome("REPARACAO") ?? predefinida);
        cfg.SerieProduto = Serie(req.SerieProduto, cfg.SerieProduto, () => PorNome("REPARACAO") ?? predefinida);

        var impostos = await _client.ExecutarAsync(key, "query($c:Int!){ taxes(companyId:$c) { errors { field msg } data { taxId value type } } }", new { c = companyId }, "taxes", ct);
        cfg.Impostos = impostos!.AsArray().Where(x => x!["type"]?.GetValue<int>() == 1)
            .GroupBy(x => ((int)x!["value"]!.GetValue<decimal>()).ToString(CultureInfo.InvariantCulture))
            .ToDictionary(g => g.Key, g => g.First()!["taxId"]!.GetValue<int>());
        var metodos = await _client.ExecutarAsync(key, "query($c:Int!){ paymentMethods(companyId:$c) { errors { field msg } data { paymentMethodId name } } }", new { c = companyId }, "paymentMethods", ct);
        cfg.MetodosPagamento = metodos!.AsArray().GroupBy(x => Normalizar(x!["name"]!.GetValue<string>()))
            .ToDictionary(g => g.Key, g => g.First()!["paymentMethodId"]!.GetValue<int>());
        var unidades = await _client.ExecutarAsync(key, "query($c:Int!){ measurementUnits(companyId:$c) { errors { field msg } data { measurementUnitId abbreviation } } }", new { c = companyId }, "measurementUnits", ct);
        cfg.UnidadeId = unidades!.AsArray().FirstOrDefault(u => u!["abbreviation"]?.GetValue<string>() == "un")?["measurementUnitId"]?.GetValue<int>()
            ?? unidades!.AsArray()[0]!["measurementUnitId"]!.GetValue<int>();
        var categorias = await _client.ExecutarAsync(key, "query($c:Int!){ productCategories(companyId:$c) { errors { field msg } data { productCategoryId } } }", new { c = companyId }, "productCategories", ct);
        cfg.CategoriaId = categorias!.AsArray()[0]!["productCategoryId"]!.GetValue<int>();
        var consumidor = await _client.ExecutarAsync(key,
            "query($c:Int!){ customers(companyId:$c, options:{ filter:[{field:isDefault, comparison:eq, value:\"1\"}] }) { errors { field msg } data { customerId } } }",
            new { c = companyId }, "customers", ct);
        cfg.ClienteConsumidorFinalId = consumidor!.AsArray().FirstOrDefault()?["customerId"]?.GetValue<int>()
            ?? throw new MoloniException("não encontrei o cliente \"Consumidor final\" (predefinido).");

        t.MoloniApiKeyCipherText = _secrets.Protect(key);
        t.MoloniCompanyId = companyId;
        t.MoloniConfigJson = JsonSerializer.Serialize(cfg, Json);
        await _tenants.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Tenant), t.Id, new { operation = "moloni_configurar", companyId }, ct: ct);
        return new MoloniEstadoDto(true, companyId, series, cfg.SerieServico, cfg.SerieReparacao, cfg.SerieProduto);
    }

    public async Task RemoverAsync(CancellationToken ct = default)
    {
        var t = await TenantAsync(ct) ?? throw new ForbiddenException("tenant_required", "Sem tenant no contexto.");
        t.MoloniApiKeyCipherText = null;
        t.MoloniCompanyId = null;
        t.MoloniConfigJson = null;
        await _tenants.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Tenant), t.Id, new { operation = "moloni_remover" }, ct: ct);
    }

    // ---------- documentos ----------

    public async Task<VendaDto> EmitirAsync(Guid vendaId, MoloniEmitirRequest req, CancellationToken ct = default)
    {
        var (t, key, companyId, cfg) = await ContextoAsync(ct);
        var venda = await _vendas.FindByIdWithItemsAsync(vendaId, ct) ?? throw new NotFoundException("Venda", vendaId);
        if (venda.Estado != VendaEstado.Entregue)
            throw new ValidationException("venda_nao_entregue", "Marca a venda como entregue antes de emitir a fatura (ou emite um orçamento).");
        if (venda.InvoiceNumber is not null || venda.MoloniDocumentoId is not null)
            throw new ConflictException("ja_tem_fatura", $"Esta venda já tem a fatura {venda.InvoiceNumber}. Anula-a primeiro se for para emitir outra.");
        if (!venda.Items.Any(i => !i.PorFora)) throw new ValidationException("venda_sem_linhas", "A venda não tem linhas para faturar (as «por fora» não vão à fatura).");
        if (req.VencimentoDias is < 0 or > 365) throw new ValidationException("vencimento_invalido", "Prazo de vencimento entre 0 e 365 dias.");

        var serie = req.SerieId ?? SeriePorTipo(cfg, venda.Tipo);
        var nomeSerie = await GarantirSerieNaAtAsync(key, companyId, serie, ct);
        var customerId = await ClienteDaFaturaAsync(key, companyId, cfg, venda, req, ct);
        var produtos = await LinhasAsync(key, companyId, cfg, t, venda, req.MotivoIsencao, ct);
        var agora = DateTime.UtcNow;
        var totalVenda = venda.Items.Where(i => !i.PorFora).Sum(i => i.TotalCents) / 100m; // Sprint 642: só o faturado
        var fatura = req.Tipo == MoloniDocumento.Fatura;
        var simplificada = req.Tipo == MoloniDocumento.FaturaSimplificada;
        if (simplificada)
        {
            // CIVA art. 40.º n.º 1: retalhista a não sujeitos passivos até 1000 €; outras (serviços) até 100 € — sem IVA.
            var baseSemIva = venda.Items.Where(i => !i.PorFora).Sum(i => i.TotalCents / 100m / (1 + i.IvaRate / 100m));
            var temServicos = venda.Tipo != VendaTipo.Produto || venda.Items.Any(i => !i.PorFora && i.CompraLinhaId is null);
            var limite = temServicos ? 100m : 1000m;
            if (baseSemIva > limite)
                throw new ValidationException("fs_limite",
                    $"A fatura simplificada só pode ir até {limite:0} € sem IVA ({(temServicos ? "há serviços na venda" : "venda de bens a retalho")}). Esta tem {baseSemIva:0.00} €: emite fatura-recibo.");
        }
        var apiCode = fatura ? "invoice" : simplificada ? "simplifiedInvoice" : "invoiceReceipt";
        var metodo = fatura ? (int?)null : await MetodoPagamentoAsync(key, companyId, cfg, t, req.PaymentMethod ?? venda.PaymentMethod, ct);

        var dados = new Dictionary<string, object?>
        {
            ["documentSetId"] = serie,
            ["customerId"] = customerId,
            ["date"] = agora.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            ["expirationDate"] = agora.AddDays(fatura ? req.VencimentoDias : 0).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["status"] = 0,
            ["notes"] = Limpar(req.Notas, 1000),
            ["products"] = produtos,
        };
        if (!fatura) dados["payments"] = new[] { Pagamento(metodo!.Value, totalVenda, agora) };

        var tipoBase = fatura ? "Invoice" : simplificada ? "SimplifiedInvoice" : "InvoiceReceipt";
        var (documentId, totalMoloni) = await CriarRascunhoAsync(key, companyId, apiCode, tipoBase + "Insert", dados, ct, nomeSerie);
        await GarantirTotalAsync(key, companyId, apiCode, documentId, totalMoloni, totalVenda, ct);

        var final = new Dictionary<string, object?> { ["documentId"] = documentId, ["status"] = 1 };
        if (!fatura) final["payments"] = new[] { Pagamento(metodo!.Value, totalMoloni, agora) };
        var (numero, serieNome) = await FinalizarAsync(key, companyId, apiCode, tipoBase + "Update", final, ct);

        venda.MoloniDocumentoTipo = apiCode;
        venda.MoloniDocumentoId = documentId;
        if (!fatura && req.PaymentMethod is { } pm) venda.PaymentMethod = pm;
        await _vendas.SaveAsync(ct);
        var invoiceNumber = $"{(fatura ? "FT" : simplificada ? "FS" : "FR")} {serieNome}/{numero}";
        await _vendaService.RegistarFaturaAsync(venda.Id, new RegistarFaturaRequest(invoiceNumber, agora), ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Venda), venda.Id,
            new { operation = "moloni_emitir", documento = apiCode, invoiceNumber, documentId, totalMoloni }, ct: ct);

        await GuardarPdfAsync(key, companyId, apiCode, documentId, venda.Id, ct);
        return await _vendaService.GetAsync(venda.Id, ct);
    }

    public async Task<MoloniPreviaDto> PreVisualizarAsync(Guid vendaId, MoloniEmitirRequest req, CancellationToken ct = default)
    {
        var venda = await _vendas.FindByIdWithItemsAsync(vendaId, ct) ?? throw new NotFoundException("Venda", vendaId);
        var avisos = new List<string>();
        if (venda.InvoiceNumber is not null) avisos.Add($"Esta venda já tem a fatura {venda.InvoiceNumber}.");

        // Cliente — as mesmas regras de ClienteDaFaturaAsync / ClienteMoloniAsync.
        string nome = "Consumidor final";
        string? nif = null, morada = null, cp = null, localidade = null;
        if (!req.SemNif && req.ComNif is { } f)
        {
            try { (nif, nome, morada, cp, localidade) = ValidarDadosFiscais(f); }
            catch (ValidationException ex)
            {
                avisos.Add($"Dados fiscais: {ex.Message}");
                (nif, nome, morada, cp, localidade) = (f.Nif, f.Nome, f.Morada, f.CodigoPostal, f.Localidade);
            }
        }
        else if (!req.SemNif && venda.Cliente is { } c && NifLimpo(c.Nif) is not null)
        {
            (nif, nome, morada, cp, localidade) = (c.Nif, string.IsNullOrWhiteSpace(c.NomeFaturacao) ? c.Nome : c.NomeFaturacao, c.Morada, c.CodigoPostal, c.Localidade);
        }

        var motivo = Limpar(req.MotivoIsencao, 10)?.ToUpperInvariant();
        var linhas = new List<MoloniPreviaLinhaDto>();
        foreach (var item in venda.Items.Where(i => !i.PorFora).OrderBy(i => i.Ordem).ThenBy(i => i.CreatedAt))
        {
            var taxa = item.RegimeMargem ? 0m : item.IvaRate;
            var isencao = item.RegimeMargem ? MotivoMargem : taxa > 0 ? null : motivo;
            if (taxa == 0 && isencao is null) avisos.Add($"«{item.Descricao}» está a 0% e falta o motivo de isenção — a emissão vai falhar.");
            linhas.Add(new MoloniPreviaLinhaDto(TextoFatura(item.Descricao, 200), item.Quantidade, item.PrecoUnitarioCents / 100m,
                item.DescontoCents / 100m, taxa, isencao, item.TotalCents / 100m));
        }
        if (linhas.Count == 0) avisos.Add("A venda não tem linhas para faturar.");

        var total = linhas.Sum(l => l.Total);
        var baseTotal = linhas.GroupBy(l => l.Taxa).Sum(g => Math.Round(g.Sum(l => l.Total) / (1 + g.Key / 100m), 2, MidpointRounding.AwayFromZero));
        var documento = req.Tipo switch
        {
            MoloniDocumento.Fatura => "Fatura",
            MoloniDocumento.FaturaSimplificada => "Fatura simplificada",
            _ => "Fatura-recibo",
        };
        var pagamento = req.Tipo == MoloniDocumento.Fatura ? null : NomePagamento(req.PaymentMethod ?? venda.PaymentMethod);
        return new MoloniPreviaDto(documento, nome, nif, morada, cp, localidade, linhas, baseTotal, total - baseTotal, total,
            pagamento, Limpar(req.Notas, 1000), avisos);
    }

    public async Task<VendaDto> ReciboAsync(Guid vendaId, MoloniReciboRequest req, CancellationToken ct = default)
    {
        var (t, key, companyId, cfg) = await ContextoAsync(ct);
        var venda = await _vendas.FindByIdWithItemsAsync(vendaId, ct) ?? throw new NotFoundException("Venda", vendaId);
        if (venda.MoloniDocumentoTipo != "invoice" || venda.MoloniDocumentoId is not { } faturaId)
            throw new ValidationException("sem_fatura_por_pagar", "Esta venda não tem uma fatura (por pagar) emitida pelo Mender.");
        if (venda.MoloniReciboId is not null)
            throw new ConflictException("ja_paga", $"Esta fatura já tem o recibo {venda.MoloniReciboNumero}.");

        var inv = await _client.ExecutarAsync(key,
            "query($c:Int!,$d:Int!){ invoice(companyId:$c, documentId:$d) { errors { field msg } data { totalValue documentSetId customerId remainingReconciledValue nullified } } }",
            new { c = companyId, d = faturaId }, "invoice", ct);
        if (inv?["nullified"]?.GetValue<bool>() == true) throw new ConflictException("fatura_anulada", "A fatura está anulada no Moloni ON.");
        var valor = inv?["remainingReconciledValue"] is JsonValue rv && rv.TryGetValue<decimal>(out var resto) && resto > 0 ? resto : inv!["totalValue"]!.GetValue<decimal>();
        var metodo = await MetodoPagamentoAsync(key, companyId, cfg, t, req.PaymentMethod ?? venda.PaymentMethod, ct);
        var agora = DateTime.UtcNow;

        var recibo = await _client.ExecutarAsync(key,
            "mutation($c:Int!,$d:ReceiptInsert!){ receiptCreate(companyId:$c, data:$d) { errors { field msg } data { documentId number documentSetName totalValue } } }",
            new
            {
                c = companyId,
                d = new
                {
                    documentSetId = inv!["documentSetId"]!.GetValue<int>(),
                    customerId = inv["customerId"]!.GetValue<int>(),
                    date = agora.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
                    totalValue = valor,
                    relatedWith = new[] { new { relatedDocumentId = faturaId, value = valor } },
                    payments = new[] { Pagamento(metodo, valor, agora) },
                    status = 1,
                },
            }, "receiptCreate", ct);

        venda.MoloniReciboId = recibo!["documentId"]!.GetValue<int>();
        venda.MoloniReciboNumero = $"RC {recibo["documentSetName"]!.GetValue<string>()}/{recibo["number"]!.GetValue<int>()}";
        if (req.PaymentMethod is { } pm) venda.PaymentMethod = pm;
        // 20/11: o recibo é o pagamento — sai das cobranças (antes ficava «por receber» com a fatura já paga).
        if (venda.PorReceber) { venda.PorReceber = false; venda.RecebidoEm = DateTime.UtcNow; }
        await _vendas.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Venda), venda.Id,
            new { operation = "moloni_recibo", venda.MoloniReciboNumero, valor }, ct: ct);
        return await _vendaService.GetAsync(venda.Id, ct);
    }

    public async Task<VendaDto> AnularAsync(Guid vendaId, MoloniAnularRequest req, CancellationToken ct = default)
    {
        var (_, key, companyId, _) = await ContextoAsync(ct);
        var motivo = Limpar(req.Motivo, 200);
        if (motivo is null || motivo.Length < 5)
            throw new ValidationException("motivo_obrigatorio", "Escreve o motivo da anulação (fica registado na AT).");
        var venda = await _vendas.FindByIdWithItemsAsync(vendaId, ct) ?? throw new NotFoundException("Venda", vendaId);
        if (venda.MoloniDocumentoId is not { } documentId || venda.MoloniDocumentoTipo is not { } apiCode)
            throw new ValidationException("sem_documento_moloni", "Esta venda não tem documento emitido pelo Mender no Moloni ON.");

        var anulados = new List<string>();
        // O Moloni não anula uma fatura usada num recibo — o recibo vai primeiro.
        if (venda.MoloniReciboId is { } reciboId)
        {
            await NullifyAsync(key, companyId, "receipt", reciboId, motivo, ct);
            anulados.Add(venda.MoloniReciboNumero ?? "recibo");
            venda.MoloniReciboId = null;
            venda.MoloniReciboNumero = null;
            await _vendas.SaveAsync(ct);
        }
        await NullifyAsync(key, companyId, apiCode, documentId, motivo, ct);
        anulados.Add(venda.InvoiceNumber ?? apiCode);

        venda.MoloniDocumentoId = null;
        venda.MoloniDocumentoTipo = null;
        venda.FaturaPdfPath = null;
        venda.FaturaPdfSha256 = null;
        await _vendas.SaveAsync(ct);
        await _vendaService.RegistarFaturaAsync(venda.Id, new RegistarFaturaRequest(null, null), ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Venda), venda.Id, new { operation = "moloni_anular", anulados, motivo }, ct: ct);
        return await _vendaService.GetAsync(venda.Id, ct);
    }

    public async Task<VendaDto> OrcamentoAsync(Guid vendaId, MoloniOrcamentoRequest req, CancellationToken ct = default)
    {
        var (t, key, companyId, cfg) = await ContextoAsync(ct);
        var venda = await _vendas.FindByIdWithItemsAsync(vendaId, ct) ?? throw new NotFoundException("Venda", vendaId);
        if (venda.Estado == VendaEstado.Cancelada) throw new ValidationException("venda_cancelada", "A venda está cancelada.");
        if (!venda.Items.Any(i => !i.PorFora)) throw new ValidationException("venda_sem_linhas", "A venda não tem linhas para faturar (as «por fora» não vão à fatura).");
        if (req.ValidadeDias is < 1 or > 365) throw new ValidationException("validade_invalida", "Validade do orçamento entre 1 e 365 dias.");

        var customerId = await ClienteMoloniAsync(key, companyId, cfg, venda.Cliente, ct);
        var produtos = await LinhasAsync(key, companyId, cfg, t, venda, req.MotivoIsencao, ct);
        var agora = DateTime.UtcNow;
        var dados = new Dictionary<string, object?>
        {
            ["documentSetId"] = req.SerieId ?? SeriePorTipo(cfg, venda.Tipo),
            ["customerId"] = customerId,
            ["date"] = agora.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            ["expirationDate"] = agora.AddDays(req.ValidadeDias).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["status"] = 0,
            ["products"] = produtos,
        };
        var (documentId, totalMoloni) = await CriarRascunhoAsync(key, companyId, "estimate", "EstimateInsert", dados, ct);
        await GarantirTotalAsync(key, companyId, "estimate", documentId, totalMoloni, venda.Items.Where(i => !i.PorFora).Sum(i => i.TotalCents) / 100m, ct);
        var (numero, serieNome) = await FinalizarAsync(key, companyId, "estimate", "EstimateUpdate",
            new Dictionary<string, object?> { ["documentId"] = documentId, ["status"] = 1 }, ct);

        venda.MoloniOrcamentoId = documentId;
        venda.MoloniOrcamentoNumero = $"OR {serieNome}/{numero}";
        await _vendas.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(Venda), venda.Id, new { operation = "moloni_orcamento", venda.MoloniOrcamentoNumero }, ct: ct);
        return await _vendaService.GetAsync(venda.Id, ct);
    }

    public async Task<(byte[] Pdf, string Nome)> PdfAsync(Guid vendaId, string documento, CancellationToken ct = default)
    {
        var (_, key, companyId, _) = await ContextoAsync(ct);
        var venda = await _vendas.FindByIdAsync(vendaId, ct) ?? throw new NotFoundException("Venda", vendaId);
        var (apiCode, id, nome) = documento switch
        {
            "fatura" => (venda.MoloniDocumentoTipo, venda.MoloniDocumentoId, venda.InvoiceNumber),
            "recibo" => ("receipt", venda.MoloniReciboId, venda.MoloniReciboNumero),
            "orcamento" => ("estimate", venda.MoloniOrcamentoId, venda.MoloniOrcamentoNumero),
            _ => throw new ValidationException("documento_invalido", "Documento: fatura, recibo ou orcamento."),
        };
        if (apiCode is null || id is not { } documentId) throw new NotFoundException("DocumentoMoloni", vendaId);
        var pdf = await ObterPdfAsync(key, companyId, apiCode, documentId, ct);
        var data = documento == "fatura" ? venda.InvoiceEmittedAt ?? venda.Data : venda.Data;
        var cliente = venda.Cliente is { } c ? (string.IsNullOrWhiteSpace(c.NomeFaturacao) ? c.Nome : c.NomeFaturacao) : null;
        return (pdf, RepairDesk.Services.Vendas.NomeDocumentoPdf.Criar(data, nome, cliente, documento));
    }

    public async Task SincronizarClienteAsync(Guid clienteId, CancellationToken ct = default)
    {
        var t = await TenantAsync(ct);
        if (t?.MoloniApiKeyCipherText is null || t.MoloniCompanyId is not { } companyId || t.MoloniConfigJson is null) return;
        var cliente = await _clientes.FindByIdAsync(clienteId, ct);
        // Sprint 571: sem NIF é consumidor final — não se cria cliente no Moloni (o nome é só para uso interno).
        if (cliente is null || NifLimpo(cliente.Nif) is null) return;
        var key = _secrets.Unprotect(t.MoloniApiKeyCipherText);
        var cfg = Config(t);
        if (cliente.MoloniCustomerId is { } id)
        {
            await AtualizarClienteMoloniAsync(key, companyId, id, cliente, ct);
        }
        else
        {
            await ClienteMoloniAsync(key, companyId, cfg, cliente, ct);
            await _clientes.SaveAsync(ct);
        }
    }

    // ---------- peças ----------

    private async Task<Tenant?> TenantAsync(CancellationToken ct)
        => _tenant.TenantId is { } id ? await _tenants.FindByIdAsync(id, ct) : null;

    private async Task<(Tenant T, string Key, int CompanyId, MoloniConfig Cfg)> ContextoAsync(CancellationToken ct)
    {
        var t = await TenantAsync(ct);
        if (t?.MoloniApiKeyCipherText is null || t.MoloniCompanyId is not { } companyId || t.MoloniConfigJson is null)
            throw new ValidationException("moloni_nao_configurado", "Liga primeiro o Moloni ON em Definições → Moloni ON.");
        return (t, _secrets.Unprotect(t.MoloniApiKeyCipherText), companyId, Config(t));
    }

    private static MoloniConfig Config(Tenant t) => JsonSerializer.Deserialize<MoloniConfig>(t.MoloniConfigJson!, Json) ?? new MoloniConfig();

    private async Task GuardarConfigAsync(Tenant t, MoloniConfig cfg, CancellationToken ct)
    {
        t.MoloniConfigJson = JsonSerializer.Serialize(cfg, Json);
        await _tenants.SaveAsync(ct);
    }

    /// <summary>
    /// Sprint 587: uma série que não está comunicada à AT não emite ("Can't use this document set because it is not
    /// setup for AT"). Avisa-se antes, em português, com a saída (outra série ou comunicá-la no Moloni ON).
    /// </summary>
    private async Task<string?> GarantirSerieNaAtAsync(string key, int companyId, int serieId, CancellationToken ct)
    {
        var serie = (await SeriesAsync(key, companyId, ct)).FirstOrDefault(s => s.Id == serieId);
        if (serie?.AtivaNaAt == false) throw SerieSemAt(serie.Nome);
        return serie?.Nome;
    }

    private static ValidationException SerieSemAt(string? nome, string? tipoDoc = null) => new("serie_sem_at",
        // 18/11: dizer QUAL série e PARA QUE documento — a mesma série pode estar comunicada para «Fatura» e não para
        // «Fatura-recibo» ou «Fatura simplificada» (cada tipo de documento comunica-se à parte na AT).
        $"A série {nome ?? "escolhida"} não está comunicada à AT para {tipoDoc ?? "este tipo de documento"} no Moloni ON, por isso o Moloni não a deixa emitir. " +
        $"Comunica-a em Moloni ON › Definições › Séries de documentos › {nome ?? "a série"} › {tipoDoc ?? "o tipo de documento"} (é um minuto), " +
        "ou carrega em «mudar» ao lado da série e escolhe uma já comunicada.");

    private static string NomeDocumento(string apiCode) => apiCode switch
    {
        "invoice" => "Fatura",
        "simplifiedInvoice" => "Fatura simplificada",
        "invoiceReceipt" => "Fatura-recibo",
        "estimate" => "Orçamento",
        _ => apiCode,
    };

    private async Task<IReadOnlyList<MoloniSerieDto>> SeriesAsync(string key, int companyId, CancellationToken ct)
    {
        try
        {
            // Sprint 587: com o estado de cada tipo de documento da série na AT (só "active" emite).
            var c = await _client.ExecutarAsync(key,
                "query($c:Int!){ documentSetsForDocument(companyId:$c, documentTypeId:1) { errors { field msg } data { documentSetId name isDefault documentTypes { documentTypeId at { state } } } } }",
                new { c = companyId }, "documentSetsForDocument", ct);
            var comAt = c?.AsArray().Select(s => new MoloniSerieDto(s!["documentSetId"]!.GetValue<int>(), s["name"]!.GetValue<string>(),
                s["isDefault"]?.GetValue<bool>() ?? false,
                s["documentTypes"] is JsonArray tipos
                    ? tipos.Any(x => x?["at"]?["state"]?.GetValue<string>() is "active")
                    : null)).ToList() ?? [];
            if (comAt.Count > 0) return comAt;
        }
        catch (MoloniException) { /* campos AT indisponíveis — segue sem eles */ }
        var d = await _client.ExecutarAsync(key,
            "query($c:Int!){ documentSetsForDocument(companyId:$c, documentTypeId:1) { errors { field msg } data { documentSetId name isDefault } } }",
            new { c = companyId }, "documentSetsForDocument", ct);
        var series = d?.AsArray().Select(s => new MoloniSerieDto(s!["documentSetId"]!.GetValue<int>(), s["name"]!.GetValue<string>(),
            s["isDefault"]?.GetValue<bool>() ?? false)).ToList() ?? [];
        if (series.Count == 0) throw new MoloniException("não há séries de faturas configuradas.");
        return series;
    }

    private static int SeriePorTipo(MoloniConfig cfg, VendaTipo tipo) => tipo switch
    {
        VendaTipo.Servico => cfg.SerieServico,
        VendaTipo.Reparacao => cfg.SerieReparacao,
        _ => cfg.SerieProduto,
    };

    /// <summary>
    /// Sprint 571: para quem sai a fatura. "Sem NIF" → consumidor final, mesmo que o cliente tenha NIF.
    /// "Com NIF" → os dados pedidos agora ficam no cliente do Mender (criado se a venda não tiver cliente; o nome
    /// interno mantém-se e o fiscal vai para NomeFaturacao) e no cliente do Moloni. Nada indicado → automático:
    /// cliente com NIF válido sai com NIF, sem NIF sai como consumidor final.
    /// </summary>
    private async Task<int> ClienteDaFaturaAsync(string key, int companyId, MoloniConfig cfg, Venda venda, MoloniEmitirRequest req, CancellationToken ct)
    {
        if (req.SemNif) return cfg.ClienteConsumidorFinalId;
        if (req.ComNif is not { } f) return await ClienteMoloniAsync(key, companyId, cfg, venda.Cliente, ct);

        var (nif, nome, morada, cp, localidade) = ValidarDadosFiscais(f);
        var cliente = venda.Cliente;
        var dono = await _clientes.FindByNifAsync(nif, ct);
        if (cliente is null)
        {
            cliente = dono;
            if (cliente is null)
            {
                cliente = new Cliente { Nome = nome };
                await _clientes.AddAsync(cliente, ct);
            }
            venda.ClienteId = cliente.Id;
            venda.Cliente = cliente;
        }
        else if (dono is not null && dono.Id != cliente.Id)
        {
            throw new ConflictException("nif_noutro_cliente", $"O NIF {nif} já está no cliente \"{dono.Nome}\". Escolhe esse cliente na venda.");
        }

        if (NifValidator.Normalize(cliente.Nif) != nif) cliente.MoloniCustomerId = null; // outro NIF → outro cliente no Moloni
        cliente.Nif = nif;
        cliente.NomeFaturacao = string.Equals(nome, cliente.Nome.Trim(), StringComparison.OrdinalIgnoreCase) ? null : nome;
        cliente.Morada = morada;
        cliente.CodigoPostal = cp;
        cliente.Localidade = localidade;

        // Ligado, encontrado pelo NIF ou criado: o Moloni fica com o nome e a morada pedidos agora.
        var id = await ClienteMoloniAsync(key, companyId, cfg, cliente, ct);
        await AtualizarClienteMoloniAsync(key, companyId, id, cliente, ct);
        await _clientes.SaveAsync(ct);
        return id;
    }

    /// <summary>
    /// Requisitos da fatura com NIF: NIF português válido, nome, morada, código postal (0000-000) e localidade.
    /// Público para o balcão validar antes de dar saída ao stock.
    /// </summary>
    public static (string Nif, string Nome, string Morada, string CodigoPostal, string Localidade) ValidarDadosFiscais(MoloniDadosFiscais f)
    {
        var nif = NifValidator.Normalize(f.Nif);
        if (!NifValidator.IsValid(nif)) throw new ValidationException("nif_invalido", "NIF inválido — verifica os 9 dígitos.");
        var nome = Limpar(f.Nome, 200);
        if (nome is null || nome.Length < 2) throw new ValidationException("nome_obrigatorio", "Indica o nome que vai na fatura.");
        var morada = Limpar(f.Morada, 200) ?? throw new ValidationException("morada_obrigatoria", "Indica a morada que vai na fatura.");
        var cp = f.CodigoPostal?.Trim() ?? string.Empty;
        if (!Regex.IsMatch(cp, @"^\d{4}-\d{3}$")) throw new ValidationException("codigo_postal_invalido", "Código postal no formato 0000-000.");
        var localidade = Limpar(f.Localidade, 100) ?? throw new ValidationException("localidade_obrigatoria", "Indica a localidade.");
        return (nif, nome, morada, cp, localidade);
    }

    /// <summary>Põe no cliente do Moloni o nome e a morada atuais (ex.: encontrado pelo NIF com dados antigos).</summary>
    private async Task AtualizarClienteMoloniAsync(string key, int companyId, int customerId, Cliente cliente, CancellationToken ct)
    {
        var dados = DadosCliente(cliente);
        dados["customerId"] = customerId;
        await _client.ExecutarAsync(key, "mutation($c:Int!,$d:CustomerUpdate!){ customerUpdate(companyId:$c, data:$d) { errors { field msg } data { customerId } } }",
            new { c = companyId, d = dados }, "customerUpdate", ct);
    }

    /// <summary>
    /// Sem cliente ou sem NIF válido → consumidor final (cliente predefinido; o nome no Mender é só interno).
    /// Com NIF → o ligado, o do mesmo NIF no Moloni, ou um novo.
    /// </summary>
    private async Task<int> ClienteMoloniAsync(string key, int companyId, MoloniConfig cfg, Cliente? cliente, CancellationToken ct)
    {
        var nif = NifLimpo(cliente?.Nif);
        if (cliente is null || nif is null) return cfg.ClienteConsumidorFinalId;
        if (cliente.MoloniCustomerId is { } ligado) return ligado;

        var encontrados = await _client.ExecutarAsync(key,
            "query($c:Int!,$v:String!){ customers(companyId:$c, options:{ filter:[{field:vat, comparison:eq, value:$v}] }) { errors { field msg } data { customerId } } }",
            new { c = companyId, v = nif.Value.Vat }, "customers", ct);
        if (encontrados?.AsArray().FirstOrDefault()?["customerId"]?.GetValue<int>() is { } existente)
        {
            cliente.MoloniCustomerId = existente;
            return existente;
        }

        var numero = (await _client.ExecutarAsync(key, "query($c:Int!){ customerNextNumber(companyId:$c) { errors { field msg } data } }",
            new { c = companyId }, "customerNextNumber", ct))?.ToString() ?? throw new MoloniException("não consegui o próximo nº de cliente.");
        var dados = DadosCliente(cliente);
        dados["number"] = numero;
        dados["countryId"] = nif is { Pais: not "PT" } ? await PaisAsync(key, nif.Value.Pais, ct) : 1;
        dados["languageId"] = 1;
        var criadoMoloni = await _client.ExecutarAsync(key,
            "mutation($c:Int!,$d:CustomerInsert!){ customerCreate(companyId:$c, data:$d) { errors { field msg } data { customerId } } }",
            new { c = companyId, d = dados }, "customerCreate", ct);
        var novoId = criadoMoloni!["customerId"]!.GetValue<int>();
        cliente.MoloniCustomerId = novoId;
        return novoId;
    }

    private static Dictionary<string, object?> DadosCliente(Cliente c)
    {
        var d = new Dictionary<string, object?> { ["name"] = string.IsNullOrWhiteSpace(c.NomeFaturacao) ? c.Nome : c.NomeFaturacao };
        if (NifLimpo(c.Nif) is { } nif) d["vat"] = nif.Vat;
        if (!string.IsNullOrWhiteSpace(c.Morada)) d["address"] = c.Morada;
        if (!string.IsNullOrWhiteSpace(c.Localidade)) d["city"] = c.Localidade;
        if (c.CodigoPostal is { } cp && Regex.IsMatch(cp.Trim(), @"^\d{4}-\d{3}$")) d["zipCode"] = cp.Trim();
        if (!string.IsNullOrWhiteSpace(c.Email)) d["email"] = c.Email;
        if (!string.IsNullOrWhiteSpace(c.Telefone)) d["phone"] = c.Telefone;
        return d;
    }

    /// <summary>"PT263758141" / "263758141" → (PT, 263758141); "CZ699005540" → (CZ, CZ699005540) — como o Moloni guarda.</summary>
    private static (string Pais, string Vat)? NifLimpo(string? nif)
    {
        if (string.IsNullOrWhiteSpace(nif)) return null;
        var n = Regex.Replace(nif.ToUpperInvariant(), @"[\s.-]", string.Empty);
        if (Regex.IsMatch(n, @"^PT\d{9}$")) return ("PT", n[2..]);
        if (Regex.IsMatch(n, @"^\d{9}$")) return ("PT", n);
        if (Regex.IsMatch(n, @"^[A-Z]{2}[A-Z0-9]+$")) return (n[..2], n);
        return ("XX", n);
    }

    private async Task<int> PaisAsync(string key, string iso, CancellationToken ct)
    {
        var paises = await _client.ExecutarAsync(key, "{ countries { errors { field msg } data { countryId iso3166_1 } } }", null, "countries", ct);
        return paises?.AsArray().FirstOrDefault(p => string.Equals(p!["iso3166_1"]?.GetValue<string>(), iso, StringComparison.OrdinalIgnoreCase))?["countryId"]?.GetValue<int>()
            ?? throw new ValidationException("pais_desconhecido", $"Não sei o país do NIF (prefixo {iso}). Corrige o NIF do cliente.");
    }

    /// <summary>Linhas da venda → produtos Moloni (preço SEM IVA, IVA da linha ou motivo de isenção).</summary>
    /// <summary>Código AT da isenção «Regime da margem de lucro – Bens em segunda mão» (DL 199/96).</summary>
    public const string MotivoMargem = "M13";

    private async Task<List<Dictionary<string, object?>>> LinhasAsync(string key, int companyId, MoloniConfig cfg, Tenant t, Venda venda,
        string? motivoIsencao, CancellationToken ct)
    {
        var motivo = Limpar(motivoIsencao, 10)?.ToUpperInvariant();
        var linhas = new List<Dictionary<string, object?>>();
        var ordem = 0;
        // Sprint 642: só o que é faturado — as linhas «por fora» ficam no Mender.
        foreach (var item in venda.Items.Where(i => !i.PorFora).OrderBy(i => i.Ordem).ThenBy(i => i.CreatedAt))
        {
            // 15/12: bem em segunda mão (regime da margem) — a fatura não discrimina IVA: preço inteiro + motivo M13.
            var margem = item.RegimeMargem;
            var taxa = margem ? 0m : item.IvaRate;
            var fator = 1m + taxa / 100m;
            var bruto = item.Quantidade * item.PrecoUnitarioCents;
            var linha = new Dictionary<string, object?>
            {
                ["productId"] = await ProdutoAsync(key, companyId, cfg, t, item, venda.Tipo, ct),
                ["ordering"] = ++ordem,
                ["name"] = TextoFatura(item.Descricao, 200),
                ["qty"] = item.Quantidade,
                ["price"] = Math.Round(item.PrecoUnitarioCents / 100m / fator, 4, MidpointRounding.AwayFromZero),
            };
            if (item.DescontoCents > 0 && bruto > 0)
                linha["discount"] = Math.Round(item.DescontoCents * 100m / bruto, 4, MidpointRounding.AwayFromZero);
            if (taxa > 0)
            {
                var chave = ((int)taxa).ToString(CultureInfo.InvariantCulture);
                if (!cfg.Impostos.TryGetValue(chave, out var taxId))
                    throw new ValidationException("taxa_sem_imposto", $"O Moloni ON não tem o IVA {chave}% configurado.");
                linha["taxes"] = new[] { new { taxId, value = taxa, ordering = 1, cumulative = false } };
            }
            else if (margem)
            {
                linha["taxes"] = Array.Empty<object>();
                linha["exemptionReason"] = MotivoMargem;
            }
            else
            {
                if (motivo is null)
                    throw new ValidationException("motivo_isencao_obrigatorio", $"\"{item.Descricao}\" está a 0% — escolhe o motivo de isenção (ex.: M40 autoliquidação).");
                linha["taxes"] = Array.Empty<object>();
                linha["exemptionReason"] = motivo;
            }
            linhas.Add(linha);
        }
        return linhas;
    }

    /// <summary>
    /// Artigo da loja → o seu artigo no Moloni (criado à 1.ª vez); resto → artigo genérico (serviço ou produto).
    /// 18/11 (Bruno): numa Reparação ou num Serviço a peça faz parte do serviço — TODAS as linhas vão como
    /// serviço (tipo 2), também as do stock; só as vendas de Produto faturam produtos (tipo 1).
    /// </summary>
    private async Task<int> ProdutoAsync(string key, int companyId, MoloniConfig cfg, Tenant t, VendaItem item, VendaTipo tipoVenda, CancellationToken ct)
    {
        var comoServico = tipoVenda != VendaTipo.Produto;
        if (!comoServico && item.CompraLinha?.ArtigoId is { } artigoId && await _artigos.FindByIdAsync(artigoId, ct) is { } artigo)
        {
            if (artigo.MoloniProductId is { } p) return p;
            try
            {
                artigo.MoloniProductId = await GarantirProdutoAsync(key, companyId, cfg, artigo.Sku, string.IsNullOrWhiteSpace(artigo.NomeFatura) ? artigo.Nome : artigo.NomeFatura, 1,
                    (artigo.PrecoVendaCents ?? item.PrecoUnitarioCents) / 100m / 1.23m, ct);
                await _artigos.SaveAsync(ct);
                return artigo.MoloniProductId.Value;
            }
            catch (MoloniException ex) when (LimiteDoPlano(ex))
            {
                // 26/11: o plano do Moloni ON tem um máximo de artigos (Starter = 100). Chegado ao limite, a linha vai
                // no artigo genérico «Artigo» — a fatura mostra na mesma a descrição da linha, só não fica um artigo por SKU.
                _logger.LogInformation("Moloni ON no limite de artigos do plano; {Sku} faturado como artigo genérico.", artigo.Sku);
            }
        }
        // Sprint 663: os genéricos não levam o nome do software (o cliente não tem de o ver na fatura).
        if (!cfg.GenericosSemMarca)
        {
            cfg.ProdutoArtigoId = null;
            cfg.ProdutoServicoId = null;
            cfg.GenericosSemMarca = true;
        }
        if (item.CompraLinhaId is not null && !comoServico)
        {
            if (cfg.ProdutoArtigoId is { } a) return a;
            cfg.ProdutoArtigoId = await GarantirProdutoAsync(key, companyId, cfg, "ARTIGO", "Artigo", 1, 0m, ct);
            await GuardarConfigAsync(t, cfg, ct);
            return cfg.ProdutoArtigoId.Value;
        }
        if (cfg.ProdutoServicoId is { } s) return s;
        cfg.ProdutoServicoId = await GarantirProdutoAsync(key, companyId, cfg, "SERVICO", "Serviço", 2, 0m, ct);
        await GuardarConfigAsync(t, cfg, ct);
        return cfg.ProdutoServicoId.Value;
    }

    private async Task<int> GarantirProdutoAsync(string key, int companyId, MoloniConfig cfg, string referencia, string nome, int tipo, decimal preco, CancellationToken ct)
    {
        var existente = await _client.ExecutarAsync(key,
            "query($c:Int!,$r:String!){ products(companyId:$c, options:{ search:{field:reference, value:$r} }) { errors { field msg } data { productId reference } } }",
            new { c = companyId, r = referencia }, "products", ct);
        if (existente?.AsArray().FirstOrDefault(p => string.Equals(p!["reference"]?.GetValue<string>(), referencia, StringComparison.OrdinalIgnoreCase))
                ?["productId"]?.GetValue<int>() is { } id)
            return id;
        var taxId = cfg.Impostos.GetValueOrDefault("23");
        var criado = await _client.ExecutarAsync(key,
            "mutation($c:Int!,$d:ProductInsert!){ productCreate(companyId:$c, data:$d) { errors { field msg } data { productId } } }",
            new
            {
                c = companyId,
                d = new
                {
                    name = nome.Length > 200 ? nome[..200] : nome,
                    reference = referencia,
                    type = tipo,
                    productCategoryId = cfg.CategoriaId,
                    measurementUnitId = cfg.UnidadeId,
                    price = Math.Round(preco, 4),
                    taxes = taxId > 0 ? new[] { new { taxId, value = 23m, ordering = 1, cumulative = false } } : null,
                },
            }, "productCreate", ct);
        return criado!["productId"]!.GetValue<int>();
    }

    private static string NomePagamento(PaymentMethod metodo) => metodo switch
    {
        PaymentMethod.Dinheiro => "Dinheiro",
        PaymentMethod.Cartao => "Cartão",
        PaymentMethod.TransferenciaBancaria => "Transferência bancária",
        PaymentMethod.MBWay => "MB Way",
        PaymentMethod.Multibanco => "Multibanco",
        _ => "Outro",
    };

    private async Task<int> MetodoPagamentoAsync(string key, int companyId, MoloniConfig cfg, Tenant t, PaymentMethod metodo, CancellationToken ct)
    {
        var nome = NomePagamento(metodo);
        if (cfg.MetodosPagamento.TryGetValue(Normalizar(nome), out var id)) return id;
        var criado = await _client.ExecutarAsync(key,
            "mutation($c:Int!,$d:PaymentMethodInsert!){ paymentMethodCreate(companyId:$c, data:$d) { errors { field msg } data { paymentMethodId } } }",
            new { c = companyId, d = new { name = nome } }, "paymentMethodCreate", ct);
        id = criado!["paymentMethodId"]!.GetValue<int>();
        cfg.MetodosPagamento[Normalizar(nome)] = id;
        await GuardarConfigAsync(t, cfg, ct);
        return id;
    }

    private static object Pagamento(int metodo, decimal valor, DateTime data)
        => new { paymentMethodId = metodo, value = valor, date = data.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) };

    private async Task<(int DocumentId, decimal Total)> CriarRascunhoAsync(string key, int companyId, string apiCode, string tipoInput,
        Dictionary<string, object?> dados, CancellationToken ct, string? nomeSerie = null)
    {
        JsonNode? d;
        try
        {
            d = await _client.ExecutarAsync(key,
                $"mutation($c:Int!,$d:{tipoInput}!){{ {apiCode}Create(companyId:$c, data:$d) {{ errors {{ field msg }} data {{ documentId totalValue }} }} }}",
                new { c = companyId, d = dados.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value) }, apiCode + "Create", ct);
        }
        catch (MoloniException e) when (e.Message.Contains("for AT", StringComparison.OrdinalIgnoreCase))
        {
            throw SerieSemAt(nomeSerie, NomeDocumento(apiCode)); // Sprint 587: o Moloni recusou a série (não comunicada/ativa na AT)
        }
        return (d!["documentId"]!.GetValue<int>(), d["totalValue"]!.GetValue<decimal>());
    }

    /// <summary>Se o Moloni calcular outro total, apaga o rascunho — nada é comunicado à AT.</summary>
    private async Task GarantirTotalAsync(string key, int companyId, string apiCode, int documentId, decimal totalMoloni, decimal totalVenda, CancellationToken ct)
    {
        if (Math.Abs(totalMoloni - totalVenda) <= ToleranciaTotal) return;
        await ApagarRascunhoAsync(key, companyId, apiCode, documentId, ct);
        throw new ValidationException("total_diferente",
            $"O Moloni ON calculou {totalMoloni:0.00} € e a venda tem {totalVenda:0.00} €. Não emiti nada (apaguei o rascunho) — revê os preços da venda.");
    }

    private async Task<(int Numero, string Serie)> FinalizarAsync(string key, int companyId, string apiCode, string tipoInput,
        Dictionary<string, object?> dados, CancellationToken ct)
    {
        try
        {
            var d = await _client.ExecutarAsync(key,
                $"mutation($c:Int!,$d:{tipoInput}!){{ {apiCode}Update(companyId:$c, data:$d) {{ errors {{ field msg }} data {{ documentId number documentSetName status }} }} }}",
                new { c = companyId, d = dados }, apiCode + "Update", ct);
            if (d?["status"]?.GetValue<int>() != 1 || d["number"] is not JsonValue nv || !nv.TryGetValue<int>(out var numero))
                throw new MoloniException("o documento não ficou finalizado.");
            return (numero, d["documentSetName"]!.GetValue<string>());
        }
        catch
        {
            await ApagarRascunhoAsync(key, companyId, apiCode, (int)dados["documentId"]!, ct);
            throw;
        }
    }

    private async Task ApagarRascunhoAsync(string key, int companyId, string apiCode, int documentId, CancellationToken ct)
    {
        try
        {
            await _client.ExecutarEscalarAsync(key,
                $"mutation($c:Int!,$d:[Int!]!){{ {apiCode}Delete(companyId:$c, documentId:$d) {{ status deletedCount errors {{ field msg }} }} }}",
                new { c = companyId, d = new[] { documentId } }, apiCode + "Delete", ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Não consegui apagar o rascunho {ApiCode} {DocumentId} no Moloni ON", apiCode, documentId);
        }
    }

    private async Task NullifyAsync(string key, int companyId, string apiCode, int documentId, string motivo, CancellationToken ct)
        => await _client.ExecutarAsync(key,
            $"mutation($c:Int!,$d:Int!,$m:String){{ {apiCode}Nullify(companyId:$c, documentId:$d, nullifiedReason:$m) {{ errors {{ field msg }} data {{ documentId nullified }} }} }}",
            new { c = companyId, d = documentId, m = motivo }, apiCode + "Nullify", ct);

    private async Task GuardarPdfAsync(string key, int companyId, string apiCode, int documentId, Guid vendaId, CancellationToken ct)
    {
        try
        {
            var pdf = await ObterPdfAsync(key, companyId, apiCode, documentId, ct);
            await _faturas.AnexarPdfAsync(vendaId, pdf, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // O documento já está emitido; o PDF pode ser pedido mais tarde ("PDF da fatura").
            _logger.LogWarning(ex, "PDF do {ApiCode} {DocumentId} ainda não disponível", apiCode, documentId);
        }
    }

    /// <summary>Gera o PDF no Moloni, espera pelo token (a geração é assíncrona) e descarrega.</summary>
    private async Task<byte[]> ObterPdfAsync(string key, int companyId, string apiCode, int documentId, CancellationToken ct)
    {
        await _client.ExecutarEscalarAsync(key, $"mutation($c:Int!,$d:Int!){{ {apiCode}GetPDF(companyId:$c, documentId:$d) }}",
            new { c = companyId, d = documentId }, apiCode + "GetPDF", ct);
        for (var tentativa = 0; tentativa < 10; tentativa++)
        {
            if (tentativa > 0) await Task.Delay(TimeSpan.FromSeconds(1.5), ct);
            try
            {
                var tok = await _client.ExecutarAsync(key,
                    $"query($d:Int!){{ {apiCode}GetPDFToken(documentId:$d) {{ errors {{ field msg }} data {{ token path filename }} }} }}",
                    new { d = documentId }, apiCode + "GetPDFToken", ct);
                if (tok?["token"]?.GetValue<string>() is { } token && tok["path"]?.GetValue<string>() is { } path)
                    return await _client.DescarregarAsync(path, token, ct);
            }
            catch (MoloniException) when (tentativa < 9)
            {
                // ainda a gerar
            }
        }
        throw new MoloniException("o PDF ainda não está pronto — tenta daqui a pouco.");
    }

    private static string Normalizar(string s) => s.Trim().ToLowerInvariant();

    public static bool LimiteDoPlano(MoloniException ex) =>
        ex.Message.Contains("over the allowed limit", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 26/11: a letra do PDF do Moloni não tem emojis/símbolos (saíam como quadrados ▯ na fatura). Tira símbolos,
    /// seletores de variante e caracteres de controlo; mantém letras, números, pontuação e acentos.
    /// </summary>
    public static string TextoFatura(string s, int max)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var r in s.EnumerateRunes())
        {
            var cat = System.Text.Rune.GetUnicodeCategory(r);
            if (cat is UnicodeCategory.Control) { sb.Append(' '); continue; }
            if (cat is UnicodeCategory.OtherSymbol or UnicodeCategory.PrivateUse or UnicodeCategory.Format)
                continue;
            if (r.Value is >= 0xFE00 and <= 0xFE0F || r.Value > 0xFFFF) continue; // seletores de variante; emojis fora do plano básico
            sb.Append(r.ToString());
        }
        var t = Regex.Replace(sb.ToString(), @"\s{2,}", " ").Trim();
        return t.Length > max ? t[..max].TrimEnd() : t;
    }

    private static string? Limpar(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim();
        return t.Length > max ? t[..max] : t;
    }
}
