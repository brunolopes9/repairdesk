using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using RepairDesk.API.Backups;
using RepairDesk.API.HostedServices;
using RepairDesk.API.Infrastructure;
using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Entities;
using RepairDesk.DAL.Persistence;
using RepairDesk.Infrastructure.At;
using RepairDesk.Infrastructure.Storage;
using RepairDesk.Services.Auth;
using RepairDesk.Services.Audit;
using RepairDesk.Services.Clientes;
using RepairDesk.Services.Despesas;
using RepairDesk.Services.Documents;
using RepairDesk.Services.Push;
using RepairDesk.Services.PublicPortal;
using RepairDesk.Services.Reparacoes;
using RepairDesk.Services.TenantSettings;
using RepairDesk.Services.TenantPreferences;
using RepairDesk.Services.Vendas;
using Serilog;

#pragma warning disable CA1852 // Program class is referenced by Mvc.Testing

Log.Logger = RepairDeskSerilog.CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    // Sprint 250 (Doc 75 área 11 P0): Sentry para captura de exceptions não-tratadas.
    // Env-gated — sem SENTRY_DSN o SDK é no-op e não envia nada. Bruno mete o DSN
    // como secret no docker-compose.prod.yml (Sentry__Dsn) quando a infra estiver pronta.
    var sentryDsn = builder.Configuration["Sentry:Dsn"];
    if (!string.IsNullOrWhiteSpace(sentryDsn))
    {
        builder.WebHost.UseSentry(o =>
        {
            o.Dsn = sentryDsn;
            o.Environment = builder.Environment.EnvironmentName;
            o.TracesSampleRate = builder.Environment.IsProduction() ? 0.1 : 0.0;
            // Não envia HTTP request body por defeito (PII risk). Bruno active manualmente
            // via env var se precisar de debug profundo.
            o.MaxRequestBodySize = Sentry.Extensibility.RequestSize.None;
            o.SendDefaultPii = false;
            o.AttachStacktrace = true;
            o.Release = typeof(Program).Assembly.GetName().Version?.ToString();
        });
    }

    builder.Host.UseSerilog(RepairDeskSerilog.Configure);

    builder.Services.AddHttpContextAccessor();

    // DataProtection: persistir keys em volume montado para sobreviverem a rebuilds do container.
    // Sem isto, cada rebuild gera novas keys e os secrets cifrados em DB (chaves de API, etc)
    // tornam-se ilegiveis (CryptographicException: key was not found in the key ring).
    var dpKeysPath = builder.Configuration["DataProtection:KeysPath"] ?? "/data/dp-keys";
    if (!builder.Environment.IsEnvironment("Testing"))
    {
        try { Directory.CreateDirectory(dpKeysPath); } catch { /* ignore — bind mount tratara */ }
        builder.Services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(dpKeysPath))
            .SetApplicationName("RepairDesk");
    }
    else
    {
        builder.Services.AddDataProtection().SetApplicationName("RepairDesk");
    }

    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.Configure<MetricsOptions>(builder.Configuration.GetSection(MetricsOptions.SectionName));
    builder.Services.Configure<BackupOptions>(builder.Configuration.GetSection(BackupOptions.SectionName));
    builder.Services.Configure<RefreshTokenCleanupOptions>(builder.Configuration.GetSection(RefreshTokenCleanupOptions.SectionName));
    builder.Services.Configure<AtNifLookupOptions>(builder.Configuration.GetSection(AtNifLookupOptions.SectionName));
    builder.Services.Configure<PushOptions>(builder.Configuration.GetSection(PushOptions.SectionName));
    builder.Services.AddScoped<ITenantContext, HttpTenantContext>();
    builder.Services.AddScoped<RepairDesk.API.Infrastructure.AcessosEmpresaService>(); // Sprint 606
    builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();

    var redisConnection = builder.Configuration["Redis:Connection"];
    if (!builder.Environment.IsEnvironment("Testing") && !string.IsNullOrWhiteSpace(redisConnection))
    {
        builder.Services.AddStackExchangeRedisCache(o =>
        {
            o.Configuration = redisConnection;
            o.InstanceName = "repairdesk:";
        });
    }
    else
    {
        builder.Services.AddDistributedMemoryCache();
    }

    if (!builder.Environment.IsEnvironment("Testing"))
    {
        var connStr = builder.Configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default not configured.");

        // Sprint 674: o interceptor acorda a loja do site quando muda algo que ela mostra.
        builder.Services.AddDbContext<AppDbContext>((sp, opt) =>
            opt.UseSqlServer(connStr, sql =>
                sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
               .AddInterceptors(sp.GetRequiredService<RepairDesk.DAL.Persistence.LojaMudancasInterceptor>()));
    }

    // Identity
    builder.Services
        .AddIdentityCore<AppUser>(o =>
        {
            o.Password.RequiredLength = 8;
            o.Password.RequireDigit = true;
            o.Password.RequireLowercase = true;
            o.Password.RequireUppercase = true;
            o.Password.RequireNonAlphanumeric = false;
            o.User.RequireUniqueEmail = true;
            o.Lockout.MaxFailedAccessAttempts = 5;
            o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        })
        .AddRoles<AppRole>()
        .AddEntityFrameworkStores<AppDbContext>()
        .AddDefaultTokenProviders();

    // JWT auth — TokenValidationParameters configured lazily via IOptions<JwtOptions>
    builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
    builder.Services.AddSingleton<Microsoft.Extensions.Options.IConfigureOptions<JwtBearerOptions>, ConfigureJwtBearerOptions>();

    // Sprint 71: PolicyScheme "Multi" decide entre JWT (utilizadores) e ApiKey (integrações servidor-a-servidor).
    builder.Services
        .AddAuthentication("Multi")
        .AddJwtBearer()
        .AddScheme<RepairDesk.API.Infrastructure.ApiKeyAuthSchemeOptions, RepairDesk.API.Infrastructure.ApiKeyAuthHandler>(
            RepairDesk.API.Infrastructure.ApiKeyAuthHandler.SchemeName, _ => { })
        .AddPolicyScheme("Multi", "Multi (JWT + ApiKey)", options =>
        {
            options.ForwardDefaultSelector = ctx =>
            {
                var auth = ctx.Request.Headers["Authorization"].ToString();
                if (auth.StartsWith("ApiKey ", StringComparison.OrdinalIgnoreCase)) return RepairDesk.API.Infrastructure.ApiKeyAuthHandler.SchemeName;
                if (ctx.Request.Headers.ContainsKey("X-Api-Key")) return RepairDesk.API.Infrastructure.ApiKeyAuthHandler.SchemeName;
                return JwtBearerDefaults.AuthenticationScheme;
            };
        });

    builder.Services.AddAuthorization(options =>
    {
        // Sprint 111: policies para scopes de API key. JWT (admin) passa sempre.
        foreach (var scope in RepairDesk.Core.Entities.ServiceApiKeyScopes.All)
        {
            options.AddPolicy($"api_scope:{scope}", policy =>
                policy.Requirements.Add(new RepairDesk.API.Infrastructure.ApiScopeRequirement(scope)));
        }

        // Sprint 311 (Doc 72 Fase D): policies de roles granulares. Controllers existentes
        // com [Authorize(Roles = "Admin")] continuam a funcionar — estas policies são
        // ADITIVAS para refactor incremental.
        options.AddPolicy(RepairDesk.Core.Auth.AppPolicies.RequireAdmin, p =>
            p.RequireAuthenticatedUser().RequireRole(RepairDesk.Core.Auth.AppRoles.Admin));
        options.AddPolicy(RepairDesk.Core.Auth.AppPolicies.RequireTechOrAdmin, p =>
            p.RequireAuthenticatedUser().RequireRole(
                RepairDesk.Core.Auth.AppRoles.Admin,
                RepairDesk.Core.Auth.AppRoles.Tech));
        options.AddPolicy(RepairDesk.Core.Auth.AppPolicies.RequireCashierOrAdmin, p =>
            p.RequireAuthenticatedUser().RequireRole(
                RepairDesk.Core.Auth.AppRoles.Admin,
                RepairDesk.Core.Auth.AppRoles.Cashier));
        options.AddPolicy(RepairDesk.Core.Auth.AppPolicies.RequireWrite, p =>
            p.RequireAuthenticatedUser().RequireRole(
                RepairDesk.Core.Auth.AppRoles.Admin,
                RepairDesk.Core.Auth.AppRoles.Tech,
                RepairDesk.Core.Auth.AppRoles.Cashier));
    });
    builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, RepairDesk.API.Infrastructure.ApiScopeHandler>();

    builder.Services.AddScoped<ITokenService, JwtTokenService>();
    builder.Services.AddScoped<IRefreshTokenService, RefreshTokenService>();
    builder.Services.AddScoped<IRefreshTokenStore, RefreshTokenStore>();
    // Emails transacionais (reset de palavra-passe) via Resend.
    builder.Services.AddSingleton(RepairDesk.Infrastructure.Email.EmailOptions.FromConfiguration(builder.Configuration));
    builder.Services.AddHttpClient<IEmailSender, RepairDesk.Infrastructure.Email.ResendEmailSender>(c =>
        c.Timeout = TimeSpan.FromSeconds(15));
    // Links de reset de palavra-passe expiram ao fim de 1 hora.
    builder.Services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(1));
    builder.Services.AddScoped<IAuditLogger, EfAuditLogger>();
    builder.Services.AddScoped<IAuditRepository, AuditRepository>();
    builder.Services.AddScoped<IAuditService, AuditService>();
    builder.Services.AddScoped<IAtNifLookupService, AtNifLookupService>();
    // Sprint 364: lookup de NIF encadeado — AT dadosTOI (cert) → VIES (grátis, empresas).
    builder.Services.AddSingleton<AtDadosToiSoapClient>();
    builder.Services.AddHttpClient<ViesNifRemoteClient>(c =>
    {
        c.BaseAddress = new Uri("https://ec.europa.eu/taxation_customs/vies/");
        c.Timeout = TimeSpan.FromSeconds(12);
    });
    builder.Services.AddScoped<IAtNifRemoteClient, CompositeNifRemoteClient>();
    builder.Services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();

    // Clientes
    builder.Services.AddScoped<IClienteRepository, ClienteRepository>();
    builder.Services.AddScoped<IClienteTagRepository, ClienteTagRepository>();
    builder.Services.AddScoped<IClienteRgpdRepository, ClienteRgpdRepository>();
    builder.Services.AddScoped<IClienteService, ClienteService>();
    builder.Services.AddScoped<IClienteRgpdService, ClienteRgpdService>();
    builder.Services.AddScoped<FluentValidation.IValidator<CreateClienteRequest>, CreateClienteValidator>();
    builder.Services.AddScoped<FluentValidation.IValidator<UpdateClienteRequest>, UpdateClienteValidator>();

    // Reparações (Venda tipo Reparação) — extras: assinatura, fotos, portal, garantia.
    // Sprint 551: assinatura do cliente (canvas) na entrada/entrega.
    builder.Services.AddScoped<IVendaAssinaturaRepository, VendaAssinaturaRepository>();
    builder.Services.AddScoped<IVendaFichaRepository, VendaFichaRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Reparacoes.IFichaReparacaoService, RepairDesk.Services.Reparacoes.FichaReparacaoService>();
    builder.Services.AddScoped<IAssinaturaService, AssinaturaService>();


    // Despesas
    builder.Services.AddScoped<IDespesaRepository, DespesaRepository>();
    builder.Services.AddScoped<IDespesaService, DespesaService>();
    builder.Services.AddScoped<IApuramentoFechoRepository, ApuramentoFechoRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Fiscal.IApuramentoService, RepairDesk.Services.Fiscal.ApuramentoService>();
    builder.Services.AddScoped<FluentValidation.IValidator<CreateDespesaRequest>, CreateDespesaValidator>();
    builder.Services.AddScoped<FluentValidation.IValidator<UpdateDespesaRequest>, UpdateDespesaValidator>();


    // Dashboard (Doc 94)
    builder.Services.AddScoped<RepairDesk.Services.Dashboard.IPainelService, RepairDesk.Services.Dashboard.PainelService>();

    // Vendas
    builder.Services.AddScoped<IVendaRepository, VendaRepository>();
    builder.Services.AddScoped<IVendaService, VendaService>();
    builder.Services.AddScoped<IVendaFaturaService, VendaFaturaService>();
    // Sprint 593: imprimir listas inteiras (vendas, compras, despesas) num só PDF.
    builder.Services.AddScoped<RepairDesk.Services.Impressao.IImpressaoService, RepairDesk.Services.Impressao.ImpressaoService>();
    builder.Services.AddScoped<ITalaoPdfService, TalaoPdfService>();
    builder.Services.AddScoped<IArtigoRepository, ArtigoRepository>();
    // Sprint 567: Moloni ON (documentos fiscais emitidos pelo Mender).
    builder.Services.AddHttpClient<RepairDesk.Services.Moloni.IMoloniClient, RepairDesk.Services.Moloni.MoloniClient>(c => c.Timeout = TimeSpan.FromSeconds(30));
    builder.Services.AddScoped<RepairDesk.Services.Moloni.MoloniService>();
    builder.Services.AddScoped<RepairDesk.Services.Moloni.IMoloniService>(sp => sp.GetRequiredService<RepairDesk.Services.Moloni.MoloniService>());
    builder.Services.AddScoped<RepairDesk.Services.Moloni.IMoloniGestaoService>(sp => sp.GetRequiredService<RepairDesk.Services.Moloni.MoloniService>());
    builder.Services.AddScoped<RepairDesk.Services.Artigos.IArtigoService, RepairDesk.Services.Artigos.ArtigoService>();
    builder.Services.AddScoped<RepairDesk.Services.Artigos.IEtiquetaPdfService, RepairDesk.Services.Artigos.EtiquetaPdfService>();


    // Documents (PDF orçamento)
    QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
    builder.Services.AddScoped<ITenantRepository, TenantRepository>();
    builder.Services.AddScoped<ITenantPreferencesRepository, TenantPreferencesRepository>();
    builder.Services.AddScoped<ITenantPreferencesService, TenantPreferencesService>();
    builder.Services.AddScoped<IWhatsAppNotificationLogRepository, WhatsAppNotificationLogRepository>();
    builder.Services.AddScoped<IOrcamentoPdfService, OrcamentoPdfService>();
    // Sprint 347 (fix Sprint 360): registo do serviço de etiquetas — em falta desde a criação,
    // causava 500 'No service for ILabelPdfService' no GET /label.pdf.
    builder.Services.AddScoped<ILabelPdfService, LabelPdfService>();
    builder.Services.AddScoped<IVendaPdfService, VendaPdfService>();
    // Sprint 450 (Doc 91 ponto 4): comprovativo de entrada de equipamento.
    builder.Services.AddScoped<IEntradaPdfService, EntradaPdfService>();
    // Sprint 451 (Doc 91 ponto 4 — par de S450): recibo de entrega.
    builder.Services.AddScoped<IEntregaPdfService, EntregaPdfService>();

    // Tenant settings
    builder.Services.AddScoped<ITenantSettingsService, TenantSettingsService>();

    // Public portal (anonymous, rate-limited)
    builder.Services.AddScoped<IPublicPortalService, PublicPortalService>();
    builder.Services.AddScoped<IPushSubscriptionRepository, PushSubscriptionRepository>();
    builder.Services.AddScoped<ISystemSettingRepository, SystemSettingRepository>();
    builder.Services.AddScoped<IVapidKeyProvider, VapidKeyProvider>();
    builder.Services.AddScoped<IPushNotificationService, PushNotificationService>();
    builder.Services.AddSingleton<IPushNotificationQueue, PushNotificationQueue>();
    builder.Services.AddSingleton<IWebPushSender, WebPushSender>();
    // Sprint 366: push de staff (eventos internos: pedido online, venda, stock, reparação parada).
    builder.Services.AddScoped<IStaffPushSubscriptionRepository, StaffPushSubscriptionRepository>();
    builder.Services.AddScoped<IStaffPushService, StaffPushService>();
    builder.Services.AddSingleton<IStaffPushQueue, StaffPushQueue>();
    if (!builder.Environment.IsEnvironment("Testing"))
    {
        builder.Services.AddHostedService<PushNotificationWorker>();
        builder.Services.AddHostedService<PushSubscriptionCleanupWorker>();
        builder.Services.AddHostedService<StaffPushWorker>();
        // Sprint 428 (Doc 90 cross-feature): digest diário de tarefas internas atrasadas.
        builder.Services.AddHostedService<RepairDesk.API.HostedServices.OverdueTasksHostedService>();
        builder.Services.AddHostedService<RepairDesk.API.HostedServices.PedidosOnlinePendentesHostedService>();
        // Sprint 441 (Doc 91 follow-up): digest diário de reparações Pronto há +N dias sem ser levantadas.
        builder.Services.AddHostedService<RepairDesk.API.HostedServices.ReadyForPickupHostedService>();
        // Sprint 468 (Doc 90 Tier 2 #6 — cross-sell): digest Devices em fim de garantia
        // fabricante (próximos N dias). Combina com widget S467 no Dashboard.
        builder.Services.AddHostedService<RepairDesk.API.HostedServices.DeviceGarantiaFabricanteExpiryHostedService>();
        // Sprint 598 (Doc 95): regra CORS do R2 para uploads diretos de vídeo do browser.
        builder.Services.AddHostedService<RepairDesk.API.HostedServices.ConteudoStorageCorsHostedService>();
        // Sprint 599 (Doc 95 Fase B): publica o conteúdo aprovado à hora marcada.
        builder.Services.AddHostedService<RepairDesk.API.HostedServices.ConteudoPublicadorHostedService>();
        // Sprint 611: lembretes da agenda (1 h antes) e resumos do dia/semana no telemóvel.
        builder.Services.AddHostedService<RepairDesk.API.HostedServices.AgendaAvisosHostedService>();
        builder.Services.AddHostedService<RepairDesk.API.HostedServices.RotinaAvisosHostedService>();
        // 20/11: alertas externos (ntfy, ex.: vigia de stock PS5) → push. Sem Alertas:Ntfy:Topicos não faz nada.
        builder.Services.AddHttpClient("ntfy");
        builder.Services.AddHostedService<RepairDesk.API.HostedServices.NtfyAlertasHostedService>();
        builder.Services.AddHostedService<RepairDesk.API.HostedServices.FaturasImapHostedService>();
    }


    // Garantia + Avaliações
    builder.Services.AddScoped<IGarantiaRepository, RepairDesk.DAL.Persistence.GarantiaRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Garantias.IGarantiaService, RepairDesk.Services.Garantias.GarantiaService>();
    builder.Services.AddScoped<IAvaliacaoRepository, RepairDesk.DAL.Persistence.AvaliacaoRepository>();

    // Service API keys (Sprint 71)
    builder.Services.AddScoped<IServiceApiKeyRepository, RepairDesk.DAL.Persistence.ServiceApiKeyRepository>();
    builder.Services.AddScoped<RepairDesk.Services.ServiceApiKeys.IServiceApiKeyService, RepairDesk.Services.ServiceApiKeys.ServiceApiKeyService>();
    // Fornecedores (Sprint 120)
    builder.Services.AddScoped<IFornecedorRepository, RepairDesk.DAL.Persistence.FornecedorRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Fornecedores.IFornecedorService, RepairDesk.Services.Fornecedores.FornecedorService>();
    // Doc 94 Fase 3: compras por lote + motor de IVA + importação do Excel de compras.
    builder.Services.AddScoped<ICompraRepository, RepairDesk.DAL.Persistence.CompraRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Compras.ICompraService, RepairDesk.Services.Compras.CompraService>();
    builder.Services.AddScoped<RepairDesk.Services.Compras.ICompraFaturaService, RepairDesk.Services.Compras.CompraFaturaService>();
    builder.Services.AddScoped<RepairDesk.Services.Compras.Import.IComprasExcelImporter, RepairDesk.Services.Compras.Import.ComprasExcelImporter>();
    // Sprint 175: retention cleanup diário às 3h UTC.
    builder.Services.AddHostedService<RepairDesk.API.HostedServices.SupplierInvoiceRetentionHostedService>();
    if (!builder.Environment.IsEnvironment("Testing"))
        builder.Services.AddHostedService<RefreshTokenCleanupHostedService>();
    // Sprint 147: ingest de faturas de fornecedor via n8n IMAP
    builder.Services.AddScoped<ISupplierInvoiceImportRepository, RepairDesk.DAL.Persistence.SupplierInvoiceImportRepository>();
    // Sprint 162: supplier fingerprinting (detect fornecedor antes do parser).
    builder.Services.AddScoped<RepairDesk.Services.Documents.ISupplierFingerprintingService, RepairDesk.Services.Documents.SupplierFingerprintingService>();
    // Sprint 163: LLM fallback parser (Claude Haiku) com PII redaction. Configured via ANTHROPIC_API_KEY env.
    builder.Services.AddHttpClient<RepairDesk.Services.Documents.IAnthropicSupplierParser, RepairDesk.Services.Documents.AnthropicSupplierParser>(c => c.Timeout = TimeSpan.FromMinutes(5)); // 20/11: fotos pela subscrição demoram até ~4 min
    // Sprint 167a: tracking de uso LLM per-tenant (DB → UI /definicoes/llm-usage).
    builder.Services.AddScoped<ILlmUsageRepository, RepairDesk.DAL.Persistence.LlmUsageRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Documents.ILlmUsageTracker, RepairDesk.Services.Documents.LlmUsageTracker>();
    // Sprint 167b: quota enforcement per-tenant (free/pro/enterprise).
    builder.Services.AddScoped<RepairDesk.Services.Documents.ILlmQuotaService, RepairDesk.Services.Documents.LlmQuotaService>();
    // Sprint 369: assistente interno read-only (tool-use sobre dados do tenant).
    builder.Services.AddHttpClient<RepairDesk.API.Assistant.IAssistantService, RepairDesk.API.Assistant.AssistantService>();
    // Sprint 371: agendamentos (booking).
    builder.Services.AddScoped<IAppointmentRepository, RepairDesk.DAL.Persistence.AppointmentRepository>();
    builder.Services.AddScoped<IAgendaAvisosRepository, RepairDesk.DAL.Persistence.AgendaAvisosRepository>();
    builder.Services.AddScoped<IRotinaRepository, RepairDesk.DAL.Persistence.RotinaRepository>();
    builder.Services.AddMemoryCache();
    builder.Services.AddScoped<RepairDesk.Services.Financas.IFinancasService, RepairDesk.Services.Financas.FinancasService>();
    builder.Services.AddScoped<RepairDesk.Services.Financas.IFinancasExcelImporter, RepairDesk.Services.Financas.FinancasExcelImporter>();
    builder.Services.AddSingleton<RepairDesk.API.HostedServices.FaturasImapLeitor>();
    builder.Services.AddScoped<ICalendarioExternoRepository, RepairDesk.DAL.Persistence.CalendarioExternoRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Calendario.ICalendarioExternoService, RepairDesk.Services.Calendario.CalendarioExternoService>();
    builder.Services.AddHttpClient<RepairDesk.Services.Calendario.IIcsFetcher, RepairDesk.Services.Calendario.IcsFetcher>(c =>
    {
        c.Timeout = TimeSpan.FromSeconds(15);
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mender-Calendario/1.0");
    }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
    builder.Services.AddScoped<RepairDesk.Services.Rotina.IRotinaService, RepairDesk.Services.Rotina.RotinaService>();
    builder.Services.AddScoped<RepairDesk.Services.Rotina.IRotinaAvisosService, RepairDesk.Services.Rotina.RotinaAvisosService>();
    builder.Services.AddScoped<IProdutoLojaRepository, RepairDesk.DAL.Persistence.ProdutoLojaRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Loja.ILojaService, RepairDesk.Services.Loja.LojaService>();
    builder.Services.AddSingleton<RepairDesk.Core.Abstractions.ILojaMudancas, RepairDesk.Services.Loja.LojaMudancas>();
    builder.Services.AddScoped<RepairDesk.DAL.Persistence.LojaMudancasInterceptor>();
    builder.Services.AddHttpClient<RepairDesk.Services.Loja.IFichaFornecedor, RepairDesk.Services.Loja.FichaFornecedor>(c => c.Timeout = TimeSpan.FromSeconds(70)); // 70 s: sitemap da LC Phones (16 MB); cada pedido tem o seu limite curto
    builder.Services.AddHttpClient<RepairDesk.Services.Loja.ITextoProdutoIa, RepairDesk.Services.Loja.TextoProdutoIa>(c => c.Timeout = TimeSpan.FromSeconds(160));
    builder.Services.AddHttpClient<RepairDesk.Services.Loja.IProdutoAutomatico, RepairDesk.Services.Loja.ProdutoAutomatico>(c => c.Timeout = TimeSpan.FromSeconds(30));
    // Sprint 656: encomendas da loja online + Stripe Checkout (chaves só no servidor: Stripe__SecretKey, Stripe__WebhookSecret).
    builder.Services.Configure<RepairDesk.Services.Loja.StripeOptions>(builder.Configuration.GetSection("Stripe"));
    // Sprint 690: a loja cobra pelo ifthenpay quando a empresa tem as chaves (Definições); senão Stripe.
    // Testes E2E: pagamento a fingir (sem rede nem dinheiro); o teste confirma com o callback / webhook.
    builder.Services.AddHttpClient<RepairDesk.Services.Loja.StripeCheckoutClient>(c => c.Timeout = TimeSpan.FromSeconds(20));
    builder.Services.AddHttpClient<RepairDesk.Services.Loja.IfthenpayLojaCheckout>(c => c.Timeout = TimeSpan.FromSeconds(20));
    builder.Services.AddScoped<RepairDesk.Services.Loja.IPagamentosLojaService, RepairDesk.Services.Loja.PagamentosLojaService>();
    // 23/11: MB WAY e Multibanco dentro do site (APIs diretas do ifthenpay) + verificação dos pagamentos pendentes.
    builder.Services.AddHttpClient<RepairDesk.Services.Loja.IPagamentoNoSite, RepairDesk.Services.Loja.PagamentoNoSiteIfthenpay>(c => c.Timeout = TimeSpan.FromSeconds(20));
    builder.Services.AddHostedService<RepairDesk.API.HostedServices.PagamentosLojaPendentesHostedService>();
    builder.Services.AddHostedService<RepairDesk.API.HostedServices.VisitasSiteLimpezaHostedService>();
    if (builder.Configuration.GetValue("E2E:Enabled", false))
        builder.Services.AddScoped<RepairDesk.Services.Loja.IStripeCheckout, RepairDesk.Services.Loja.StripeCheckoutE2e>();
    else
        builder.Services.AddScoped<RepairDesk.Services.Loja.IStripeCheckout, RepairDesk.Services.Loja.PagamentoLojaRouter>();
    builder.Services.AddScoped<IEncomendaLojaRepository, RepairDesk.DAL.Persistence.EncomendaLojaRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Loja.IEncomendaLojaService, RepairDesk.Services.Loja.EncomendaLojaService>();
    builder.Services.AddScoped<ICodigoDescontoRepository, RepairDesk.DAL.Persistence.CodigoDescontoRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Loja.ICodigoDescontoService, RepairDesk.Services.Loja.CodigoDescontoService>();
    // Sprint 659: contas de cliente da loja.
    builder.Services.AddScoped<IClienteLojaRepository, RepairDesk.DAL.Persistence.ClienteLojaRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Loja.IContaLojaService, RepairDesk.Services.Loja.ContaLojaService>();
    // 23/11: entrar na loja com Google/Facebook (o token é confirmado no próprio fornecedor).
    builder.Services.AddHttpClient<RepairDesk.Services.Loja.ILoginSocialLoja, RepairDesk.Services.Loja.LoginSocialLoja>(c => c.Timeout = TimeSpan.FromSeconds(15));
    builder.Services.AddScoped<ISubscritorNewsletterRepository, RepairDesk.DAL.Persistence.SubscritorNewsletterRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Loja.INewsletterService, RepairDesk.Services.Loja.NewsletterService>();
    builder.Services.AddScoped<IAlertaStockRepository, RepairDesk.DAL.Persistence.AlertaStockRepository>();
    builder.Services.AddScoped<IVisitasSiteRepository, RepairDesk.DAL.Persistence.VisitasSiteRepository>();
    builder.Services.AddSingleton<RepairDesk.Services.Loja.PresencaSite>();
    builder.Services.AddScoped<RepairDesk.Services.Loja.IVisitasSiteService, RepairDesk.Services.Loja.VisitasSiteService>();
    builder.Services.AddScoped<RepairDesk.Services.Loja.IAlertaStockService, RepairDesk.Services.Loja.AlertaStockService>();
    builder.Services.AddScoped<RepairDesk.API.Encomendas.IListaEncomendasService, RepairDesk.API.Encomendas.ListaEncomendasService>();
    builder.Services.AddScoped<RepairDesk.Services.Compras.IFaturaMistaService, RepairDesk.Services.Compras.FaturaMistaService>();
    // Sprint 421 (Doc 90 Tier 1 #3): inventário físico.
    // Sprint 422 (Doc 90 Tier 2 #7): tarefas internas.
    builder.Services.AddScoped<IInternalTaskRepository, RepairDesk.DAL.Persistence.InternalTaskRepository>();
    builder.Services.AddScoped<RepairDesk.Services.InternalTasks.IInternalTaskService, RepairDesk.Services.InternalTasks.InternalTaskService>();
    // Sprint 598 (Doc 95): calendário de conteúdo das redes sociais.
    builder.Services.AddScoped<IConteudoRepository, RepairDesk.DAL.Persistence.ConteudoRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Conteudo.IConteudoService, RepairDesk.Services.Conteudo.ConteudoService>();
    builder.Services.AddSingleton<RepairDesk.Services.Conteudo.IConteudoLinkSigner, RepairDesk.Services.Conteudo.ConteudoLinkSigner>();
    // Sprint 599 (Doc 95 Fase B): ligação das contas por OAuth e publicação automática.
    builder.Services.AddHttpClient<RepairDesk.Services.Conteudo.Redes.MetaGraphClient>(c => c.Timeout = TimeSpan.FromMinutes(2));
    builder.Services.AddTransient<RepairDesk.Services.Conteudo.Redes.IPublicadorRede, RepairDesk.Services.Conteudo.Redes.FacebookPublicador>();
    builder.Services.AddTransient<RepairDesk.Services.Conteudo.Redes.IPublicadorRede, RepairDesk.Services.Conteudo.Redes.InstagramPublicador>();
    builder.Services.AddTransient<RepairDesk.Services.Conteudo.Redes.IPublicadorRede, RepairDesk.Services.Conteudo.Redes.ThreadsPublicador>();
    // Sprint 601 (Doc 95 Fase B2): TikTok (Content Posting API, envio do ficheiro).
    builder.Services.AddHttpClient<RepairDesk.Services.Conteudo.Redes.TikTokClient>(c => c.Timeout = TimeSpan.FromMinutes(5));
    builder.Services.AddScoped<RepairDesk.Services.Conteudo.Redes.TikTokTokens>();
    builder.Services.AddTransient<RepairDesk.Services.Conteudo.Redes.IPublicadorRede, RepairDesk.Services.Conteudo.Redes.TikTokPublicador>();
    // Sprint 608 (Doc 95 Fase B3): YouTube Shorts (upload resumable do ficheiro).
    builder.Services.AddHttpClient<RepairDesk.Services.Conteudo.Redes.YouTubeClient>(c => c.Timeout = TimeSpan.FromMinutes(10));
    builder.Services.AddScoped<RepairDesk.Services.Conteudo.Redes.YouTubeTokens>();
    builder.Services.AddTransient<RepairDesk.Services.Conteudo.Redes.IPublicadorRede, RepairDesk.Services.Conteudo.Redes.YouTubePublicador>();
    builder.Services.AddScoped<RepairDesk.Services.Conteudo.Redes.IRedesSociaisService, RepairDesk.Services.Conteudo.Redes.RedesSociaisService>();
    builder.Services.AddScoped<RepairDesk.Services.Conteudo.Redes.IConteudoPublicadorService, RepairDesk.Services.Conteudo.Redes.ConteudoPublicadorService>();
    // Sprint 452 (Doc 91 ponto 1): Conversas omnicanal v1 — registo de comunicações por reparação.
    builder.Services.AddScoped<IVendaComunicacaoRepository, RepairDesk.DAL.Persistence.VendaComunicacaoRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Comunicacoes.IVendaComunicacaoService, RepairDesk.Services.Comunicacoes.VendaComunicacaoService>();
    // Sprint 461 (Doc 90 Tier 2 #6 — Asset registry): equipamentos persistentes do cliente.
    builder.Services.AddScoped<IDeviceRepository, RepairDesk.DAL.Persistence.DeviceRepository>();
    builder.Services.AddScoped<RepairDesk.Services.Devices.IDeviceService, RepairDesk.Services.Devices.DeviceService>();
    builder.Services.AddScoped<RepairDesk.Services.Appointments.IAppointmentService, RepairDesk.Services.Appointments.AppointmentService>();
    builder.Services.AddScoped<RepairDesk.Services.Appointments.IAgendaAvisosService, RepairDesk.Services.Appointments.AgendaAvisosService>();
    builder.Services.AddSingleton<RepairDesk.Services.Documents.ISupplierInvoiceStorage, RepairDesk.Services.Documents.SupplierInvoiceStorage>();
    builder.Services.AddScoped<RepairDesk.Services.Documents.ISupplierInvoiceImportService, RepairDesk.Services.Documents.SupplierInvoiceImportService>();

    // Sprint 354 (Doc 83 Pillar 9): pedidos de reparação via widget público.
    builder.Services.AddScoped<IRepairRequestRepository, RepairDesk.DAL.Persistence.RepairRequestRepository>();
    // Sprint 390 (Doc 04): lookup TAC→modelo offline. Base num JSON em disco (mountar volume em prod
    // para sobreviver a redeploys; override via TacDb:Path). Importada pelo admin a partir de dump aberto.
    var tacDbPath = builder.Configuration["TacDb:Path"]
        ?? Path.Combine(builder.Environment.ContentRootPath, "Data", "tac-db.json");
    builder.Services.AddSingleton<RepairDesk.Services.Imei.ITacLookupService>(
        _ => new RepairDesk.Services.Imei.TacLookupService(tacDbPath));

    // Sprint 303: Payments — providers (Mock + IFTHENPAY) + orquestrador.
    builder.Services.AddScoped<IPaymentRepository, RepairDesk.DAL.Persistence.PaymentRepository>();
    builder.Services.AddSingleton<IPaymentProvider, RepairDesk.Services.Payments.MockPaymentProvider>();
    builder.Services.AddScoped<RepairDesk.Services.Payments.IPaymentService, RepairDesk.Services.Payments.PaymentService>();
    // IFTHENPAY: registado apenas quando há pelo menos uma chave configurada. Caso contrário
    // Mock continua a ser o único provider (útil para dev sem credenciais).
    var ifthenpayOptions = new RepairDesk.Services.Payments.Ifthenpay.IfthenpayOptions
    {
        MBWayKey = builder.Configuration["Ifthenpay:MBWayKey"],
        MultibancoKey = builder.Configuration["Ifthenpay:MultibancoKey"],
        AntiPhishingKey = builder.Configuration["Ifthenpay:AntiPhishingKey"],
        BaseUrl = builder.Configuration["Ifthenpay:BaseUrl"] ?? "https://api.ifthenpay.com",
    };
    builder.Services.AddSingleton(ifthenpayOptions);
    if (ifthenpayOptions.IsConfigured)
    {
        builder.Services.AddHttpClient<IPaymentProvider, RepairDesk.Services.Payments.Ifthenpay.IfthenpayProvider>();
    }

    // Tabela de preços


    // Fotos (storage abstracto — default: local filesystem)
    builder.Services.AddScoped<IVendaFotoRepository, RepairDesk.DAL.Persistence.VendaFotoRepository>();
    var storageProvider = builder.Configuration["Storage:Provider"]?.Trim().ToLowerInvariant() ?? "local";
    switch (storageProvider)
    {
        case "local":
            builder.Services.AddSingleton<IPhotoStorage, LocalFileSystemPhotoStorage>();
            break;
        case "r2":
            builder.Services.AddSingleton<CloudflareR2PhotoStorage>();
            builder.Services.AddSingleton<IPhotoStorage>(sp => sp.GetRequiredService<CloudflareR2PhotoStorage>());
            // Sprint 598 (Doc 95): vídeos grandes sobem/descem direto do browser para o R2.
            builder.Services.AddSingleton<IDirectAccessStorage>(sp => sp.GetRequiredService<CloudflareR2PhotoStorage>());
            break;
        default:
            throw new InvalidOperationException("Storage:Provider must be 'local' or 'r2'.");
    }
    builder.Services.AddScoped<RepairDesk.Services.Fotos.IFotoService, RepairDesk.Services.Fotos.FotoService>();
    builder.Services.AddScoped<RepairDesk.Services.Fotos.IPhotoExportLinkService, RepairDesk.Services.Fotos.PhotoExportLinkService>();
    // Sprint 246 (Doc 73): validador central de uploads por magic bytes.
    builder.Services.AddSingleton<RepairDesk.Services.Files.IFileValidator, RepairDesk.Services.Files.FileValidator>();


    // Backups (scheduler only registers when enabled; admin endpoint remains available)
    builder.Services.AddSingleton<IBackupFileSystem, BackupFileSystem>();
    builder.Services.AddSingleton<ISqlServerBackupExecutor, SqlServerBackupExecutor>();
    builder.Services.AddSingleton<IBackupRemoteStorage, R2BackupStorage>();
    builder.Services.AddSingleton<IBackupService, BackupService>();
    if (builder.Configuration.GetValue("Backup:Enabled", false))
        builder.Services.AddHostedService<BackupHostedService>();

    // Sprint 352 (Doc 76 gap crítico): dp-keys backup off-VPS encriptado.
    var dpBackupOptions = new DpKeysBackupOptions();
    builder.Configuration.GetSection("DpKeysBackup").Bind(dpBackupOptions);
    if (!string.IsNullOrWhiteSpace(builder.Configuration["DpKeysBackup:R2:Bucket"]))
    {
        // R2 dpBackupOptions partilha BackupR2Options — bind manual das credenciais R2 padrão
        // se DpKeysBackup:R2 não tiver — Bruno pode reutilizar mesmo bucket.
        builder.Configuration.GetSection("DpKeysBackup:R2").Bind(dpBackupOptions.R2);
    }
    builder.Services.AddSingleton(dpBackupOptions);
    builder.Services.AddSingleton<IDpKeysBackupService, DpKeysBackupService>();
    if (dpBackupOptions.Enabled)
        builder.Services.AddHostedService<DpKeysBackupHostedService>();

    builder.Services.AddHealthChecks()
        .AddCheck("self", () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy("API process is alive."), tags: ["live"])
        .AddCheck<RepairDeskDbHealthCheck>("db", tags: ["ready", "db"])
        .AddCheck<PhotoStorageHealthCheck>("storage", tags: ["ready", "storage"])
        .AddCheck<BackupHealthCheck>("backup", tags: ["backup"]);

    // Rate limiting (auth-strict: 5 login attempts per 15 min per IP). Auth is disabled in Testing/E2E;
    // public portal remains active in tests so anti-enumeration has regression coverage.
    var isTesting = builder.Environment.IsEnvironment("Testing");
    var e2eEnabled = builder.Configuration.GetValue("E2E:Enabled", false);
    var disableAuthRateLimits = isTesting || e2eEnabled;
    var disablePublicPortalRateLimit = e2eEnabled;
    builder.Services.AddRateLimiter(opt =>
    {
        opt.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        // Reset de palavra-passe tem quota própria: quem se esqueceu da passe normalmente já gastou
        // as tentativas de login (auth-strict) e tem de conseguir pedir o link.
        opt.AddPolicy("auth-reset", ctx =>
        {
            if (disableAuthRateLimits)
                return RateLimitPartition.GetNoLimiter("auth-reset");
            var key = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
                AutoReplenishment = true
            });
        });
        opt.AddPolicy("auth-strict", ctx =>
        {
            if (disableAuthRateLimits)
                return RateLimitPartition.GetNoLimiter("auth-strict");
            var key = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
                AutoReplenishment = true
            });
        });
        opt.AddPolicy("public-portal", ctx =>
        {
            if (disablePublicPortalRateLimit)
                return RateLimitPartition.GetNoLimiter("public-portal");
            var key = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
        });
        // 18/12: pedidos «leves» do site (visitas a cada 20 s, seguimento do pagamento a cada 3 s) — balde próprio por IP e
        // mais largo: em redes móveis (CGNAT) muitos clientes partilham o IP e não podem gastar o limite do checkout.
        opt.AddPolicy("loja-leve", ctx =>
        {
            if (disablePublicPortalRateLimit)
                return RateLimitPartition.GetNoLimiter("loja-leve");
            var key = "leve:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown");
            return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 400,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
        });
        // 14/12: códigos de desconto do carrinho — chega para enganos ao escrever, trava quem tenta adivinhar.
        opt.AddPolicy("loja-desconto", ctx =>
        {
            if (disablePublicPortalRateLimit)
                return RateLimitPartition.GetNoLimiter("loja-desconto");
            var key = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
                AutoReplenishment = true
            });
        });
        // Sprint 80: rate limit por API key (não por IP — lojas Vercel partilham egress).
        // 120 req/min por chave: generoso para webhook bursts + paginação catálogo,
        // suficiente para impedir runaway loop de uma integração com bug.
        opt.AddPolicy("external-apikey", ctx =>
        {
            if (disableAuthRateLimits)
                return RateLimitPartition.GetNoLimiter("external-apikey");
            // Particiona pelo claim service_api_key_id (preenchido pelo ApiKeyAuthHandler).
            // Sem chave válida, particiona por IP (defensa em profundidade — request rejeitado
            // depois pelo auth, mas evita brute-force scanning).
            var keyId = ctx.User.FindFirst("service_api_key_id")?.Value;
            var partition = keyId ?? $"ip:{ctx.Connection.RemoteIpAddress}";
            return RateLimitPartition.GetFixedWindowLimiter(partition, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            });
        });
    });

    builder.Services.AddControllers();
    builder.Services.AddEndpointsApiExplorer();

    // Sprint 252 (Doc 75 área 9 P2): output cache em endpoints portal público.
    // In-memory por defeito — quando houver >1 instância da API, Redis cache.
    builder.Services.AddOutputCache(options =>
    {
        options.AddPolicy("public-portal-30s", b => b
            .Expire(TimeSpan.FromSeconds(30))
            .SetVaryByRouteValue("slug"));
        options.AddPolicy("public-warranty-5min", b => b
            .Expire(TimeSpan.FromMinutes(5))
            .SetVaryByRouteValue("slug"));
    });

    // Sprint 250 (Doc 75 área 9 P2): response compression Brotli + Gzip.
    // Reduz payload de JSON/HTML/SVG em 70-90%. ASP.NET Core não comprime HTTPS
    // por defeito (BREACH/CRIME), mas vamos correr atrás de Caddy/Cloudflare —
    // o downstream tem TLS. Aqui o link API↔proxy é HTTP em rede privada.
    builder.Services.AddResponseCompression(options =>
    {
        options.EnableForHttps = true;
        options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
        options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
        options.MimeTypes =
        [
            "application/json",
            "application/problem+json",
            "application/xml",
            "text/csv",
            "text/plain",
            "text/html",
            "image/svg+xml",
        ];
    });
    builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProviderOptions>(o =>
        o.Level = System.IO.Compression.CompressionLevel.Fastest);
    builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProviderOptions>(o =>
        o.Level = System.IO.Compression.CompressionLevel.Fastest);
    builder.Services.AddSwaggerGen(c =>
    {
        c.SwaggerDoc("v1", new() { Title = "Mender API", Version = "v1" });
    });

    // Sprint 249 (Doc 74): CORS apertado — apenas origens explícitas em Cors:AllowedOrigins
    // (mais Frontend:BaseUrl), headers e métodos restringidos ao que a SPA realmente envia.
    // AllowCredentials necessário para enviar refresh cookie no /api/auth/refresh.
    var corsOrigins = BuildCorsOrigins(builder.Configuration, builder.Environment);
    builder.Services.AddSingleton(new RepairDesk.API.HostedServices.ConteudoCorsOrigins(corsOrigins));
    builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
        .WithOrigins(corsOrigins)
        .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
        .WithHeaders(
            "Authorization",
            "Content-Type",
            "Accept",
            "X-Correlation-Id",
            "X-Requested-With",
            // Webhooks externos têm o seu próprio handler — estes só aparecem aqui se um
            // cliente integrador chamar a SPA com a sua API key. Mantém compatibilidade.
            "X-API-Key",
            // Sprint 659: sessão das contas de cliente da loja (lopestech.pt).
            "X-Loja-Sessao")
        .WithExposedHeaders("X-Correlation-Id")
        .AllowCredentials()
        .SetPreflightMaxAge(TimeSpan.FromMinutes(10))));

    // Sprint 605: IP real do cliente. Cadeia: Caddy (no host, ignora X-Forwarded-For de fora e
    // escreve o IP de quem ligou) → nginx (contentor) → API. Só se confia em redes privadas
    // (Docker/localhost), por isso um cliente não consegue forjar o IP. Sem isto todos os pedidos
    // tinham o IP do nginx: o limite «5 pedidos por IP» valia para toda a gente junta.
    builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
        o.ForwardLimit = 2;
        o.KnownProxies.Clear();
        o.KnownIPNetworks.Clear();
        foreach (var rede in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8" })
            o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(rede));
    });

    var app = builder.Build();
    app.UseForwardedHeaders();

    // Sprint 250 (Doc 75): response compression antes de tudo — comprime mesmo
    // as responses de erro do exception middleware.
    app.UseResponseCompression();
    app.UseMiddleware<CorrelationIdMiddleware>();
    // Sprint 249 (Doc 74): security headers aplicados a TODAS as responses, incluindo
    // preflight CORS. Tem que vir antes de UseCors para apanhar o response do OPTIONS.
    app.UseMiddleware<SecurityHeadersMiddleware>();
    app.UseSerilogRequestLogging(options =>
    {
        options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
        {
            if (httpContext.Items.TryGetValue(CorrelationIdMiddleware.ItemName, out var correlationId))
                diagnosticContext.Set("CorrelationId", correlationId);

            var tenantId = httpContext.User.FindFirst(HttpTenantContext.TenantIdClaim)?.Value;
            if (!string.IsNullOrWhiteSpace(tenantId))
                diagnosticContext.Set("TenantId", tenantId);
        };
    });
    app.UseMiddleware<ProblemDetailsExceptionMiddleware>();

    if (app.Environment.IsDevelopment())
    {
        app.UseSwagger();
        app.UseSwaggerUI();
    }

    app.UseCors();
    app.UseRateLimiter();
    // Sprint 252 (Doc 75): output cache nos endpoints públicos (atributo [OutputCache]).
    // Após rate-limiter para que rate-limit seja sempre verificado, mesmo em cache hit
    // (caso contrário um único IP podia spammar via cache warm).
    app.UseOutputCache();
    app.UseAuthentication();
    app.UseAuthorization();
    app.MapHealthChecks("/api/health/live", HealthCheckJsonResponseWriter.OptionsForTag("live", forceHealthyStatusCode: true));
    app.MapHealthChecks("/api/health/ready", HealthCheckJsonResponseWriter.OptionsForTag("ready"));
    app.MapHealthChecks("/api/health/db", HealthCheckJsonResponseWriter.OptionsForTag("db"));
    app.MapHealthChecks("/api/health/storage", HealthCheckJsonResponseWriter.OptionsForTag("storage"));
    app.MapHealthChecks("/api/health/backup", HealthCheckJsonResponseWriter.OptionsForTag("backup"));
    MetricsEndpoint.Map(app);
    app.MapControllers();

    if (!app.Configuration.GetValue("Database:SkipAutoMigrate", false))
    {
        await PreMigrationBackup.RunIfPendingAsync(app.Services, app.Configuration);
        await DbInitializer.InitializeAsync(app.Services);
    }

    Log.Information("RepairDesk API starting");
    await app.RunAsync();
}
catch (Exception ex)
{
    Log.Fatal(ex, "RepairDesk API host terminated unexpectedly");
}
finally
{
    Log.CloseAndFlush();
}

static string[] BuildCorsOrigins(IConfiguration configuration, IWebHostEnvironment environment)
{
    var origins = configuration
        .GetSection("Cors:AllowedOrigins")
        .Get<string[]>()?
        .Where(o => !string.IsNullOrWhiteSpace(o))
        .Select(o => o.Trim().TrimEnd('/'))
        .ToList() ?? [];

    var frontendBaseUrl = configuration["Frontend:BaseUrl"];
    if (!string.IsNullOrWhiteSpace(frontendBaseUrl))
        origins.Add(frontendBaseUrl.Trim().TrimEnd('/'));

    if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
    {
        origins.Add("http://localhost:5173");
        origins.Add("http://localhost:3000");
    }

    origins = origins.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    if (origins.Count == 0)
        throw new InvalidOperationException("CORS origins not configured. Set Frontend:BaseUrl or Cors:AllowedOrigins.");

    return origins.ToArray();
}

public partial class Program;
