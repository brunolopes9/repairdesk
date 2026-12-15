using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Entities;
using RepairDesk.Core.Enums;
using RepairDesk.DAL.Persistence;
using RepairDesk.Services.Push;

namespace RepairDesk.API.HostedServices;

/// <summary>
/// 15/12/2026 (Bruno: «um pedido do site ficou 9 dias sem resposta — não pode voltar a acontecer»): todos os dias
/// às 09:00 (Lisboa) manda ao dono um email + push com os pedidos online ainda por tratar há mais de 24 h.
/// O aviso imediato (email + push) sai no momento do pedido — ver <see cref="AvisoPedidoOnline"/>.
/// </summary>
public sealed class PedidosOnlinePendentesHostedService : BackgroundService
{
    private static readonly TimeZoneInfo Lisboa = TimeZoneInfo.FindSystemTimeZoneById("Europe/Lisbon");
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PedidosOnlinePendentesHostedService> _log;
    private DateOnly _ultimoDia;

    public PedidosOnlinePendentesHostedService(IServiceScopeFactory scopes, ILogger<PedidosOnlinePendentesHostedService> log)
    {
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(3), ct); } catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            var agora = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Lisboa);
            var hoje = DateOnly.FromDateTime(agora);
            if (agora.Hour >= 9 && _ultimoDia != hoje)
            {
                try { await TickAsync(ct); _ultimoDia = hoje; }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { _log.LogError(ex, "Lembrete de pedidos online falhou — tenta outra vez dentro de 15 min."); }
            }
            try { await Task.Delay(TimeSpan.FromMinutes(15), ct); } catch (OperationCanceledException) { break; }
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var email = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        var push = scope.ServiceProvider.GetRequiredService<IStaffPushQueue>();
        var limite = DateTime.UtcNow.AddHours(-24);
        var pendentes = await db.RepairRequests.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.Estado == RepairRequestEstado.Pendente && !r.IsDeleted && r.CreatedAt < limite)
            .OrderBy(r => r.CreatedAt).Take(200).ToListAsync(ct);
        foreach (var grupo in pendentes.GroupBy(r => r.TenantId))
        {
            var tenant = await db.Tenants.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(t => t.Id == grupo.Key, ct);
            if (tenant is null) continue;
            var n = grupo.Count();
            await push.EnqueueAsync(new StaffPushJob(grupo.Key, $"⏰ {n} pedido(s) online por responder",
                string.Join(" · ", grupo.Take(3).Select(r => $"{r.Nome} — {r.Equipamento}")), "/pedidos-online", "repair-request-pendentes"), ct);
            if (email.IsConfigured && !string.IsNullOrWhiteSpace(tenant.Email))
            {
                var (assunto, html, texto) = AvisoPedidoOnline.Lembrete(grupo.ToList());
                await email.SendAsync(new EmailMessage(tenant.Email, assunto, html, texto), ct);
            }
            _log.LogInformation("Lembrete de {N} pedido(s) online pendentes enviado ao tenant {Tenant}", n, grupo.Key);
        }
    }
}

/// <summary>15/12: emails ao dono sobre pedidos online (o cliente nunca os recebe).</summary>
public static class AvisoPedidoOnline
{
    private const string Link = "https://app.lopestech.pt/pedidos-online";

    public static (string Assunto, string Html, string Texto) Novo(RepairRequest r)
    {
        var assunto = $"📥 Novo pedido online — {r.Nome} · {r.Equipamento}";
        var texto = $"Novo pedido no site (responde hoje!)\n\nNome: {r.Nome}\nTelefone: {r.Telefone ?? "—"}\nEmail: {r.Email ?? "—"}\n"
            + $"Equipamento: {r.Equipamento}\n\n{r.Descricao}\n\nAbrir no Mender: {Link}";
        var wa = Wa(r.Telefone);
        var html = Caixa("Novo pedido no site — responde hoje",
            Linha("Nome", r.Nome) + Linha("Telefone", r.Telefone) + Linha("Email", r.Email) + Linha("Equipamento", r.Equipamento)
            + $"<p style=\"margin:14px 0;padding:12px 14px;background:#F4F4F5;border-radius:8px;white-space:pre-wrap\">{H(r.Descricao)}</p>"
            + Botao("Abrir no Mender", Link) + (wa is null ? "" : " " + Botao("Responder no WhatsApp", wa, "#16A34A")));
        return (assunto, html, texto);
    }

    public static (string Assunto, string Html, string Texto) Lembrete(IReadOnlyList<RepairRequest> lista)
    {
        var assunto = $"⏰ {lista.Count} pedido(s) online por responder no site";
        var sb = new StringBuilder();
        var tx = new StringBuilder($"Pedidos online ainda por tratar (há mais de 24 h):\n\n");
        foreach (var r in lista)
        {
            var dias = Math.Max(1, (int)(DateTime.UtcNow - r.CreatedAt).TotalDays);
            sb.Append($"<tr><td style=\"padding:10px 0;border-bottom:1px solid #E4E4E7\"><b>{H(r.Nome)}</b> · {H(r.Equipamento)}"
                + $"<br><span style=\"color:#71717A;font-size:13px\">{H(r.Telefone ?? r.Email ?? "")} · há {dias} dia(s)</span>"
                + $"<br><span style=\"font-size:13px\">{H(Corta(r.Descricao, 160))}</span></td></tr>");
            tx.Append($"- {r.Nome} · {r.Equipamento} · {r.Telefone ?? r.Email} · há {dias} dia(s)\n");
        }
        var html = Caixa(assunto, $"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\">{sb}</table><p style=\"margin:16px 0 0\">{Botao("Responder agora", Link)}</p>");
        return (assunto, html, tx + $"\nAbrir no Mender: {Link}");
    }

    private static string? Wa(string? tel)
    {
        var d = new string((tel ?? "").Where(char.IsDigit).ToArray());
        if (d.Length == 9) d = "351" + d;
        return d.Length >= 11 ? $"https://wa.me/{d}" : null;
    }

    private static string Caixa(string titulo, string corpo)
        => "<div style=\"font-family:-apple-system,'Segoe UI',Roboto,Arial,sans-serif;font-size:15px;line-height:1.5;color:#18181B;max-width:560px\">"
           + $"<h2 style=\"margin:0 0 12px;font-size:19px\">{H(titulo)}</h2>{corpo}</div>";

    private static string Linha(string k, string? v)
        => string.IsNullOrWhiteSpace(v) ? "" : $"<div><span style=\"color:#71717A\">{k}:</span> <b>{H(v)}</b></div>";

    private static string Botao(string t, string url, string cor = "#2563EB")
        => $"<a href=\"{H(url)}\" style=\"display:inline-block;margin-top:6px;padding:11px 18px;border-radius:9px;background:{cor};color:#fff;font-weight:600;text-decoration:none\">{H(t)}</a>";

    private static string Corta(string s, int n) => s.Length <= n ? s : s[..n] + "…";
    private static string H(string s) => WebUtility.HtmlEncode(s);
}
