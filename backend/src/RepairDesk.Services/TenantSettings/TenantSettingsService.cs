using RepairDesk.Common.Helpers;
using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Entities;
using RepairDesk.Core.Exceptions;

namespace RepairDesk.Services.TenantSettings;

public interface ITenantSettingsService
{
    Task<TenantSettingsDto> GetMineAsync(CancellationToken ct = default);
    Task<TenantSettingsDto> UpdateMineAsync(UpdateTenantSettingsRequest req, CancellationToken ct = default);
    Task<OnboardingStatusDto> GetOnboardingStatusAsync(CancellationToken ct = default);
    Task<OnboardingStatusDto> CompleteOnboardingAsync(CancellationToken ct = default);
}

public class TenantSettingsService : ITenantSettingsService
{
    private readonly ITenantRepository _repo;
    private readonly IClienteRepository _clientes;
    private readonly IVendaRepository _vendas;
    private readonly ITenantContext _tenantContext;

    public TenantSettingsService(
        ITenantRepository repo,
        IClienteRepository clientes,
        IVendaRepository vendas,
        ITenantContext tenantContext)
    {
        _repo = repo;
        _clientes = clientes;
        _vendas = vendas;
        _tenantContext = tenantContext;
    }

    public async Task<TenantSettingsDto> GetMineAsync(CancellationToken ct = default)
    {
        var tenant = await RequireCurrentTenantAsync(ct);
        return ToDto(tenant);
    }

    public async Task<TenantSettingsDto> UpdateMineAsync(UpdateTenantSettingsRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationException("name_required", "Nome obrigatório.");

        var nifClean = Clean(req.Nif);
        if (!string.IsNullOrWhiteSpace(nifClean) && !NifValidator.IsValid(nifClean))
            throw new ValidationException("nif_invalid", "NIF inválido — verifica os 9 dígitos e o check-digit.");

        var tenant = await RequireCurrentTenantAsync(ct);

        tenant.Name = req.Name.Trim();
        tenant.LegalName = Clean(req.LegalName);
        tenant.Nif = nifClean;
        tenant.Address = Clean(req.Address);
        tenant.PostalCode = Clean(req.PostalCode);
        tenant.Locality = Clean(req.Locality);
        tenant.Country = string.IsNullOrWhiteSpace(req.Country) ? "PT" : req.Country.Trim().ToUpperInvariant();
        tenant.Phone = Clean(req.Phone);
        tenant.Email = Clean(req.Email);
        var emailPedidos = Clean(req.EmailPedidos);
        if (emailPedidos is not null && !RepairDesk.Core.Validation.EmailCliente.Valido(emailPedidos))
            throw new ValidationException("email_pedidos_invalido", "O email para pedidos de clientes não parece válido.");
        tenant.EmailPedidos = emailPedidos;
        tenant.Website = Clean(req.Website);
        tenant.Iban = Clean(req.Iban)?.Replace(" ", "").ToUpperInvariant();
        tenant.CaePrincipal = Clean(req.CaePrincipal);
        tenant.CaeSecundarios = Clean(req.CaeSecundarios);
        tenant.RegimeFiscal = req.RegimeFiscal;
        tenant.TermosCondicoes = Clean(req.TermosCondicoes);
        tenant.LogoUrl = Clean(req.LogoUrl);
        tenant.PrimaryColor = Clean(req.PrimaryColor);
        tenant.GarantiaDiasDefault = Math.Clamp(req.GarantiaDiasDefault <= 0 ? 90 : req.GarantiaDiasDefault, 1, 3650);
        tenant.GarantiaCoberturaDefault = Clean(req.GarantiaCoberturaDefault);
        tenant.GarantiaExclusoesDefault = Clean(req.GarantiaExclusoesDefault);
        // DL 84/2021: 3 anos (1095 dias) minimo legal para consumo; 18 meses (540) o minimo
        // permitido em refurbished se contratualizado expressamente. Sprint 127: granularidade
        // por condicao (Novo via Default, OpenBox/Recondicionado/Usado separados).
        tenant.GarantiaVendaDiasDefault = Math.Clamp(req.GarantiaVendaDiasDefault <= 0 ? 1095 : req.GarantiaVendaDiasDefault, 540, 3650);
        tenant.GarantiaVendaOpenBoxDias = Math.Clamp(req.GarantiaVendaOpenBoxDias <= 0 ? 730 : req.GarantiaVendaOpenBoxDias, 540, 3650);
        tenant.GarantiaVendaRecondicionadoDias = Math.Clamp(req.GarantiaVendaRecondicionadoDias <= 0 ? 540 : req.GarantiaVendaRecondicionadoDias, 540, 3650);
        tenant.GarantiaVendaUsadoDias = Math.Clamp(req.GarantiaVendaUsadoDias <= 0 ? 540 : req.GarantiaVendaUsadoDias, 540, 3650);
        tenant.GarantiaVendaCoberturaDefault = Clean(req.GarantiaVendaCoberturaDefault);
        tenant.GarantiaVendaExclusoesDefault = Clean(req.GarantiaVendaExclusoesDefault);
        tenant.GoogleReviewUrl = Clean(req.GoogleReviewUrl);

        // Sprint 175b: retention. NULL = nunca apaga. Min 1 dia, max 36500 (100 anos).
        tenant.RetentionRejectedDays = ClampNullable(req.RetentionRejectedDays, 1, 36500);
        tenant.RetentionFailedDays = ClampNullable(req.RetentionFailedDays, 1, 36500);
        tenant.RetentionApprovedPdfDays = ClampNullable(req.RetentionApprovedPdfDays, 1, 36500);

        await _repo.SaveAsync(ct);
        return ToDto(tenant);
    }

    private static int? ClampNullable(int? value, int min, int max)
    {
        if (value is null) return null;
        if (value <= 0) return null; // permite 0 → trata como NULL (sem retention)
        return Math.Clamp(value.Value, min, max);
    }

    public async Task<OnboardingStatusDto> GetOnboardingStatusAsync(CancellationToken ct = default)
    {
        var tenant = await RequireCurrentTenantAsync(ct);
        return await BuildOnboardingStatusAsync(tenant, ct);
    }

    public async Task<OnboardingStatusDto> CompleteOnboardingAsync(CancellationToken ct = default)
    {
        var tenant = await RequireCurrentTenantAsync(ct);
        tenant.OnboardingCompletado = true;
        await _repo.SaveAsync(ct);
        return await BuildOnboardingStatusAsync(tenant, ct);
    }

    private async Task<Tenant> RequireCurrentTenantAsync(CancellationToken ct)
    {
        if (_tenantContext.TenantId is not { } tenantId)
            throw new ValidationException("no_tenant_context", "Sem contexto de tenant.");

        var tenant = await _repo.FindByIdAsync(tenantId, ct)
            ?? throw new NotFoundException("Tenant", tenantId);
        return tenant;
    }

    private static string? Clean(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private async Task<OnboardingStatusDto> BuildOnboardingStatusAsync(Tenant tenant, CancellationToken ct)
    {
        var empresaCompleta = !string.IsNullOrWhiteSpace(tenant.Name);
        var clienteCriado = await _clientes.AnyAsync(ct);
        var reparacaoCriada = await _vendas.AnyAsync(ct);
        var completed = tenant.OnboardingCompletado;
        var currentStep = completed
            ? 5
            : !empresaCompleta
                ? 1
                : !clienteCriado
                    ? 2
                    : !reparacaoCriada
                        ? 3
                        : 4;

        return new OnboardingStatusDto(
            completed,
            empresaCompleta,
            clienteCriado,
            reparacaoCriada,
            DashboardVisto: completed,
            EquipaConvidada: completed,
            CurrentStep: currentStep,
            TotalSteps: 5);
    }

    private static TenantSettingsDto ToDto(Tenant t) => new(
        t.Id,
        t.Name,
        t.LegalName,
        t.Nif,
        t.Address,
        t.PostalCode,
        t.Locality,
        t.Country,
        t.Phone,
        t.Email,
        t.Website,
        t.Iban,
        t.CaePrincipal,
        t.CaeSecundarios,
        t.RegimeFiscal,
        t.TermosCondicoes,
        t.LogoUrl,
        t.PrimaryColor,
        t.OnboardingCompletado,
        t.GarantiaDiasDefault,
        t.GarantiaCoberturaDefault,
        t.GarantiaExclusoesDefault,
        t.GarantiaVendaDiasDefault,
        t.GarantiaVendaOpenBoxDias,
        t.GarantiaVendaRecondicionadoDias,
        t.GarantiaVendaUsadoDias,
        t.GarantiaVendaCoberturaDefault,
        t.GarantiaVendaExclusoesDefault,
        t.GoogleReviewUrl,
        t.RetentionRejectedDays,
        t.RetentionFailedDays,
        t.RetentionApprovedPdfDays,
        t.EmailPedidos);
}
