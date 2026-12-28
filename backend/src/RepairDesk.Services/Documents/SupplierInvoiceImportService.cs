using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Entities;
using RepairDesk.Core.Enums;
using RepairDesk.Core.Exceptions;
using RepairDesk.Services.Fornecedores;

namespace RepairDesk.Services.Documents;

/// <summary>Sprint 147: orquestra ingest de fatura de fornecedor via endpoint external (n8n).</summary>
public interface ISupplierInvoiceImportService
{
    Task<SupplierInvoiceImportResult> IngestAsync(
        byte[] pdfBytes,
        SupplierInvoiceEmailMeta? emailMeta,
        Guid? apiKeyId = null,
        CancellationToken ct = default);

    /// <summary>Sprint 173: variante para webhook anonymous (passar tenant explícito).</summary>
    Task<SupplierInvoiceImportResult> IngestAsExternalAsync(
        Guid tenantId,
        byte[] pdfBytes,
        string originalFilename,
        SupplierInvoiceEmailMeta? emailMeta,
        Guid? apiKeyId = null,
        CancellationToken ct = default);

    /// <summary>
    /// Sprint 164: upload de foto papel via Claude Vision OCR. Aceita JPG/PNG/WebP.
    /// Pipeline: validate mime + size → guarda imagem em storage → chama Claude Vision →
    /// cria SupplierInvoiceImport com items extraídos. Sem PDF text extraction.
    /// </summary>
    Task<SupplierInvoiceImportResult> IngestPhotoAsync(
        byte[] imageBytes,
        string fileName,
        string contentType,
        string? fornecedorHint,
        CancellationToken ct = default);

    Task<IReadOnlyList<SupplierInvoiceImportDto>> ListPendingAsync(int take, CancellationToken ct = default);

    // Sprint 148: admin operations (JWT-auth).
    Task<byte[]> GetPdfAsync(Guid importId, CancellationToken ct = default);
    Task<SupplierInvoiceImportDto> ApproveAsync(Guid importId, ApproveSupplierInvoiceRequest req, CancellationToken ct = default);
    Task<SupplierInvoiceImportDto> RejectAsync(Guid importId, string? reason, CancellationToken ct = default);
    Task<(byte[] Zip, string Filename)> ExportZipAsync(DateTime from, DateTime to, Guid? fornecedorId = null, FaturaExportTipo tipo = FaturaExportTipo.Todas, CancellationToken ct = default);

    /// <summary>Sprint 163b: re-corre pipeline parser → fingerprint → LLM (Bruno auth required).</summary>
    Task<SupplierInvoiceImportDto> ReprocessAsync(Guid importId, CancellationToken ct = default);

    /// <summary>Sprint 163b: lista importações histórico (Approved/Rejected/Failed).</summary>
    Task<IReadOnlyList<SupplierInvoiceImportDto>> ListHistoryAsync(int take, CancellationToken ct = default);

    /// <summary>
    /// Sprint 586: anexa o PDF (ou foto) da fatura a uma despesa criada à mão — sem leitura por IA, os dados são os
    /// da despesa. Fica uma importação aprovada ligada à despesa, como as que vêm de "Faturas recebidas".
    /// </summary>
    Task<Guid> AnexarADespesaAsync(Guid despesaId, byte[] bytes, string fileName, CancellationToken ct = default);
}

/// <summary>Sprint 564b: que faturas recebidas vão no ZIP — compras de stock, despesas ou ambas.</summary>
public enum FaturaExportTipo
{
    Todas,
    Compras,
    Despesas,
}

public sealed record ApproveSupplierInvoiceRequest(
    int ValorCents,
    string Descricao,
    Core.Enums.DespesaCategoria Categoria,
    DateTime? Data,
    string? Fornecedor,
    string? NumeroEncomenda,
    string? Notas,
    /// <summary>Sprint 573: IVA da fatura (cêntimos). Null = o lido do PDF (total − subtotal), se houver.</summary>
    int? IvaCents = null,
    /// <summary>25/11: «Pessoal» (ex.: Prozis) fica fora do IVA e do IRS.</summary>
    Core.Enums.DespesaAmbito Ambito = Core.Enums.DespesaAmbito.Negocio);

public sealed record SupplierInvoiceEmailMeta(
    string? MessageId,
    string? Subject,
    string? From,
    DateTime? ReceivedAt);

public sealed record SupplierInvoiceImportResult(
    Guid ImportId,
    SupplierInvoiceImportStatus Status,
    string? FornecedorNameRaw,
    Guid? FornecedorId,
    int? TotalCents,
    string? DocumentNumber,
    string PdfRelativePath,
    bool WasDuplicate);

public enum SupplierItemKind
{
    Phone,
    Part,
    Service,
    Shipping,
    Unknown,
}

public sealed record SupplierInvoiceImportDto(
    Guid Id,
    Guid? FornecedorId,
    string? FornecedorName,
    string? DocumentNumber,
    DateTime? DocumentDate,
    int? TotalCents,
    string Status,
    string? ParseConfidence,
    DateTime CreatedAt,
    string PdfRelativePath,
    // Sprint 158: items parseados + fuzzy match candidates.
    IReadOnlyList<SupplierInvoiceItemDto>? Items,
    // Sprint 184: regra aprendida do fornecedor — UI usa como default action.
    // "auto" | "stock" | "despesa". NULL se Fornecedor não está registado.
    string? FornecedorDefaultAction,
    // Sprint 543: categoria de Despesa aprendida/conhecida do fornecedor (valor numérico do enum
    // DespesaCategoria) — UI pré-seleciona no modal de aprovação. NULL = sem regra.
    int? FornecedorDefaultDespesaCategoria = null,
    // Sprint 560: avisos da leitura e do documento — mostrados na inbox.
    IReadOnlyList<string>? Warnings = null);

public sealed record SupplierInvoiceItemDto(
    string Description,
    int Quantity,
    int LineTotalCents,
    string? Brand,
    string? Model,
    string SuggestedKind,
    /// <summary>Sprint 581: SKU do fornecedor (vai para a linha da compra e liga ao artigo já conhecido).</summary>
    string? Sku = null);

public sealed class SupplierInvoiceImportService : ISupplierInvoiceImportService
{
    private readonly ISupplierInvoiceImportRepository _repo;
    private readonly ITenantContext _tenant;
    private readonly IFornecedorRepository _fornecedores;
    private readonly ISupplierInvoiceStorage _storage;
    private readonly Despesas.IDespesaService _despesas;
    private readonly ISupplierFingerprintingService _fingerprinting;
    private readonly IAnthropicSupplierParser _llmParser;
    private readonly IAuditLogger _audit;
    private readonly ILogger<SupplierInvoiceImportService> _logger;
    private readonly ITenantRepository? _tenants;

    public SupplierInvoiceImportService(
        ISupplierInvoiceImportRepository repo,
        ITenantContext tenant,
        IFornecedorRepository fornecedores,
        ISupplierInvoiceStorage storage,
        Despesas.IDespesaService despesas,
        ISupplierFingerprintingService fingerprinting,
        IAnthropicSupplierParser llmParser,
        IAuditLogger audit,
        ILogger<SupplierInvoiceImportService> logger,
        ITenantRepository? tenants = null)
    {
        _tenants = tenants;
        _repo = repo;
        _tenant = tenant;
        _fornecedores = fornecedores;
        _storage = storage;
        _despesas = despesas;
        _fingerprinting = fingerprinting;
        _llmParser = llmParser;
        _audit = audit;
        _logger = logger;
    }

    public Task<SupplierInvoiceImportResult> IngestAsync(
        byte[] pdfBytes,
        SupplierInvoiceEmailMeta? emailMeta,
        Guid? apiKeyId = null,
        CancellationToken ct = default)
        => IngestInternalAsync(pdfBytes, emailMeta, apiKeyId, tenantIdOverride: null, ct);

    /// <summary>
    /// Sprint 173: variante para webhooks anonymous (Cloudflare Email Routing).
    /// Caller já resolveu o tenant pelo TO header — passamos explícito porque não há
    /// HttpContext.User claim.
    /// </summary>
    public Task<SupplierInvoiceImportResult> IngestAsExternalAsync(
        Guid tenantId,
        byte[] pdfBytes,
        string originalFilename,
        SupplierInvoiceEmailMeta? emailMeta,
        Guid? apiKeyId = null,
        CancellationToken ct = default)
        => IngestInternalAsync(pdfBytes, emailMeta, apiKeyId, tenantIdOverride: tenantId, ct);

    private async Task<SupplierInvoiceImportResult> IngestInternalAsync(
        byte[] pdfBytes,
        SupplierInvoiceEmailMeta? emailMeta,
        Guid? apiKeyId,
        Guid? tenantIdOverride,
        CancellationToken ct)
    {
        if (pdfBytes is null || pdfBytes.Length == 0)
            throw new ValidationException("pdf_empty", "PDF vazio.");
        Guid tenantId;
        if (tenantIdOverride is { } overrideId) tenantId = overrideId;
        else if (_tenant.TenantId is { } ctxId) tenantId = ctxId;
        else throw new ForbiddenException("tenant_required", "Sem tenant no contexto.");

        // 1. Dedupe por hash.
        var sha256 = ComputeSha256(pdfBytes);
        var existing = await _repo.FindBySha256Async(tenantId, sha256, ct);
        if (existing is not null)
        {
            _logger.LogInformation("SupplierInvoice duplicate ignored: {Sha256}", sha256);
            return new SupplierInvoiceImportResult(
                existing.Id, existing.Status, existing.FornecedorNameRaw, existing.FornecedorId,
                existing.ParsedTotalCents, existing.ParsedDocumentNumber, existing.PdfRelativePath,
                WasDuplicate: true);
        }

        // 2. Extract text + parse.
        SupplierPdfParseResult? parsed = null;
        string? rawText = null;
        try
        {
            using var pdfStream = new MemoryStream(pdfBytes);
            var extracted = PdfTextExtractor.Extract(pdfStream, "supplier-invoice.pdf");
            rawText = extracted.Text;
            parsed = SupplierPdfParser.Parse(extracted.Text);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Parser failed on PDF (will store as Failed)");
        }

        // 3. Reconcile fornecedor — pipeline em ordem (mais específico → mais geral):
        //   a) Parser específico (Sprint 124+134 Tudo4Mobile etc) já detectou pelo formato do PDF.
        //   b) Sprint 162: supplier fingerprinting determinístico via emailMeta + first chars do PDF
        //      (cobre fornecedores conhecidos sem parser específico — Utopya, MobileSentrix, Mr.Phones, etc).
        //   c) Sprint 163 (futuro): LLM fallback se ainda nada detectado.
        // Sprint 579: antes de tudo, o NIF do emitente — um fornecedor conhecido cujo NIF está na fatura é
        // ele, chame-se a fatura "Hetzner" ou "Hetzner Online GmbH".
        Guid? fornecedorId = null;
        var fornecedorNameRaw = parsed?.SupplierName;
        var nifProprio = await NifProprioAsync(tenantId, ct);
        if (await PorNifAsync(rawText, null, nifProprio, ct) is { } porNif)
        {
            fornecedorId = porNif.Id;
            fornecedorNameRaw = porNif.Name;
        }
        string? nifLlm = null;
        if (string.IsNullOrWhiteSpace(fornecedorNameRaw))
        {
            // Fingerprinting (b): só tenta se o parser específico falhou.
            var pdfFirstChars = rawText is { Length: > 500 } ? rawText[..500] : rawText;
            var fp = await _fingerprinting.DetectAsync(emailMeta, pdfFirstChars, filename: null, ct);
            if (fp.Code is not null)
            {
                fornecedorNameRaw = fp.Name;
                fornecedorId = fp.FornecedorId;
                _logger.LogInformation("Fingerprinting detectou {Code} ({Source}) — fornecedorId={FId}",
                    fp.Code, fp.Source, fp.FornecedorId);
            }
        }
        if (fornecedorId is null && !string.IsNullOrWhiteSpace(fornecedorNameRaw))
        {
            var existingForn = await PorNomeAsync(fornecedorNameRaw, ct);
            fornecedorId = existingForn?.Id;
        }

        // Sprint 163b: LLM fallback se temos texto + key E:
        //   - Items vazios OU
        //   - Confidence < High (parser genérico apanha lixo como items — Utopya, etc).
        // Tudo4Mobile específico retorna High confidence → skip LLM (fast-path).
        var llmShouldFire = !string.IsNullOrWhiteSpace(rawText)
            && _llmParser.IsConfigured
            && (parsed?.Items is null || parsed.Items.Count == 0 || parsed.Confidence != ParseConfidence.High);
        if (llmShouldFire)
        {
            var llm = await _llmParser.ParseAsync(rawText!, ct);
            if (llm is not null && llm.Items.Count > 0)
            {
                _logger.LogInformation("LLM parser extraiu {Count} items confidence={Conf:F2}",
                    llm.Items.Count, llm.Confidence);
                nifLlm = llm.SupplierVatId;
                // Promove resultado LLM para parsed se ainda vazio.
                parsed = new SupplierPdfParseResult(
                    SupplierName: parsed?.SupplierName ?? llm.SupplierName ?? fornecedorNameRaw,
                    OrderId: parsed?.OrderId ?? llm.OrderId,
                    TotalCents: parsed?.TotalCents ?? llm.TotalCents,
                    DateAdded: parsed?.DateAdded ?? llm.DocumentDate,
                    Confidence: llm.Confidence >= 0.7 ? ParseConfidence.High : ParseConfidence.Low,
                    Items: llm.Items.Select(i => new SupplierPdfItem(
                        Description: i.Description,
                        Quantity: i.Quantity,
                        LineTotalCents: i.LineTotalCents,
                        Sku: i.SupplierSku)).ToList());
                if (string.IsNullOrWhiteSpace(fornecedorNameRaw))
                    fornecedorNameRaw = llm.SupplierName;
                if (fornecedorId is null && !string.IsNullOrWhiteSpace(fornecedorNameRaw))
                {
                    var existingForn = await PorNomeAsync(fornecedorNameRaw, ct);
                    fornecedorId = existingForn?.Id;
                }
            }
        }

        // Sprint 526: garante Fornecedor ligado (find-or-create). Antes, imports de fornecedores
        // novos (ex: Utopya) ficavam órfãos — não apareciam na lista nem podiam ser marcados intra-UE.
        fornecedorId = await ResolveOrCreateFornecedorIdAsync(fornecedorId, fornecedorNameRaw, tenantId, ct);
        await AprenderNifAsync(fornecedorId, NifFornecedor.DoEmitente(rawText, nifProprio) ?? nifLlm, nifProprio, ct);

        // 4. Save to filesystem with organized layout.
        // Sprint 171: validation rules pós-parse — rebaixa confidence se totais não batem etc.
        IReadOnlyList<string> parseWarnings;
        (parsed, parseWarnings) = ParseValidator.Apply(parsed);
        parseWarnings = [.. parseWarnings, .. ParseValidator.DocumentWarnings(rawText), .. await AvisosFornecedorAsync(fornecedorId, fornecedorNameRaw, ct)];
        if (parseWarnings.Count > 0)
            _logger.LogWarning("Parse validation warnings: {Warnings}", string.Join(" | ", parseWarnings));

        parsed = SoSkusDoTexto(parsed, rawText);
        var docDate = parsed?.DateAdded ?? emailMeta?.ReceivedAt ?? DateTime.UtcNow;
        var supplierSlug = fornecedorNameRaw ?? "desconhecido";
        var filename = BuildFilename(docDate, parsed?.OrderId);
        var relativePath = await _storage.SaveAsync(tenantId, supplierSlug, docDate, filename, pdfBytes, ct);

        // 5. Persist.
        var status = parsed is null || parsed.Confidence == ParseConfidence.None
            ? SupplierInvoiceImportStatus.Failed
            : SupplierInvoiceImportStatus.Pending;

        var entity = new SupplierInvoiceImport
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            FornecedorId = fornecedorId,
            FornecedorNameRaw = fornecedorNameRaw,
            PdfSha256 = sha256,
            PdfRelativePath = relativePath,
            PdfBytesSize = pdfBytes.Length,
            EmailMessageId = emailMeta?.MessageId,
            EmailSubject = emailMeta?.Subject,
            EmailFrom = emailMeta?.From,
            EmailReceivedAt = emailMeta?.ReceivedAt,
            ParsedTotalCents = parsed?.TotalCents,
            ParsedDocumentNumber = parsed?.OrderId,
            ParsedOrderReference = parsed?.OrderReference,
            ParsedDocumentDate = parsed?.DateAdded,
            ParsedItemsJson = parsed?.Items is { Count: > 0 } items
                ? JsonSerializer.Serialize(items)
                : null,
            ParseConfidence = parsed?.Confidence.ToString(),
            ParseWarningsJson = parseWarnings.Count > 0 ? JsonSerializer.Serialize(parseWarnings) : null,
            Status = status,
            CreatedAt = DateTime.UtcNow,
            CreatedByApiKeyId = apiKeyId,
        };

        // 28/12: as faturas que o próprio negócio emite (FR EQUIPAMENTOS/22…, enviadas por email ao cliente com
        // cópia para a caixa das faturas) entravam como "compra" do fornecedor «Bruno …». Emitente = nós → é
        // uma venda, já está no Mender; fica rejeitada com o motivo à vista em vez de pendente.
        if (await EmitidaPeloProprioAsync(tenantId, nifLlm, fornecedorNameRaw, ct))
        {
            entity.Status = SupplierInvoiceImportStatus.Rejected;
            entity.RejectionReason = "Fatura emitida por ti (é uma venda, não uma compra) — já está nas Vendas.";
            entity.ProcessedAt = DateTime.UtcNow;
        }
        else await DescartarRepetidaAsync(entity, ct);
        status = entity.Status;
        await _repo.AddAsync(entity, ct);
        await _repo.SaveAsync(ct);

        await _audit.LogAsync(AuditAction.Create, nameof(SupplierInvoiceImport), entity.Id, new
        {
            operation = "supplier_invoice_ingest",
            sha256,
            fornecedor = fornecedorNameRaw,
            totalCents = parsed?.TotalCents,
            documentNumber = parsed?.OrderId,
            confidence = parsed?.Confidence.ToString(),
            relativePath,
        }, ct: ct);

        _logger.LogInformation(
            "SupplierInvoice ingested: id={Id} sha={Sha} fornecedor={Fornecedor} total={TotalCents} status={Status}",
            entity.Id, sha256[..8], fornecedorNameRaw, parsed?.TotalCents, status);

        return new SupplierInvoiceImportResult(
            entity.Id, status, fornecedorNameRaw, fornecedorId,
            parsed?.TotalCents, parsed?.OrderId, relativePath, WasDuplicate: false);
    }

    /// <summary>
    /// Sprint 164: upload foto papel + Claude Vision OCR. Bypassa parser tradicional
    /// porque imagens não têm texto extraível directo. Tudo passa pelo LLM Vision.
    /// </summary>
    public Task<SupplierInvoiceImportResult> IngestPhotoAsync(
        byte[] imageBytes,
        string fileName,
        string contentType,
        string? fornecedorHint,
        CancellationToken ct = default)
        => LerFotoAsync(imageBytes, fileName, contentType, fornecedorHint, releituraForcada: null, ct);

    /// <summary>
    /// Lê uma foto de fatura pelo Claude Vision. <paramref name="releituraForcada"/> = «Ler outra vez» numa
    /// importação que já é foto (03/12: antes ia para o extrator de PDF e falhava sempre).
    /// </summary>
    private async Task<SupplierInvoiceImportResult> LerFotoAsync(
        byte[] imageBytes,
        string fileName,
        string contentType,
        string? fornecedorHint,
        SupplierInvoiceImport? releituraForcada,
        CancellationToken ct)
    {
        if (_tenant.TenantId is not { } tenantId)
            throw new ForbiddenException("tenant_required", "Sem tenant no contexto.");
        if (imageBytes is null || imageBytes.Length == 0)
            throw new ValidationException("no_file", "Anexa uma imagem.");
        if (!_llmParser.IsConfigured)
            throw new ValidationException("vision_not_configured",
                "Para processar fotos papel, é necessário ANTHROPIC_API_KEY configurada.");

        // Valida mime type — imagens suportadas pelo Claude Vision.
        var allowedMimes = new[] { "image/jpeg", "image/jpg", "image/png", "image/webp", "image/gif" };
        if (!allowedMimes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
            throw new ValidationException("invalid_mime",
                $"Formato {contentType} não suportado. Aceita JPG/PNG/WebP/GIF.");

        // SHA256 dedup tal como PDFs — sintetiza ".jpg" ou ".png" para storage path.
        var sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(imageBytes)).ToLowerInvariant();
        var existing = await _repo.FindBySha256Async(tenantId, sha256, ct);
        // 20/11: a mesma foto enviada outra vez depois de a leitura ter falhado (ex.: IA sem crédito) volta a ser lida.
        var releitura = releituraForcada
            ?? (existing is { Status: SupplierInvoiceImportStatus.Failed, EmailFrom: FotoPapelOrigem } ? existing : null);
        if (existing is not null && releitura is null)
        {
            _logger.LogInformation("SupplierInvoice (photo) duplicate ignored: {Sha}", sha256);
            return new SupplierInvoiceImportResult(
                existing.Id, existing.Status, existing.FornecedorNameRaw, existing.FornecedorId,
                existing.ParsedTotalCents, existing.ParsedDocumentNumber, existing.PdfRelativePath, WasDuplicate: true);
        }

        // Chama Claude Vision.
        var llm = await _llmParser.ParseImageAsync(imageBytes, contentType, ct);

        // Tenta também fingerprinting a partir de filename (provavelmente useless mas barato).
        var fp = await _fingerprinting.DetectAsync(emailMeta: null, pdfText: llm?.SupplierName, filename: fileName, ct);
        var fornecedorNameRaw = llm?.SupplierName ?? fp.Name ?? fornecedorHint;
        Guid? fornecedorId = fp.FornecedorId;
        // Sprint 579: o NIF do emitente lido na foto identifica o fornecedor antes do nome.
        var nifProprio = await NifProprioAsync(tenantId, ct);
        if (await PorNifAsync(null, llm?.SupplierVatId, nifProprio, ct) is { } porNif)
        {
            fornecedorId = porNif.Id;
            fornecedorNameRaw = porNif.Name;
        }
        if (fornecedorId is null && !string.IsNullOrWhiteSpace(fornecedorNameRaw))
        {
            var existingForn = await PorNomeAsync(fornecedorNameRaw, ct);
            fornecedorId = existingForn?.Id;
        }
        await AprenderNifAsync(fornecedorId, llm?.SupplierVatId, nifProprio, ct);

        var supplierSlug = fornecedorNameRaw ?? "foto-papel";
        var docDate = llm?.DocumentDate ?? DateTime.UtcNow;
        var ext = contentType.Contains("png", StringComparison.OrdinalIgnoreCase) ? ".png"
            : contentType.Contains("webp", StringComparison.OrdinalIgnoreCase) ? ".webp"
            : contentType.Contains("gif", StringComparison.OrdinalIgnoreCase) ? ".gif"
            : ".jpg";
        var filename = $"foto-{docDate:yyyy-MM-dd}_{sha256[..8]}{ext}";
        var relativePath = releitura?.PdfRelativePath ?? await _storage.SaveAsync(tenantId, supplierSlug, docDate, filename, imageBytes, ct);

        var entity = releitura ?? new SupplierInvoiceImport { TenantId = tenantId, PdfSha256 = sha256, PdfRelativePath = relativePath };
        PreencherFoto(entity, new SupplierInvoiceImport
        {
            TenantId = tenantId,
            FornecedorId = fornecedorId,
            FornecedorNameRaw = fornecedorNameRaw,
            PdfSha256 = sha256,
            PdfRelativePath = relativePath,
            ParsedTotalCents = llm?.TotalCents,
            ParsedDocumentNumber = llm?.OrderId,
            ParsedDocumentDate = llm?.DocumentDate,
            ParsedItemsJson = llm?.Items is { Count: > 0 } ? System.Text.Json.JsonSerializer.Serialize(
                // Sprint 581: sem texto para confirmar, o SKU lido numa foto não se guarda (pode vir inventado).
                llm.Items.Select(i => new SupplierPdfItem(i.Description, i.Quantity, i.LineTotalCents)).ToList()) : null,
            ParseConfidence = llm is null ? "None"
                : llm.Confidence >= 0.7 ? "High"
                : "Low",
            Status = llm is null || llm.Items.Count == 0
                ? SupplierInvoiceImportStatus.Failed
                : SupplierInvoiceImportStatus.Pending,
            EmailSubject = $"Foto papel: {fileName}",
            EmailFrom = FotoPapelOrigem,
            EmailReceivedAt = DateTime.UtcNow,
        });

        if (releitura is null)
        {
            await DescartarRepetidaAsync(entity, ct);
            await _repo.AddAsync(entity, ct);
        }
        await _repo.SaveAsync(ct);

        await _audit.LogAsync(AuditAction.Create, nameof(SupplierInvoiceImport), entity.Id, new
        {
            operation = "supplier_invoice_photo_ingest",
            fornecedor = fornecedorNameRaw,
            items = llm?.Items.Count ?? 0,
            confidence = entity.ParseConfidence,
        }, ct: ct);

        _logger.LogInformation("SupplierInvoice photo ingested: id={Id} sha={Sha} fornecedor={F} items={C} confidence={Conf}",
            entity.Id, sha256[..8], fornecedorNameRaw, llm?.Items.Count ?? 0, entity.ParseConfidence);

        return new SupplierInvoiceImportResult(
            entity.Id, entity.Status, fornecedorNameRaw, fornecedorId,
            llm?.TotalCents, llm?.OrderId, relativePath, WasDuplicate: false);
    }

    /// <summary>
    /// 25/11 (o Bruno: «tu lês 2 vezes a mesma compra»): a mesma fatura não fica 2× nas pendentes.
    /// (1) Mesmo fornecedor + mesmo nº de documento — ex.: o recibo da LC Phones chega noutro email com o nº da fatura;
    /// (2) mesmo email com um anexo que não é fatura (sem nº nem total) ao lado da fatura — ex.: MobileSentrix.
    /// Fica guardada como «rejeitada» com o motivo (o PDF não se perde); a mais completa é a que fica.
    /// </summary>
    private async Task DescartarRepetidaAsync(SupplierInvoiceImport e, CancellationToken ct)
    {
        var parentes = (await _repo.ListParentesAsync(e.TenantId, e.FornecedorId, e.ParsedDocumentNumber, e.EmailMessageId, ct))
            .Where(x => x.Id != e.Id).ToList();
        if (parentes.Count == 0) return;

        static bool Completa(SupplierInvoiceImport x) => !string.IsNullOrWhiteSpace(x.ParsedDocumentNumber) && x.ParsedTotalCents is > 0;
        void Rejeitar(SupplierInvoiceImport x, string motivo)
        {
            x.Status = SupplierInvoiceImportStatus.Rejected;
            x.RejectionReason = motivo;
            x.ProcessedAt = DateTime.UtcNow;
            _logger.LogInformation("SupplierInvoice {Id} descartada: {Motivo}", x.Id, motivo);
        }

        var doc = e.ParsedDocumentNumber?.Trim();
        var mesmoDoc = string.IsNullOrEmpty(doc) || e.FornecedorId is null ? null
            : parentes.FirstOrDefault(x => x.FornecedorId == e.FornecedorId && x.ParsedDocumentNumber == doc);
        if (mesmoDoc is not null)
        {
            if (Completa(mesmoDoc) || !Completa(e))
            {
                Rejeitar(e, $"Repetida: a fatura {doc} já entrou (este PDF é o recibo ou outra cópia).");
                return;
            }
            if (mesmoDoc.Status == SupplierInvoiceImportStatus.Pending)
                Rejeitar(mesmoDoc, $"Repetida: entrou depois a fatura {doc} completa (esta era o recibo ou outra cópia).");
        }

        if (string.IsNullOrEmpty(e.EmailMessageId)) return;
        var doMesmoEmail = parentes.Where(x => x.EmailMessageId == e.EmailMessageId).ToList();
        if (!Completa(e) && doMesmoEmail.Any(Completa))
        {
            Rejeitar(e, "Anexo extra do mesmo email — não é a fatura (sem nº nem total).");
            return;
        }
        if (Completa(e))
            foreach (var x in doMesmoEmail.Where(x => !Completa(x) && x.Status is SupplierInvoiceImportStatus.Pending or SupplierInvoiceImportStatus.Failed))
                Rejeitar(x, "Anexo extra do mesmo email — não é a fatura (sem nº nem total).");
    }

    private const string FotoPapelOrigem = "manual-upload-photo@repairdesk";

    /// <summary>Tipo da imagem pela extensão guardada; null = não é foto (PDF).</summary>
    private static string? MimeDeFoto(string? caminho) => Path.GetExtension(caminho ?? "").ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        _ => null,
    };

    /// <summary>Copia os dados lidos de uma foto (nova ou releitura) para a importação.</summary>
    private static void PreencherFoto(SupplierInvoiceImport alvo, SupplierInvoiceImport lido)
    {
        alvo.FornecedorId = lido.FornecedorId;
        alvo.FornecedorNameRaw = lido.FornecedorNameRaw;
        alvo.PdfRelativePath = lido.PdfRelativePath;
        alvo.ParsedTotalCents = lido.ParsedTotalCents;
        alvo.ParsedDocumentNumber = lido.ParsedDocumentNumber;
        alvo.ParsedDocumentDate = lido.ParsedDocumentDate;
        alvo.ParsedItemsJson = lido.ParsedItemsJson;
        alvo.ParseConfidence = lido.ParseConfidence;
        alvo.Status = lido.Status;
        alvo.EmailSubject = lido.EmailSubject;
        alvo.EmailFrom = lido.EmailFrom;
        alvo.EmailReceivedAt = lido.EmailReceivedAt;
    }

    public async Task<IReadOnlyList<SupplierInvoiceImportDto>> ListPendingAsync(int take, CancellationToken ct = default)
    {
        if (_tenant.TenantId is not { } tenantId)
            throw new ForbiddenException("tenant_required", "Sem tenant no contexto.");

        var entities = await _repo.ListPendingAsync(tenantId, take, ct);

        var dtos = new List<SupplierInvoiceImportDto>(entities.Count);
        foreach (var x in entities)
        {
            var items = BuildItems(x);
            dtos.Add(new SupplierInvoiceImportDto(
                x.Id,
                x.FornecedorId,
                x.Fornecedor != null ? x.Fornecedor.Name : x.FornecedorNameRaw,
                x.ParsedDocumentNumber,
                x.ParsedDocumentDate,
                x.ParsedTotalCents,
                x.Status.ToString(),
                x.ParseConfidence,
                x.CreatedAt,
                x.PdfRelativePath,
                items,
                x.Fornecedor?.DefaultImportAction.ToString().ToLowerInvariant(),
                (int?)x.Fornecedor?.DefaultDespesaCategoria,
                ParseWarnings(x.ParseWarningsJson)));
        }
        return dtos;
    }

    /// <summary>Itens lidos (parser/IA) com a classificação sugerida (peça, portes, serviço…).</summary>
    private static IReadOnlyList<SupplierInvoiceItemDto>? BuildItems(SupplierInvoiceImport entity)
    {
        if (string.IsNullOrWhiteSpace(entity.ParsedItemsJson)) return null;
        SupplierPdfItem[]? items;
        try
        {
            items = System.Text.Json.JsonSerializer.Deserialize<SupplierPdfItem[]>(entity.ParsedItemsJson);
        }
        catch { return null; }
        if (items is null) return null;

        return items.Select(item => new SupplierInvoiceItemDto(
                item.Description,
                item.Quantity,
                item.LineTotalCents,
                item.Brand,
                item.Model,
                ClassifyItemDescription(
                    item.Description,
                    item.Quantity > 0 ? item.LineTotalCents / item.Quantity : item.LineTotalCents).ToString(),
                item.Sku))
            .ToList();
    }

    public static SupplierItemKind ClassifyItemDescription(string desc)
        => ClassifyItemDescription(desc, unitCostCents: null);

    public static SupplierItemKind ClassifyItemDescription(string desc, int? unitCostCents)
    {
        if (string.IsNullOrWhiteSpace(desc)) return SupplierItemKind.Unknown;

        if (Regex.IsMatch(desc, @"portes|envio|shipping|transport|frete", RegexOptions.IgnoreCase))
            return SupplierItemKind.Shipping;
        // 25/11: a linha de portes às vezes é só o nome da transportadora (LC Phones: «Asfalto»).
        if (Regex.IsMatch(desc, @"^\s*(asfalto(\s*largo)?|ctt(\s*expresso)?|dhl(\s*express)?|ups|gls|dpd|seur|nacex|mrw|chronopost|correos(\s*express)?|fedex|tnt|paack)\b[\s\w-]{0,25}$", RegexOptions.IgnoreCase))
            return SupplierItemKind.Shipping;

        // Sprint 521/522: PEÇAS PRIMEIRO — antes de "serviço" também. Uma descrição com
        // "screen/display/touch/frame/glass/bateria/…" é um COMPONENTE, mesmo que contenha o nome do
        // modelo OU a palavra "Service Pack" (termo Samsung para ecrã OEM!). Bugs originais: (1) o
        // "A15/A155" do nome contava como capacidade → Phone → Despesa; (2) o "Service" de "Service
        // Pack" caía no check de serviço → Despesa. Keywords alargadas p/ fornecedores PT/EU.
        var hasCharger = Regex.IsMatch(desc, @"carregador|charger", RegexOptions.IgnoreCase);
        var hasPartKeyword = Regex.IsMatch(
            desc,
            @"ecr[aã]|screen|display|touch|digitizer|frame|glass|vidro|tempered|lcd|oled|amoled|bateria|battery|flex|conector|connector|cabo|cable|painel|housing|chassis|carca[çc]a|tampa|back\s*cover|cover|p[eé]l[íi]cula|pelicula|capa|case|protetor|aro|moldura|sim\s*tray|lente|c[aâ]mara|camera|altifalante|speaker|auscultador|microfone|bot[aã]o|button|charging|dock|service\s*pack",
            RegexOptions.IgnoreCase);
        if (hasPartKeyword || (hasCharger && unitCostCents is < 3000))
            return SupplierItemKind.Part;

        // Serviço/taxa REAL (sem keyword de peça). "service pack" excluído — é peça OEM, não serviço.
        if (Regex.IsMatch(desc, @"servi[cç]o|service(?!\s*pack)|garantia|tax|imposto|iva", RegexOptions.IgnoreCase))
            return SupplierItemKind.Service;

        // Telemóvel COMPLETO (modelo + capacidade real GB/TB), sem keyword de peça → revenda, não stock.
        // Removido o \b\d{3,4}\b que apanhava números de modelo (ex: A155) como falsa "capacidade".
        var looksLikePhone = Regex.IsMatch(
            desc,
            @"iphone\s*\d+|galaxy\s*[as]\d+|pixel\s*\d+|xiaomi\s*\d+|redmi",
            RegexOptions.IgnoreCase);
        var hasCapacity = Regex.IsMatch(desc, @"\d+\s*(?:gb|tb)\b", RegexOptions.IgnoreCase);
        if (looksLikePhone && hasCapacity)
            return SupplierItemKind.Phone;

        // Sprint 522: DEFAULT ROBUSTO = Peça. Numa fatura de FORNECEDOR, o que não é portes nem
        // serviço/taxa nem telemóvel-completo é uma PEÇA de stock — é o que move o negócio (Bruno:
        // "se faço imports de faturas é óbvio que são peças de stock, nunca mais pode ir para Despesa
        // por engano"). Pior errar p/ Peça (Bruno corrige no modal) do que esconder uma peça em Despesa.
        return SupplierItemKind.Part;
    }

    public async Task<byte[]> GetPdfAsync(Guid importId, CancellationToken ct = default)
    {
        if (_tenant.TenantId is not { } tenantId)
            throw new ForbiddenException("tenant_required", "Sem tenant no contexto.");
        var entity = await _repo.FindByIdAsync(importId, ct) ?? throw new NotFoundException("SupplierInvoiceImport", importId);
        if (entity.TenantId != tenantId) throw new ForbiddenException("cross_tenant", "Não autorizado.");
        return await _storage.ReadAsync(entity.PdfRelativePath, ct);
    }

    public async Task<Guid> AnexarADespesaAsync(Guid despesaId, byte[] bytes, string fileName, CancellationToken ct = default)
    {
        if (_tenant.TenantId is not { } tenantId)
            throw new ForbiddenException("tenant_required", "Sem tenant no contexto.");
        if (bytes is not { Length: > 0 }) throw new ValidationException("pdf_empty", "Ficheiro vazio.");
        var despesa = await _despesas.GetAsync(despesaId, ct);
        if (await _repo.FindByDespesaIdAsync(despesaId, ct) is not null)
            throw new ConflictException("despesa_ja_tem_pdf", "Esta despesa já tem a fatura anexada.");

        var sha256 = ComputeSha256(bytes);
        var entity = await _repo.FindBySha256Async(tenantId, sha256, ct);
        if (entity is not null)
        {
            // O mesmo PDF já entrou em "Faturas recebidas": se ainda não deu nada, liga-se a esta despesa.
            if (entity.Status == SupplierInvoiceImportStatus.Approved)
                throw new ConflictException("pdf_ja_usado", "Este PDF já está ligado a outra compra ou despesa.");
        }
        else
        {
            var ext = Path.GetExtension(fileName).ToLowerInvariant() is { Length: > 1 and <= 5 } e ? e : ".pdf";
            var nome = Path.ChangeExtension(BuildFilename(despesa.Data, despesa.NumeroEncomenda), ext);
            var relativePath = await _storage.SaveAsync(tenantId, despesa.Fornecedor ?? "desconhecido", despesa.Data, nome, bytes, ct);
            entity = new SupplierInvoiceImport
            {
                TenantId = tenantId,
                PdfSha256 = sha256,
                PdfRelativePath = relativePath,
                PdfBytesSize = bytes.Length,
                EmailSubject = $"Anexado à despesa: {fileName}",
                EmailFrom = "manual-attach@repairdesk",
                EmailReceivedAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow,
            };
            await _repo.AddAsync(entity, ct);
        }

        // Os dados são os da despesa (o export do contabilista usa data, nº e fornecedor daqui).
        entity.FornecedorNameRaw ??= despesa.Fornecedor;
        entity.ParsedTotalCents = despesa.ValorCents;
        entity.ParsedDocumentDate = despesa.Data;
        entity.ParsedDocumentNumber = despesa.NumeroEncomenda ?? entity.ParsedDocumentNumber;
        entity.Status = SupplierInvoiceImportStatus.Approved;
        entity.DespesaId = despesaId;
        entity.ProcessedAt = DateTime.UtcNow;
        await _repo.SaveAsync(ct);

        await _audit.LogAsync(AuditAction.Update, nameof(SupplierInvoiceImport), entity.Id, new
        {
            operation = "supplier_invoice_attach_despesa",
            despesaId,
        }, ct: ct);
        return entity.Id;
    }

    public async Task<SupplierInvoiceImportDto> ApproveAsync(Guid importId, ApproveSupplierInvoiceRequest req, CancellationToken ct = default)
    {
        if (_tenant.TenantId is not { } tenantId)
            throw new ForbiddenException("tenant_required", "Sem tenant no contexto.");
        var entity = await _repo.FindByIdAsync(importId, ct) ?? throw new NotFoundException("SupplierInvoiceImport", importId);
        if (entity.TenantId != tenantId) throw new ForbiddenException("cross_tenant", "Não autorizado.");
        if (entity.Status == SupplierInvoiceImportStatus.Approved)
            throw new ConflictException("already_approved", "Esta importação já foi aprovada.");

        // Sprint 564: o fornecedor confirmado na aprovação (faturas que o leitor não conhece chegam sem ele).
        if (!string.IsNullOrWhiteSpace(req.Fornecedor)
            && !string.Equals(req.Fornecedor.Trim(), entity.Fornecedor?.Name, StringComparison.OrdinalIgnoreCase))
        {
            entity.FornecedorNameRaw = req.Fornecedor.Trim();
            entity.FornecedorId = await ResolveOrCreateFornecedorIdAsync(null, entity.FornecedorNameRaw, tenantId, ct);
            entity.Fornecedor = entity.FornecedorId is { } fid ? await _fornecedores.FindByIdAsync(fid, ct) : null;
        }

        // Sprint 573: intra-UE → autoliquidação (IVA 0 na fatura); senão o IVA indicado ou o lido do PDF.
        var reverseCharge = entity.Fornecedor?.IntraUe == true;
        var ivaLido = entity.ParsedSubtotalCents is { } sub && entity.ParsedTotalCents is { } tot && tot == req.ValorCents && sub > 0 && tot >= sub
            ? tot - sub : (int?)null;

        // Sprint 644: só é documento fiscal se a fatura estiver em nome da empresa (NIF no PDF). Sem NIF → só gestão.
        var semFaturaValida = !await TemNifProprioAsync(entity, tenantId, ct);
        var notas = semFaturaValida
            ? string.Join(" ", new[] { req.Notas, "Sem fatura válida (o PDF não tem o NIF da empresa) — só gestão, não dedutível." }.Where(s => !string.IsNullOrWhiteSpace(s)))
            : req.Notas;

        // Cria despesa real. Bruno pode ter editado o total/categoria no UI antes de aprovar.
        var despesa = await _despesas.CreateAsync(new Despesas.CreateDespesaRequest(
            Descricao: req.Descricao,
            Categoria: req.Categoria,
            ValorCents: req.ValorCents,
            Data: req.Data ?? entity.ParsedDocumentDate ?? entity.CreatedAt,
            Fornecedor: req.Fornecedor ?? entity.FornecedorNameRaw,
            NumeroEncomenda: req.NumeroEncomenda ?? entity.ParsedDocumentNumber,
            Notas: notas,
            ReverseCharge: reverseCharge,
            IvaCents: reverseCharge ? 0 : req.IvaCents ?? ivaLido,
            SemFaturaValida: semFaturaValida,
            Ambito: req.Ambito), ct);

        entity.Status = SupplierInvoiceImportStatus.Approved;
        entity.DespesaId = despesa.Id;
        entity.ProcessedAt = DateTime.UtcNow;

        // Sprint 564: os valores confirmados na aprovação passam a ser os da fatura. Faturas que o leitor
        // não conhece (Leroy, Ikea, Amazon…) chegam sem data/nº/fornecedor — sem isto iam para o export
        // pela data de upload e com fornecedor "desconhecido".
        entity.ParsedTotalCents = req.ValorCents;
        if (req.Data is { } data) entity.ParsedDocumentDate = data;
        if (!string.IsNullOrWhiteSpace(req.NumeroEncomenda)) entity.ParsedDocumentNumber = req.NumeroEncomenda.Trim();

        // Sprint 543: aprende a categoria deste fornecedor com a escolha do Bruno (last-wins —
        // a próxima fatura do mesmo fornecedor vem com esta categoria pré-selecionada no modal).
        // Sprint 649: fornecedor ainda sem tipo definido → as faturas dele passam a vir marcadas como despesa.
        if (entity.Fornecedor is { DefaultImportAction: DefaultImportAction.Auto } fd) fd.DefaultImportAction = DefaultImportAction.Despesa;
        if (entity.Fornecedor is not null && entity.Fornecedor.DefaultDespesaCategoria != req.Categoria)
        {
            entity.Fornecedor.DefaultDespesaCategoria = req.Categoria;
            _logger.LogInformation("Aprendi categoria de despesa do fornecedor {Name}: {Categoria}",
                entity.Fornecedor.Name, req.Categoria);
        }
        await _repo.SaveAsync(ct);

        await _audit.LogAsync(AuditAction.Update, nameof(SupplierInvoiceImport), entity.Id, new
        {
            operation = "supplier_invoice_approve",
            despesaId = despesa.Id,
            valorCents = req.ValorCents,
        }, ct: ct);

        return ToDto(entity);
    }

    /// <summary>
    /// Sprint 163b: re-corre o pipeline parser → fingerprint → LLM numa importação existente.
    /// Útil quando LLM agora está configurado mas o ingest original tinha items lixo (parser
    /// genérico), ou quando Bruno actualizou Fornecedor.MatchPatternsJson.
    ///
    /// NÃO duplica row — actualiza in-place: fornecedor + items + totals + confidence.
    /// Reseta Status para Pending para Bruno rever de novo. Audit log da operação.
    /// </summary>
    public async Task<SupplierInvoiceImportDto> ReprocessAsync(Guid importId, CancellationToken ct = default)
    {
        if (_tenant.TenantId is not { } tenantId)
            throw new ForbiddenException("tenant_required", "Sem tenant no contexto.");
        var entity = await _repo.FindByIdAsync(importId, ct) ?? throw new NotFoundException("SupplierInvoiceImport", importId);
        if (entity.TenantId != tenantId) throw new ForbiddenException("cross_tenant", "Não autorizado.");

        var pdfBytes = await _storage.ReadAsync(entity.PdfRelativePath, ct);

        // 03/12: «Ler outra vez» numa FOTO lê-a outra vez como imagem (o extrator de PDF falhava sempre nas fotos).
        if (MimeDeFoto(entity.PdfRelativePath) is { } mime)
        {
            if (!_llmParser.IsConfigured)
                throw new ValidationException("vision_not_configured", "A leitura de fotos precisa da IA configurada.");
            var r = await LerFotoAsync(pdfBytes, Path.GetFileName(entity.PdfRelativePath), mime, entity.FornecedorNameRaw, entity, ct);
            _logger.LogInformation("Reprocess (foto): id={Id} estado={Status}", entity.Id, r.Status);
            return ToDto(entity);
        }

        // Re-run parser + fingerprint + LLM (mesma lógica do IngestAsync sem o storage save).
        SupplierPdfParseResult? parsed = null;
        string? rawText = null;
        try
        {
            using var pdfStream = new MemoryStream(pdfBytes);
            var extracted = PdfTextExtractor.Extract(pdfStream, "supplier-invoice.pdf");
            rawText = extracted.Text;
            parsed = SupplierPdfParser.Parse(extracted.Text);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Reprocess: parser failed");
        }

        Guid? fornecedorId = null;
        var fornecedorNameRaw = parsed?.SupplierName;
        var nifProprio = await NifProprioAsync(tenantId, ct);
        if (await PorNifAsync(rawText, null, nifProprio, ct) is { } porNif)
        {
            fornecedorId = porNif.Id;
            fornecedorNameRaw = porNif.Name;
        }
        string? nifLlm = null;
        if (string.IsNullOrWhiteSpace(fornecedorNameRaw))
        {
            var pdfFirstChars = rawText is { Length: > 500 } ? rawText[..500] : rawText;
            var fp = await _fingerprinting.DetectAsync(emailMeta: null, pdfFirstChars, filename: null, ct);
            if (fp.Code is not null)
            {
                fornecedorNameRaw = fp.Name;
                fornecedorId = fp.FornecedorId;
            }
        }
        if (fornecedorId is null && !string.IsNullOrWhiteSpace(fornecedorNameRaw))
        {
            var existingForn = await PorNomeAsync(fornecedorNameRaw, ct);
            fornecedorId = existingForn?.Id;
        }

        var llmShouldFire = !string.IsNullOrWhiteSpace(rawText)
            && _llmParser.IsConfigured
            && (parsed?.Items is null || parsed.Items.Count == 0 || parsed.Confidence != ParseConfidence.High);
        if (llmShouldFire)
        {
            var llm = await _llmParser.ParseAsync(rawText!, ct);
            if (llm is not null && llm.Items.Count > 0)
            {
                parsed = new SupplierPdfParseResult(
                    SupplierName: parsed?.SupplierName ?? llm.SupplierName ?? fornecedorNameRaw,
                    OrderId: parsed?.OrderId ?? llm.OrderId,
                    TotalCents: parsed?.TotalCents ?? llm.TotalCents,
                    DateAdded: parsed?.DateAdded ?? llm.DocumentDate,
                    Confidence: llm.Confidence >= 0.7 ? ParseConfidence.High : ParseConfidence.Low,
                    Items: llm.Items.Select(i => new SupplierPdfItem(
                        Description: i.Description,
                        Quantity: i.Quantity,
                        LineTotalCents: i.LineTotalCents,
                        Sku: i.SupplierSku)).ToList());
                if (string.IsNullOrWhiteSpace(fornecedorNameRaw)) fornecedorNameRaw = llm.SupplierName;
                nifLlm = llm.SupplierVatId;
            }
        }

        // Sprint 171: validation pós-parse.
        IReadOnlyList<string> reprocessWarnings;
        (parsed, reprocessWarnings) = ParseValidator.Apply(parsed);
        reprocessWarnings = [.. reprocessWarnings, .. ParseValidator.DocumentWarnings(rawText)];

        // Sprint 526: find-or-create fornecedor também no reprocess (re-corre importações órfãs).
        fornecedorId = await ResolveOrCreateFornecedorIdAsync(fornecedorId, fornecedorNameRaw, tenantId, ct);
        await AprenderNifAsync(fornecedorId, NifFornecedor.DoEmitente(rawText, nifProprio) ?? nifLlm, nifProprio, ct);
        reprocessWarnings =[.. reprocessWarnings, .. await AvisosFornecedorAsync(fornecedorId, fornecedorNameRaw, ct)];

        parsed = SoSkusDoTexto(parsed, rawText);

        // Update in-place.
        entity.FornecedorNameRaw = fornecedorNameRaw;
        entity.FornecedorId = fornecedorId;
        entity.ParsedTotalCents = parsed?.TotalCents;
        entity.ParsedDocumentNumber = parsed?.OrderId;
        entity.ParsedOrderReference = parsed?.OrderReference;
        entity.ParsedDocumentDate = parsed?.DateAdded;
        entity.ParsedItemsJson = parsed?.Items is { Count: > 0 } items
            ? System.Text.Json.JsonSerializer.Serialize(items)
            : null;
        entity.ParseConfidence = parsed?.Confidence.ToString();
        entity.ParseWarningsJson = reprocessWarnings.Count > 0 ? System.Text.Json.JsonSerializer.Serialize(reprocessWarnings) : null;
        entity.Status = SupplierInvoiceImportStatus.Pending;
        entity.ProcessedAt = null;
        await _repo.SaveAsync(ct);

        await _audit.LogAsync(AuditAction.Update, nameof(SupplierInvoiceImport), entity.Id, new
        {
            operation = "supplier_invoice_reprocess",
            fornecedor = fornecedorNameRaw,
            items = parsed?.Items.Count ?? 0,
            confidence = parsed?.Confidence.ToString(),
        }, ct: ct);

        _logger.LogInformation("Reprocess: id={Id} fornecedor={F} items={C} confidence={Conf}",
            entity.Id, fornecedorNameRaw, parsed?.Items.Count ?? 0, parsed?.Confidence);
        return ToDto(entity);
    }

    /// <summary>
    /// Sprint 163b: lista importações HISTÓRICAS (Approved + Rejected + Failed) para tab
    /// "Histórico" na UI. Bruno vê o que já processou + pode chamar Reprocess.
    /// </summary>
    public async Task<IReadOnlyList<SupplierInvoiceImportDto>> ListHistoryAsync(int take, CancellationToken ct = default)
    {
        if (_tenant.TenantId is not { } tenantId)
            throw new ForbiddenException("tenant_required", "Sem tenant no contexto.");
        var entities = await _repo.ListHistoryAsync(tenantId, take, ct);
        return entities.Select(ToDto).ToList();
    }

    /// <summary>
    /// Sprint 160: aprovar items como Stock. Crie/incrementa Parts + PartMovimento Entrada.
    /// SkuMapping aprende para que futuras importações do mesmo fornecedor sugiram automaticamente.
    /// </summary>
    public async Task<SupplierInvoiceImportDto> RejectAsync(Guid importId, string? reason, CancellationToken ct = default)
    {
        if (_tenant.TenantId is not { } tenantId)
            throw new ForbiddenException("tenant_required", "Sem tenant no contexto.");
        var entity = await _repo.FindByIdAsync(importId, ct) ?? throw new NotFoundException("SupplierInvoiceImport", importId);
        if (entity.TenantId != tenantId) throw new ForbiddenException("cross_tenant", "Não autorizado.");
        if (entity.Status == SupplierInvoiceImportStatus.Approved)
            throw new ConflictException("already_approved", "Não podes rejeitar uma importação já aprovada — anula a Despesa primeiro.");

        entity.Status = SupplierInvoiceImportStatus.Rejected;
        entity.RejectionReason = string.IsNullOrWhiteSpace(reason) ? "(sem motivo)" : reason.Trim();
        entity.ProcessedAt = DateTime.UtcNow;
        await _repo.SaveAsync(ct);

        await _audit.LogAsync(AuditAction.Update, nameof(SupplierInvoiceImport), entity.Id, new
        {
            operation = "supplier_invoice_reject",
            reason = entity.RejectionReason,
        }, ct: ct);

        return ToDto(entity);
    }

    public async Task<(byte[] Zip, string Filename)> ExportZipAsync(DateTime from, DateTime to, Guid? fornecedorId = null, FaturaExportTipo tipo = FaturaExportTipo.Todas, CancellationToken ct = default)
    {
        if (_tenant.TenantId is not { } tenantId)
            throw new ForbiddenException("tenant_required", "Sem tenant no contexto.");
        // Para o contabilista: queremos só as aprovadas (rejeitadas/pending não interessam fiscalmente).
        // Sprint 563: "to" é o último dia incluído; o filtro é pela data do documento.
        var inicio = from.Date;
        var fim = to.Date.AddDays(1);
        IReadOnlyList<SupplierInvoiceImport> entities = await _repo.ListByDateRangeAsync(tenantId, inicio, fim, SupplierInvoiceImportStatus.Approved, ct);
        // Sprint 564: export de um só fornecedor (pedido do Bruno: por mês, trimestre e fornecedor).
        if (fornecedorId is { } fid) entities = entities.Where(e => e.FornecedorId == fid).ToList();
        // Sprint 564b: aprovada sem despesa = compra de stock (CompraDocumento); com despesa = custo do negócio.
        // Sprint 688: fatura mista (compra com despesas ligadas) — um só PDF, que entra nos dois exports e
        // aparece uma vez no «Todas», marcado «Mista» no índice.
        var mistas = await _repo.ImportsMistosAsync(entities.Select(e => e.Id).ToList(), ct);
        if (tipo == FaturaExportTipo.Compras) entities = entities.Where(e => e.DespesaId is null || mistas.Contains(e.Id)).ToList();
        else if (tipo == FaturaExportTipo.Despesas) entities = entities.Where(e => e.DespesaId is not null || mistas.Contains(e.Id)).ToList();
        var ficheiros = NomesNoZip(entities);
        var zip = await _storage.CreateZipAsync(tenantId, entities.Select(e => (e.PdfRelativePath, ficheiros[e.Id])), ct);
        zip = JuntarIndice(zip, entities, ficheiros, mistas);
        var sufixo = (tipo == FaturaExportTipo.Todas ? "" : "_" + tipo.ToString().ToLowerInvariant())
            + (fornecedorId is null ? "" : "_" + NomeSeguro(entities.FirstOrDefault()?.Fornecedor?.Name ?? "fornecedor"));
        var filename = $"Faturas-fornecedor_{inicio:yyyy-MM-dd}_a_{to.Date:yyyy-MM-dd}{sufixo}.zip";
        return (zip, filename);
    }

    /// <summary>
    /// Sprint 564: "2026-10/Leroy Merlin/2026-10-17 FT 20260435201-006106.pdf" — pela data, fornecedor e nº da
    /// fatura (os confirmados na aprovação), não pelo caminho de upload. Nomes repetidos ganham " (2)".
    /// </summary>
    private static Dictionary<Guid, string> NomesNoZip(IEnumerable<SupplierInvoiceImport> faturas)
    {
        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nomes = new Dictionary<Guid, string>();
        foreach (var f in faturas)
        {
            var data = f.ParsedDocumentDate ?? f.CreatedAt;
            var fornecedor = NomeSeguro(f.Fornecedor?.Name ?? f.FornecedorNameRaw ?? "Sem fornecedor");
            var doc = NomeSeguro(f.ParsedDocumentNumber ?? "fatura");
            var extensao = Path.GetExtension(f.PdfRelativePath) is { Length: > 0 } ext ? ext : ".pdf";
            var baseNome = $"{data:yyyy-MM}/{fornecedor}/{data:yyyy-MM-dd} {doc}";
            var nome = baseNome + extensao;
            for (var i = 2; !usados.Add(nome); i++) nome = $"{baseNome} ({i}){extensao}";
            nomes[f.Id] = nome;
        }
        return nomes;
    }

    private static string NomeSeguro(string s)
    {
        var invalidos = Path.GetInvalidFileNameChars();
        var limpo = new string(s.Trim().Select(c => c is '/' or '\\' || invalidos.Contains(c) ? '-' : c).ToArray());
        return limpo.Length > 80 ? limpo[..80].TrimEnd() : limpo;
    }

    /// <summary>Sprint 563: "indice.csv" no ZIP — uma linha por fatura (fornecedor, nº, data, total, compra/despesa).</summary>
    private static byte[] JuntarIndice(byte[] zip, IReadOnlyList<SupplierInvoiceImport> faturas, IReadOnlyDictionary<Guid, string> ficheiros, IReadOnlySet<Guid> mistas)
    {
        static string Csv(string? v) => v is null ? "" : v.Contains(';') || v.Contains('"') ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
        var sb = new System.Text.StringBuilder("ficheiro;fornecedor;documento;data;total;destino\r\n");
        foreach (var f in faturas)
            sb.Append(string.Join(';',
                Csv(ficheiros[f.Id]),
                Csv(f.Fornecedor?.Name ?? f.FornecedorNameRaw),
                Csv(f.ParsedDocumentNumber),
                (f.ParsedDocumentDate ?? f.CreatedAt).ToString("yyyy-MM-dd"),
                f.ParsedTotalCents is { } c ? (c / 100m).ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("pt-PT")) : "",
                mistas.Contains(f.Id) ? "Mista (compra + despesa)" : f.DespesaId is null ? "Compra" : "Despesa")).Append("\r\n");

        using var ms = new MemoryStream();
        ms.Write(zip);
        using (var archive = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = archive.CreateEntry("indice.csv");
            using var w = new StreamWriter(entry.Open(), new System.Text.UTF8Encoding(true));
            w.Write(sb.ToString());
        }
        return ms.ToArray();
    }

    /// <summary>
    /// Sprint 526: garante que existe um Fornecedor ligado ao import (find-or-create por nome).
    /// Antes, imports de fornecedores novos (ex: Utopya) ficavam órfãos (FornecedorId null) — não
    /// apareciam em Definições>Fornecedores nem podiam ser marcados intra-UE, logo o IVA reverse-charge
    /// nunca era carimbado. Fornecedores B2B intra-UE conhecidos ficam IntraUe=true por defeito
    /// (override sempre possível no toggle do fornecedor).
    /// </summary>
    /// <summary>
    /// Sprint 562: fornecedor UE conhecido registado como nacional faria as linhas levar 23% de IVA na
    /// compra — avisa em vez de corrigir sozinho (o regime é uma decisão fiscal do utilizador).
    /// </summary>
    private async Task<IReadOnlyList<string>> AvisosFornecedorAsync(Guid? fornecedorId, string? nome, CancellationToken ct)
    {
        if (fornecedorId is not { } id || !IntraUeSuppliers.IsKnownIntraUe(nome)) return [];
        var f = await _fornecedores.FindByIdAsync(id, ct);
        return f is not null && f.RegimeIva == RegimeIvaFornecedor.Nacional
            ? [$"O fornecedor \"{f.Name}\" está registado como nacional, mas é da UE — muda o regime para \"UE — autoliquidação\" em Definições → Fornecedores antes de criar a compra."]
            : [];
    }

    /// <summary>
    /// Sprint 581: o SKU que a IA devolve só fica se aparecer mesmo no texto do PDF (sem espaços nem pontuação) — um SKU
    /// inventado ligava compras ao artigo errado.
    /// </summary>
    private static SupplierPdfParseResult? SoSkusDoTexto(SupplierPdfParseResult? parsed, string? rawText)
    {
        if (parsed?.Items is not { Count: > 0 } items || !items.Any(i => i.Sku is not null)) return parsed;
        static string Compacto(string s) => new(s.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        var texto = Compacto(rawText ?? string.Empty);
        return parsed with
        {
            Items = items.Select(i => i.Sku is { } sku && (Compacto(sku) is not { Length: >= 3 } c || !texto.Contains(c, StringComparison.Ordinal))
                ? i with { Sku = null } : i).ToList(),
        };
    }

    /// <summary>
    /// Sprint 644: o PDF tem o NIF da empresa (com ou sem «PT», com espaços)? Sem NIF configurado, sem PDF legível
    /// ou foto (sem texto) → assume que sim, para não tirar do fiscal por falta de dados.
    /// </summary>
    private async Task<bool> TemNifProprioAsync(SupplierInvoiceImport entity, Guid tenantId, CancellationToken ct)
    {
        var nif = new string((await NifProprioAsync(tenantId, ct) ?? string.Empty).Where(char.IsDigit).ToArray());
        if (nif.Length < 9 || string.IsNullOrEmpty(entity.PdfRelativePath)) return true;
        try
        {
            var bytes = await _storage.ReadAsync(entity.PdfRelativePath, ct);
            using var ms = new MemoryStream(bytes);
            var texto = PdfTextExtractor.Extract(ms, "supplier-invoice.pdf").Text;
            if (string.IsNullOrWhiteSpace(texto)) return true;
            var soDigitos = new string(texto.Where(char.IsDigit).ToArray());
            return soDigitos.Contains(nif, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Não consegui ler o PDF {Id} para confirmar o NIF", entity.Id);
            return true;
        }
    }

    /// <summary>Sprint 579: o NIF do próprio negócio — aparece em todas as faturas como cliente, nunca é o emitente.</summary>
    private async Task<string?> NifProprioAsync(Guid tenantId, CancellationToken ct)
        => _tenants is null ? null : (await _tenants.FindByIdAsync(tenantId, ct))?.Nif;

    /// <summary>O emitente lido é o próprio negócio: o NIF do emitente (LLM) é o nosso, ou o nome é o nome legal.</summary>
    private async Task<bool> EmitidaPeloProprioAsync(Guid tenantId, string? nifEmitente, string? nomeEmitente, CancellationToken ct)
    {
        if (_tenants is null) return false;
        var t = await _tenants.FindByIdAsync(tenantId, ct);
        if (t is null) return false;
        if (NifFornecedor.Chave(nifEmitente) is { } n && n == NifFornecedor.Chave(t.Nif)) return true;
        static string Simples(string? s) => new((s ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        var nome = Simples(nomeEmitente);
        return nome.Length >= 8 && nome == Simples(t.LegalName);
    }

    /// <summary>
    /// Sprint 579: fornecedor conhecido identificado pelo NIF — o lido pelo LLM (foto) ou, num PDF, o que
    /// aparece no texto. Null se nenhum ou ambíguo (aí decide o nome, como antes).
    /// </summary>
    /// <summary>
    /// 20/11: nome lido na fatura → fornecedor. Primeiro igual; senão o nome da fatura começa pelo do fornecedor
    /// (só letras/dígitos, ≥ 5): «TUDO4MOBILE - Import. Export. Unip. Lda.» → «Tudo4Mobile». Se dois servirem, fica o mais longo.
    /// </summary>
    private async Task<Fornecedor?> PorNomeAsync(string nome, CancellationToken ct)
    {
        if (await _fornecedores.FindByNameAsync(nome, ct) is { } igual) return igual;
        return FornecedorPorPrefixo(await _fornecedores.ListByTenantAsync(includeInactive: false, ct), nome);
    }

    public static Fornecedor? FornecedorPorPrefixo(IEnumerable<Fornecedor> fornecedores, string nome)
    {
        static string Norm(string? s) => new string((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        var alvo = Norm(nome);
        if (alvo.Length < 5) return null;
        return fornecedores
            .Select(f => (f, n: Norm(f.Name)))
            .Where(x => x.n.Length >= 5 && alvo.StartsWith(x.n, StringComparison.Ordinal))
            .OrderByDescending(x => x.n.Length)
            .Select(x => x.f)
            .FirstOrDefault();
    }

    private async Task<Fornecedor?> PorNifAsync(string? texto, string? nifEmitente, string? nifProprio, CancellationToken ct)
    {
        var conhecidos = (await _fornecedores.ListByTenantAsync(includeInactive: true, ct)).Where(f => f.Nif is not null).ToList();
        if (conhecidos.Count == 0) return null;
        if (NifFornecedor.Chave(nifEmitente) is { } chave)
            return chave == NifFornecedor.Chave(nifProprio) ? null
                : conhecidos.FirstOrDefault(f => NifFornecedor.Chave(f.Nif) == chave);
        return NifFornecedor.Encontrar(conhecidos, texto, nifProprio);
    }

    /// <summary>
    /// Sprint 579: o fornecedor ainda sem NIF aprende-o da fatura (só se plausível, não for o do próprio
    /// negócio e nenhum outro fornecedor o tiver — aí são repetidos para juntar, não se adivinha).
    /// </summary>
    private async Task AprenderNifAsync(Guid? fornecedorId, string? nif, string? nifProprio, CancellationToken ct)
    {
        if (fornecedorId is not { } id || !NifFornecedor.Plausivel(nif)) return;
        var chave = NifFornecedor.Chave(nif);
        if (chave == NifFornecedor.Chave(nifProprio)) return;
        var f = await _fornecedores.FindByIdAsync(id, ct);
        if (f is null || f.Nif is not null) return;
        var outros = await _fornecedores.ListByTenantAsync(includeInactive: true, ct);
        if (outros.Any(o => o.Id != id && NifFornecedor.Chave(o.Nif) == chave))
        {
            _logger.LogInformation("NIF {Nif} já pertence a outro fornecedor — {Name} fica sem NIF (repetido a juntar)", chave, f.Name);
            return;
        }
        f.Nif = NifFornecedor.Normalizar(nif);
        await _fornecedores.SaveAsync(ct);
        _logger.LogInformation("Fornecedor {Name} aprendeu o NIF {Nif} da fatura", f.Name, f.Nif);
    }

    private async Task<Guid?> ResolveOrCreateFornecedorIdAsync(Guid? currentId, string? nameRaw, Guid tenantId, CancellationToken ct)
    {
        if (currentId is not null) return currentId;
        if (string.IsNullOrWhiteSpace(nameRaw)) return null;

        var nome = nameRaw.Trim();
        var existing = await PorNomeAsync(nome, ct); // 20/11: não cria «TUDO4MOBILE - Import…» ao lado de «Tudo4Mobile»
        if (existing is not null)
        {
            // Sprint 543: fornecedor já existia mas ainda sem regra de categoria → bootstrap da
            // lista conhecida (ex: Anthropic criado antes desta feature passa a sugerir Software).
            if (existing.DefaultDespesaCategoria is null
                && KnownDespesaSuppliers.SuggestCategoria(nome) is { } sugerida)
            {
                existing.DefaultDespesaCategoria = sugerida;
                await _fornecedores.SaveAsync(ct);
            }
            return existing.Id;
        }

        var novo = new Fornecedor
        {
            TenantId = tenantId,
            Name = nome.Length > 200 ? nome[..200] : nome,
            RegimeIva = IntraUeSuppliers.IsKnownIntraUe(nome) ? RegimeIvaFornecedor.UeAutoliquidacao : RegimeIvaFornecedor.Nacional,
            // Sprint 543: 1ª fatura de fornecedor conhecido já vem com categoria sugerida.
            DefaultDespesaCategoria = KnownDespesaSuppliers.SuggestCategoria(nome),
            Active = true,
        };
        await _fornecedores.AddAsync(novo, ct);
        await _fornecedores.SaveAsync(ct);
        _logger.LogInformation("Auto-criado Fornecedor '{Name}' (intraUe={IntraUe}, categoria={Cat}) a partir de import de fatura",
            novo.Name, novo.IntraUe, novo.DefaultDespesaCategoria);
        return novo.Id;
    }

    private static SupplierInvoiceImportDto ToDto(SupplierInvoiceImport x) => new(
        x.Id,
        x.FornecedorId,
        x.Fornecedor != null ? x.Fornecedor.Name : x.FornecedorNameRaw,
        x.ParsedDocumentNumber,
        x.ParsedDocumentDate,
        x.ParsedTotalCents,
        x.Status.ToString(),
        x.ParseConfidence,
        x.CreatedAt,
        x.PdfRelativePath,
        // Sprint 520: inclui os items parseados (versão leve, sem fuzzy matches) para o Histórico de
        // Compras·Fornecedores poder mostrar, por fatura, exactamente o que o parser extraiu.
        Items: ParseItemsLight(x.ParsedItemsJson),
        FornecedorDefaultAction: x.Fornecedor?.DefaultImportAction.ToString().ToLowerInvariant(),
        FornecedorDefaultDespesaCategoria: (int?)x.Fornecedor?.DefaultDespesaCategoria,
        Warnings: ParseWarnings(x.ParseWarningsJson));

    /// <summary>Sprint 560: avisos da leitura (totais que não batem, documento de formação…) para a UI.</summary>
    private static IReadOnlyList<string> ParseWarnings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<string>>(json) ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>
    /// Sprint 520: desserializa os items parseados SEM fuzzy matching (rápido, sem ir à BD) — para o
    /// histórico de importações mostrar o que o parser extraiu de cada fatura.
    /// </summary>
    private static IReadOnlyList<SupplierInvoiceItemDto>? ParseItemsLight(string? parsedItemsJson)
    {
        if (string.IsNullOrWhiteSpace(parsedItemsJson)) return null;
        SupplierPdfItem[]? items;
        try { items = System.Text.Json.JsonSerializer.Deserialize<SupplierPdfItem[]>(parsedItemsJson); }
        catch { return null; }
        if (items is null || items.Length == 0) return null;
        return items.Select(item => new SupplierInvoiceItemDto(
            item.Description,
            item.Quantity,
            item.LineTotalCents,
            item.Brand,
            item.Model,
            ClassifyItemDescription(item.Description, item.Quantity > 0 ? item.LineTotalCents / item.Quantity : item.LineTotalCents).ToString(),
            item.Sku)).ToList();
    }

    private static string ComputeSha256(byte[] bytes)
    {
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string BuildFilename(DateTime docDate, string? documentNumber)
    {
        var datePart = docDate.ToString("yyyy-MM-dd");
        var docPart = string.IsNullOrWhiteSpace(documentNumber)
            ? Guid.NewGuid().ToString("N")[..8]
            : documentNumber.Replace('/', '-').Replace('\\', '-');
        return $"{datePart}_{docPart}.pdf";
    }
}
