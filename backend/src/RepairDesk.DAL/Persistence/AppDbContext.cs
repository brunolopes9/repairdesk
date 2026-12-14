using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Entities;
using RepairDesk.Core.Enums;

namespace RepairDesk.DAL.Persistence;

public class AppDbContext : IdentityDbContext<AppUser, AppRole, Guid>
{
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUser? _currentUser;
    private bool _hardDeleteMode;
    private bool _suppressAudit;

    public AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenantContext, ICurrentUser? currentUser = null)
        : base(options)
    {
        _tenantContext = tenantContext;
        _currentUser = currentUser;
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantPreferences> TenantPreferences => Set<TenantPreferences>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<AcessoEmpresa> AcessosEmpresa => Set<AcessoEmpresa>();
    public DbSet<Cliente> Clientes => Set<Cliente>();
    // Sprint 480: customer segment tags.
    public DbSet<ClienteTag> ClienteTags => Set<ClienteTag>();
    public DbSet<ClienteTagAssignment> ClienteTagAssignments => Set<ClienteTagAssignment>();
    public DbSet<Despesa> Despesas => Set<Despesa>();
    public DbSet<Garantia> Garantias => Set<Garantia>();
    public DbSet<Avaliacao> Avaliacoes => Set<Avaliacao>();
    public DbSet<VendaFoto> VendaFotos => Set<VendaFoto>();
    public DbSet<Venda> Vendas => Set<Venda>();
    public DbSet<VendaItem> VendaItems => Set<VendaItem>();
    public DbSet<VendaEstadoLog> VendaEstadoLogs => Set<VendaEstadoLog>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();
    public DbSet<StaffPushSubscription> StaffPushSubscriptions => Set<StaffPushSubscription>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<AgendaAviso> AgendaAvisos => Set<AgendaAviso>();
    public DbSet<ProdutoLoja> ProdutosLoja => Set<ProdutoLoja>();
    public DbSet<RotinaItem> RotinaItens => Set<RotinaItem>();
    public DbSet<AssistenteAcao> AssistenteAcoes => Set<AssistenteAcao>();
    public DbSet<RotinaAlimento> RotinaAlimentos => Set<RotinaAlimento>();
    public DbSet<CalendarioExterno> CalendariosExternos => Set<CalendarioExterno>();
    public DbSet<RotinaRegisto> RotinaRegistos => Set<RotinaRegisto>();
    public DbSet<ProdutoLojaFoto> ProdutosLojaFotos => Set<ProdutoLojaFoto>();
    public DbSet<EncomendaLoja> EncomendasLoja => Set<EncomendaLoja>();
    public DbSet<EncomendaLojaLinha> EncomendasLojaLinhas => Set<EncomendaLojaLinha>();
    public DbSet<ClienteLoja> ClientesLoja => Set<ClienteLoja>();
    public DbSet<ClienteLojaSessao> ClientesLojaSessoes => Set<ClienteLojaSessao>();
    public DbSet<SubscritorNewsletter> SubscritoresNewsletter => Set<SubscritorNewsletter>();
    public DbSet<CodigoDesconto> CodigosDesconto => Set<CodigoDesconto>();
    public DbSet<AlertaStockLoja> AlertasStockLoja => Set<AlertaStockLoja>();
    public DbSet<EventoSite> EventosSite => Set<EventoSite>();
    public DbSet<ItemParaEncomendar> ItensParaEncomendar => Set<ItemParaEncomendar>();
    public DbSet<WhatsAppNotificationLog> WhatsAppNotificationLogs => Set<WhatsAppNotificationLog>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<ServiceApiKey> ServiceApiKeys => Set<ServiceApiKey>();
    public DbSet<Fornecedor> Fornecedores => Set<Fornecedor>();
    // Doc 94 Fase 3: compras por lote (documento + linhas = lotes de stock).
    public DbSet<CompraDocumento> ComprasDocumentos => Set<CompraDocumento>();
    public DbSet<CompraLinha> ComprasLinhas => Set<CompraLinha>();
    // Sprint 566: artigos da loja (SKU + código de barras) — o stock é a soma dos lotes ligados.
    public DbSet<Artigo> Artigos => Set<Artigo>();
    public DbSet<CategoriaArtigo> CategoriasArtigo => Set<CategoriaArtigo>();
    public DbSet<ArtigoCodigo> ArtigoCodigos => Set<ArtigoCodigo>();
    public DbSet<ArtigoFusao> ArtigoFusoes => Set<ArtigoFusao>();
    public DbSet<ApuramentoFecho> ApuramentoFechos => Set<ApuramentoFecho>();
    // Sprint 147: faturas de fornecedor recebidas via endpoint ingest (n8n IMAP).
    public DbSet<SupplierInvoiceImport> SupplierInvoiceImports => Set<SupplierInvoiceImport>();
    // Sprint 157: mapping aprendido entre SKUs de fornecedor e Parts internos.
    // Sprint 167a: tracking de uso LLM Anthropic per-tenant.
    public DbSet<LlmUsage> LlmUsage => Set<LlmUsage>();
    // Sprint 300 (Doc 80 Pillar A.1): POS PT — controlo de caixa.
    // Sprint 303: transacções de pagamento (Mock/IFTHENPAY) ligadas a Vendas.
    public DbSet<Payment> Payments => Set<Payment>();
    // Sprint 344 (Doc 83 Pillar 3): assinaturas digitais ligadas a Reparações.
    // Sprint 346 (Doc 83 Pillar 6): tags categóricas para reparações (Urgente, Em garantia, etc).
    // Sprint 349 (Doc 83 Pillar 6): time tracker por reparação.
    // Sprint 353 (Doc 83 Pillar 5): kits de peças (bundles aplicáveis a reparação).
    // Sprint 354 (Doc 83 Pillar 9): pedidos de reparação via widget público.
    public DbSet<RepairRequest> RepairRequests => Set<RepairRequest>();
    // Sprint 359 (Doc 83): templates de modelo (conteúdo partilhado por variantes).
    // Sprint 421 (Doc 90 Tier 1 #3): inventário físico — sessão + linhas contadas.
    // Sprint 422 (Doc 90 Tier 2 #7): tarefas internas (TODO list por utilizador).
    public DbSet<InternalTask> InternalTasks => Set<InternalTask>();
    // Sprint 435 (Doc 90 screenshot Services): catálogo de mão-de-obra/serviços.
    // Sprint 452 (Doc 91 ponto 1): registo de comunicações com cliente por reparação.
    public DbSet<VendaComunicacao> VendaComunicacoes => Set<VendaComunicacao>();
    // Sprint 461 (Doc 90 Tier 2 #6): asset registry — equipamentos persistentes do cliente.
    public DbSet<Device> Devices => Set<Device>();
    // Sprint 546 (Doc 93 #1): avenças — faturação recorrente a clientes (mensalidades software).
    // Sprint 551 (Doc 80/93): assinatura do cliente (canvas) na entrada/entrega do equipamento.
    public DbSet<VendaAssinatura> VendaAssinaturas => Set<VendaAssinatura>();
    // Sprint 595: ficha de entrada (ordem de reparação) — IMEI, senha cifrada, checklist.
    public DbSet<VendaFicha> VendaFichas => Set<VendaFicha>();
    // Sprint 598 (Doc 95): calendário de conteúdo das redes sociais.
    public DbSet<ConteudoPublicacao> ConteudoPublicacoes => Set<ConteudoPublicacao>();
    public DbSet<ConteudoFicheiro> ConteudoFicheiros => Set<ConteudoFicheiro>();
    public DbSet<ConteudoDestino> ConteudoDestinos => Set<ConteudoDestino>();
    // Sprint 599 (Doc 95 Fase B): contas ligadas por OAuth (tokens cifrados).
    public DbSet<RedeSocialLigacao> RedeSocialLigacoes => Set<RedeSocialLigacao>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        modelBuilder.Entity<AppUser>().ToTable("Auth_Users");
        modelBuilder.Entity<AppRole>().ToTable("Auth_Roles");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityUserRole<Guid>>().ToTable("Auth_UserRoles");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityUserClaim<Guid>>().ToTable("Auth_UserClaims");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityUserLogin<Guid>>().ToTable("Auth_UserLogins");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityUserToken<Guid>>().ToTable("Auth_UserTokens");
        modelBuilder.Entity<Microsoft.AspNetCore.Identity.IdentityRoleClaim<Guid>>().ToTable("Auth_RoleClaims");

        // Sprint 591: pesquisa sem acentos — PesquisaTexto.Contem(texto, padrão) → texto COLLATE …_CI_AI LIKE padrão.
        modelBuilder.HasDbFunction(typeof(PesquisaTexto).GetMethod(nameof(PesquisaTexto.Contem))!)
            .HasTranslation(args => new Microsoft.EntityFrameworkCore.Query.SqlExpressions.LikeExpression(
                new Microsoft.EntityFrameworkCore.Query.SqlExpressions.CollateExpression(args[0], PesquisaTexto.Collation),
                args[1], null, new Microsoft.EntityFrameworkCore.Storage.BoolTypeMapping("bit")));

        // Sprint 606: acessos a outras empresas (globais, fora do tenant).
        modelBuilder.Entity<AcessoEmpresa>(b =>
        {
            b.ToTable("AcessosEmpresa");
            b.HasIndex(x => new { x.UserId, x.TenantId }).IsUnique();
            b.HasIndex(x => x.TenantId);
        });

        ApplyGlobalFilters(modelBuilder);

        // Sprint 606: o utilizador vê-se na sua empresa e nas empresas a que tem acesso. Sem isto, ao
        // trabalhar na Cortex o próprio dono deixava de existir para o Identity (GetUserAsync → null).
        modelBuilder.Entity<AppUser>().HasQueryFilter(u => CurrentTenantId == null
            || u.TenantId == CurrentTenantId
            || AcessosEmpresa.Any(a => a.UserId == u.Id && a.TenantId == CurrentTenantId));
    }

    private void ApplyGlobalFilters(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var clrType = entityType.ClrType;
            if (clrType == typeof(AppUser)) continue; // Sprint 606: filtro próprio (acessos a outras empresas)

            var isSoftDelete = typeof(BaseEntity).IsAssignableFrom(clrType);
            var isMultiTenant = typeof(ITenantEntity).IsAssignableFrom(clrType);

            if (!isSoftDelete && !isMultiTenant) continue;

            var parameter = Expression.Parameter(clrType, "e");
            Expression? body = null;

            if (isSoftDelete)
            {
                var prop = Expression.Property(parameter, nameof(BaseEntity.IsDeleted));
                body = Expression.Equal(prop, Expression.Constant(false));
            }

            if (isMultiTenant)
            {
                var prop = Expression.Property(parameter, nameof(ITenantEntity.TenantId));
                var propAsNullable = Expression.Convert(prop, typeof(Guid?));
                var tenantIdExpr = Expression.Property(
                    Expression.Constant(this),
                    nameof(CurrentTenantId));
                var tenantCheck = Expression.OrElse(
                    Expression.Equal(tenantIdExpr, Expression.Constant(null, typeof(Guid?))),
                    Expression.Equal(propAsNullable, tenantIdExpr));
                body = body is null ? tenantCheck : Expression.AndAlso(body, tenantCheck);
            }

            if (body is null) continue;

            var lambda = Expression.Lambda(body, parameter);
            modelBuilder.Entity(clrType).HasQueryFilter(lambda);
        }
    }

    public Guid? CurrentTenantId => _tenantContext.TenantId;

    public override int SaveChanges()
    {
        StampAuditFields();
        EnforceTenantOnInsert();
        var auditEntries = CaptureAuditEntries();
        var result = base.SaveChanges();
        PersistAuditEntries(auditEntries);
        return result;
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampAuditFields();
        EnforceTenantOnInsert();
        var auditEntries = CaptureAuditEntries();
        var result = base.SaveChanges(acceptAllChangesOnSuccess);
        PersistAuditEntries(auditEntries);
        return result;
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => SaveChangesAsync(true, cancellationToken);

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampAuditFields();
        EnforceTenantOnInsert();
        var auditEntries = CaptureAuditEntries();
        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        await PersistAuditEntriesAsync(auditEntries, cancellationToken);
        return result;
    }

    public IDisposable HardDeleteScope()
    {
        var previousHardDelete = _hardDeleteMode;
        var previousSuppressAudit = _suppressAudit;
        _hardDeleteMode = true;
        _suppressAudit = true;
        return new Scope(() =>
        {
            _hardDeleteMode = previousHardDelete;
            _suppressAudit = previousSuppressAudit;
        });
    }

    private void StampAuditFields()
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAt = now;
                    break;
                case EntityState.Modified:
                    entry.Entity.UpdatedAt = now;
                    break;
                case EntityState.Deleted when entry.Entity is BaseEntity && !_hardDeleteMode:
                    entry.State = EntityState.Modified;
                    entry.Entity.IsDeleted = true;
                    entry.Entity.UpdatedAt = now;
                    break;
            }
        }
    }

    private void EnforceTenantOnInsert()
    {
        if (!_tenantContext.HasTenant) return;
        var tenantId = _tenantContext.TenantId!.Value;

        foreach (var entry in ChangeTracker.Entries<ITenantEntity>())
        {
            if (entry.State == EntityState.Added && entry.Entity.TenantId == Guid.Empty)
            {
                entry.Entity.TenantId = tenantId;
            }
        }
    }

    private List<AuditEntry> CaptureAuditEntries()
    {
        if (_suppressAudit) return new List<AuditEntry>();

        var now = DateTime.UtcNow;
        var entries = new List<AuditEntry>();
        foreach (var entry in ChangeTracker.Entries()
                     .Where(e => e.Entity is not AuditEntry and not RotinaRegisto && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            var tenantId = GetTenantId(entry);
            if (tenantId is null) continue;

            var entityId = GetEntityId(entry);
            var action = ResolveAuditAction(entry);
            var changes = BuildChanges(entry, action);
            entries.Add(new AuditEntry
            {
                TenantId = tenantId.Value,
                AppUserId = _currentUser?.UserId,
                Action = action,
                EntityType = entry.Metadata.ClrType.Name,
                EntityId = entityId,
                ChangesJson = changes.Count == 0 ? null : JsonSerializer.Serialize(changes),
                IpAddress = _currentUser?.IpAddress,
                UserAgent = _currentUser?.UserAgent,
                CreatedAt = now,
            });
        }
        return entries;
    }

    private void PersistAuditEntries(IReadOnlyList<AuditEntry> auditEntries)
    {
        if (auditEntries.Count == 0) return;
        try
        {
            _suppressAudit = true;
            AuditEntries.AddRange(auditEntries);
            base.SaveChanges();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError($"Failed to persist audit entries: {ex}");
        }
        finally
        {
            _suppressAudit = false;
        }
    }

    private async Task PersistAuditEntriesAsync(IReadOnlyList<AuditEntry> auditEntries, CancellationToken ct)
    {
        if (auditEntries.Count == 0) return;
        try
        {
            _suppressAudit = true;
            AuditEntries.AddRange(auditEntries);
            await base.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceError($"Failed to persist audit entries: {ex}");
        }
        finally
        {
            _suppressAudit = false;
        }
    }

    private Guid? GetTenantId(EntityEntry entry)
    {
        if (entry.Entity is ITenantEntity tenantEntity && tenantEntity.TenantId != Guid.Empty)
            return tenantEntity.TenantId;
        return _tenantContext.TenantId;
    }

    private static Guid? GetEntityId(EntityEntry entry)
    {
        var prop = entry.Properties.FirstOrDefault(p => p.Metadata.Name == "Id");
        return prop?.CurrentValue is Guid id ? id : prop?.OriginalValue is Guid original ? original : null;
    }

    private static AuditAction ResolveAuditAction(EntityEntry entry)
    {
        if (entry.State == EntityState.Added) return AuditAction.Create;
        if (entry.State == EntityState.Deleted) return AuditAction.Delete;
        if (entry.Properties.Any(p => p.Metadata.Name == nameof(BaseEntity.IsDeleted) && p.IsModified && p.CurrentValue is true))
            return AuditAction.Delete;
        return AuditAction.Update;
    }

    private static Dictionary<string, object?> BuildChanges(EntityEntry entry, AuditAction action)
    {
        var result = new Dictionary<string, object?>();
        foreach (var prop in entry.Properties)
        {
            var name = prop.Metadata.Name;
            if (IsSensitiveAuditProperty(name)) continue;
            if (prop.Metadata.IsPrimaryKey()) continue;
            if (action == AuditAction.Update && !prop.IsModified) continue;

            result[name] = action switch
            {
                AuditAction.Create => new { current = prop.CurrentValue },
                AuditAction.Delete => new { original = prop.OriginalValue, current = prop.CurrentValue },
                _ => new { original = prop.OriginalValue, current = prop.CurrentValue },
            };
        }
        return result;
    }

    private static bool IsSensitiveAuditProperty(string name)
    {
        var normalized = name.ToLowerInvariant();
        return normalized.Contains("password")
               || normalized.Contains("apikey")
               || normalized.Contains("secret")
               || normalized.Contains("token")
               || normalized.Contains("securitystamp")
               || normalized.Contains("concurrencystamp");
    }

    private sealed class Scope : IDisposable
    {
        private readonly Action _onDispose;
        private bool _disposed;

        public Scope(Action onDispose) => _onDispose = onDispose;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _onDispose();
        }
    }
}
