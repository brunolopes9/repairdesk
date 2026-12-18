using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RepairDesk.API.Infrastructure;
using RepairDesk.Core.Abstractions;
using RepairDesk.DAL.Persistence;
using RepairDesk.Services.Loja;

namespace RepairDesk.API.Controllers;

/// <summary>
/// Sprint 656: checkout e seguimento da loja do lopestech.pt — **sem autenticação**. A empresa vem do IntakeSlug
/// (o mesmo do formulário de pedidos de reparação); a partir daí tudo corre dentro dessa empresa (filtros normais).
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/public/loja")]
public sealed class PublicLojaController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IEncomendaLojaService _service;
    private readonly IContaLojaService _conta;
    private readonly INewsletterService _newsletter;
    private const string HeaderSessao = "X-Loja-Sessao";
    private readonly IEncomendaLojaRepository _repo;
    private readonly StripeOptions _stripe;
    private readonly ILogger<PublicLojaController> _log;
    private readonly ISecretProtector _secrets;

    public PublicLojaController(AppDbContext db, IEncomendaLojaService service, IEncomendaLojaRepository repo,
        IOptions<StripeOptions> stripe, ILogger<PublicLojaController> log, IContaLojaService conta, INewsletterService newsletter,
        ISecretProtector secrets)
    {
        _secrets = secrets;
        _conta = conta;
        _newsletter = newsletter;
        _db = db;
        _service = service;
        _repo = repo;
        _stripe = stripe.Value;
        _log = log;
    }

    [HttpPost("{intakeSlug}/checkout")]
    [EnableRateLimiting("public-portal")]
    public async Task<ActionResult<CheckoutResultado>> Checkout(string intakeSlug, [FromBody] CheckoutRequest req, CancellationToken ct)
    {
        // Campo-armadilha preenchido = bot. Resposta neutra, nada criado.
        if (!string.IsNullOrWhiteSpace(req.Website)) return BadRequest();
        if (!await EntrarNaEmpresa(intakeSlug, ct)) return NotFound();
        var cliente = await _conta.ClienteDaSessaoAsync(Request.Headers[HeaderSessao], ct);
        return Ok(await _service.CheckoutAsync(req, ct, cliente?.Id));
    }

    /// <summary>14/12: o carrinho valida o código de desconto (o checkout volta a validar — o preço é sempre do servidor).</summary>
    [HttpPost("{intakeSlug}/desconto")]
    [EnableRateLimiting("loja-desconto")]
    public async Task<ActionResult<ValidarCodigoResultado>> Desconto(string intakeSlug, [FromBody] ValidarCodigoRequest req, CancellationToken ct)
    {
        if (!await EntrarNaEmpresa(intakeSlug, ct)) return NotFound();
        return Ok(await _service.ValidarCodigoAsync(req, ct));
    }

    /// <summary>23/11: métodos de pagamento para o checkout («mbway», «mb» no site; «link» = cartão/Apple/Google Pay).</summary>
    [HttpGet("{intakeSlug}/pagamentos")]
    [EnableRateLimiting("public-portal")]
    public async Task<ActionResult<IReadOnlyList<string>>> Pagamentos(string intakeSlug, CancellationToken ct)
    {
        if (!await EntrarNaEmpresa(intakeSlug, ct)) return NotFound();
        return Ok(await _service.MetodosPagamentoAsync(ct));
    }

    [HttpGet("{intakeSlug}/encomendas/{referencia}")]
    [EnableRateLimiting("loja-leve")]
    public async Task<ActionResult<EncomendaPublicaDto>> Encomenda(string intakeSlug, string referencia, [FromQuery] string t, CancellationToken ct)
    {
        if (!await EntrarNaEmpresa(intakeSlug, ct)) return NotFound();
        return Ok(await _service.EstadoPublicoAsync(referencia, t, ct));
    }

    // ---- Sprint 659: contas de cliente (email + palavra-passe; sessão no cabeçalho X-Loja-Sessao) ----

    [HttpPost("{intakeSlug}/conta/registar")]
    [EnableRateLimiting("auth-strict")]
    public async Task<ActionResult<SessaoLojaDto>> Registar(string intakeSlug, [FromBody] RegistoLojaRequest req, CancellationToken ct)
        => await EntrarNaEmpresa(intakeSlug, ct) ? Ok(await _conta.RegistarAsync(req, ct)) : NotFound();

    [HttpPost("{intakeSlug}/conta/entrar")]
    [EnableRateLimiting("auth-strict")]
    public async Task<ActionResult<SessaoLojaDto>> Entrar(string intakeSlug, [FromBody] EntrarLojaRequest req, CancellationToken ct)
        => await EntrarNaEmpresa(intakeSlug, ct) ? Ok(await _conta.EntrarAsync(req, ct)) : NotFound();

    /// <summary>23/11: que botões «Continuar com…» o site mostra (só ids públicos).</summary>
    [HttpGet("{intakeSlug}/conta/provedores")]
    [EnableRateLimiting("public-portal")]
    public async Task<ActionResult<ProvedoresLoginDto>> Provedores(string intakeSlug, [FromServices] ILoginSocialLoja social, CancellationToken ct)
        => await EntrarNaEmpresa(intakeSlug, ct) ? Ok(await social.ProvedoresAsync(ct)) : NotFound();

    /// <summary>23/11: entrar com Google (ID token) ou Facebook (access token) — confirmado no próprio fornecedor.</summary>
    [HttpPost("{intakeSlug}/conta/social")]
    [EnableRateLimiting("auth-strict")]
    public async Task<ActionResult<SessaoLojaDto>> Social(string intakeSlug, [FromBody] EntrarSocialRequest req, [FromServices] ILoginSocialLoja social, CancellationToken ct)
        => await EntrarNaEmpresa(intakeSlug, ct) ? Ok(await social.EntrarAsync(req, ct)) : NotFound();

    [HttpPost("{intakeSlug}/conta/sair")]
    [EnableRateLimiting("public-portal")]
    public async Task<IActionResult> Sair(string intakeSlug, CancellationToken ct)
    {
        if (!await EntrarNaEmpresa(intakeSlug, ct)) return NotFound();
        await _conta.SairAsync(Request.Headers[HeaderSessao], ct);
        return NoContent();
    }

    [HttpGet("{intakeSlug}/conta/eu")]
    [EnableRateLimiting("public-portal")]
    public async Task<ActionResult<ClienteLojaDto>> Eu(string intakeSlug, CancellationToken ct)
    {
        if (!await EntrarNaEmpresa(intakeSlug, ct)) return NotFound();
        var c = await _conta.ClienteDaSessaoAsync(Request.Headers[HeaderSessao], ct);
        return c is null ? Unauthorized() : Ok(new ClienteLojaDto(c.Nome, c.Email, c.Telefone));
    }

    [HttpGet("{intakeSlug}/conta/encomendas")]
    [EnableRateLimiting("public-portal")]
    public async Task<ActionResult<IReadOnlyList<EncomendaPublicaDto>>> MinhasEncomendas(string intakeSlug, CancellationToken ct)
    {
        if (!await EntrarNaEmpresa(intakeSlug, ct)) return NotFound();
        if (await _conta.ClienteDaSessaoAsync(Request.Headers[HeaderSessao], ct) is null) return Unauthorized();
        return Ok(await _conta.EncomendasAsync(Request.Headers[HeaderSessao], ct));
    }

    [HttpPost("{intakeSlug}/conta/recuperar")]
    [EnableRateLimiting("auth-reset")]
    public async Task<IActionResult> Recuperar(string intakeSlug, [FromBody] PedirResetLojaRequest req, CancellationToken ct)
    {
        if (!await EntrarNaEmpresa(intakeSlug, ct)) return NotFound();
        await _conta.PedirResetAsync(req, ct);
        return Accepted();
    }

    [HttpPost("{intakeSlug}/conta/redefinir")]
    [EnableRateLimiting("auth-strict")]
    public async Task<ActionResult<SessaoLojaDto>> Redefinir(string intakeSlug, [FromBody] RedefinirLojaRequest req, CancellationToken ct)
        => await EntrarNaEmpresa(intakeSlug, ct) ? Ok(await _conta.RedefinirAsync(req, ct)) : NotFound();

    // ---- Sprint 661: newsletter (confirmação dupla) ----

    [HttpPost("{intakeSlug}/newsletter")]
    [EnableRateLimiting("loja-desconto")]
    public async Task<IActionResult> SubscreverNewsletter(string intakeSlug, [FromBody] SubscreverNewsletterRequest req, CancellationToken ct)
    {
        // Campo-armadilha preenchido = bot: mesma resposta, nada guardado nem enviado.
        if (!string.IsNullOrWhiteSpace(req.Website)) return Accepted();
        if (!await EntrarNaEmpresa(intakeSlug, ct)) return NotFound();
        await _newsletter.SubscreverAsync(req, ct);
        return Accepted();
    }

    [HttpPost("{intakeSlug}/newsletter/confirmar")]
    [EnableRateLimiting("auth-strict")]
    public async Task<IActionResult> ConfirmarNewsletter(string intakeSlug, [FromBody] TokenNewsletterRequest req, CancellationToken ct)
    {
        if (!await EntrarNaEmpresa(intakeSlug, ct)) return NotFound();
        await _newsletter.ConfirmarAsync(req.Token, ct);
        return NoContent();
    }

    [HttpPost("{intakeSlug}/newsletter/cancelar")]
    [EnableRateLimiting("auth-strict")]
    public async Task<IActionResult> CancelarNewsletter(string intakeSlug, [FromBody] TokenNewsletterRequest req, CancellationToken ct)
    {
        if (!await EntrarNaEmpresa(intakeSlug, ct)) return NotFound();
        await _newsletter.CancelarAsync(req.Token, ct);
        return NoContent();
    }

    // ---- 23/11: visitas do site (js/visitas.js) ----

    /// <summary>
    /// Lote de eventos de uma página (sendBeacon → text/plain, para não haver preflight de CORS). Nunca devolve erro
    /// ao site: um evento perdido não pode estragar a navegação. O cliente com sessão na loja fica identificado; nas
    /// compras sem conta, o nome vem da encomenda (pela referência).
    /// </summary>
    [HttpPost("{intakeSlug}/eventos")]
    [EnableRateLimiting("loja-leve")]
    [RequestSizeLimit(40_000)]
    public async Task<IActionResult> Eventos(string intakeSlug, [FromServices] IVisitasSiteService visitas, CancellationToken ct)
    {
        if (DispositivoInterno.Eh(Request)) return NoContent(); // navegador onde se usa o Mender = visita da casa, nunca conta
        string corpo;
        using (var leitor = new StreamReader(Request.Body)) corpo = await leitor.ReadToEndAsync(ct);
        EventosSiteRequest? req;
        try { req = JsonSerializer.Deserialize<EventosSiteRequest>(corpo, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException) { return NoContent(); }
        if (req?.E is not { Count: > 0 }) return NoContent();
        if (!await EntrarNaEmpresa(intakeSlug, ct)) return NotFound();
        string? cliente = null;
        if (!string.IsNullOrWhiteSpace(req.Loja)) cliente = (await _conta.ClienteDaSessaoAsync(req.Loja, ct))?.Nome;
        if (cliente is null && req.E.FirstOrDefault(e => e.T is "compra" or "pagamento" or "checkout" && !string.IsNullOrWhiteSpace(e.Rf)) is { } ev)
        {
            // 18/12: as referências são sequenciais (fáceis de adivinhar) — só se junta o nome a uma encomenda acabada de fazer.
            var enc = await _repo.FindByReferenciaAsync(ev.Rf!.Trim(), ct);
            if (enc is not null && DateTime.UtcNow - enc.CreatedAt < TimeSpan.FromHours(2)) cliente = enc.Nome;
        }
        await visitas.RegistarAsync(req, Request.Headers.UserAgent.ToString(), cliente, ct);
        return NoContent();
    }

    // ---- Sprint 682: «Avisa-me quando houver» ----

    [HttpPost("{intakeSlug}/alertas-stock")]
    [EnableRateLimiting("loja-desconto")]
    public async Task<IActionResult> AlertaStock(string intakeSlug, [FromBody] AlertaStockRequest req,
        [FromServices] IAlertaStockService alertas, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(req.Website)) return Accepted(); // armadilha para bots
        if (!await EntrarNaEmpresa(intakeSlug, ct)) return NotFound();
        await alertas.RegistarAsync(req, ct);
        return Accepted();
    }

    /// <summary>
    /// Sprint 690: callback do ifthenpay (Pay by Link) — GET com <c>key</c> (anti-phishing), <c>id</c> (a referência da
    /// encomenda), <c>amount</c>, <c>payment_datetime</c> e <c>payment_method</c>. Só um callback com a chave certa e o
    /// valor certo confirma o pagamento. 200 = recebido (o ifthenpay deixa de repetir); a confirmação é idempotente.
    /// </summary>
    [HttpGet("{intakeSlug}/ifthenpay/callback")]
    public async Task<IActionResult> IfthenpayCallback(string intakeSlug, [FromQuery] string? key, [FromQuery] string? id,
        [FromQuery] string? amount, [FromQuery(Name = "payment_datetime")] string? quando,
        [FromQuery(Name = "payment_method")] string? metodo, CancellationToken ct, [FromQuery] string? orderId = null)
    {
        id ??= orderId; // 23/11: callbacks do MB WAY/Multibanco diretos trazem «orderId» em vez de «id»
        var tenant = await _db.Tenants.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.IntakeSlug == intakeSlug && t.IsActive, ct);
        var esperada = tenant?.IfthenpayAntiPhishingKeyCipherText is { } c ? _secrets.Unprotect(c) : null;
        if (tenant is null || !IfthenpayLojaCheckout.ChaveValida(key, esperada))
        {
            _log.LogWarning("Callback do ifthenpay com chave inválida (loja {Slug}, id {Id})", intakeSlug, id);
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        Entrar(tenant.Id);
        var e = string.IsNullOrWhiteSpace(id) ? null : await _repo.FindByStripeSessionGlobalAsync(IfthenpayLojaCheckout.SessaoDe(id.Trim()), ct);
        if (e is null || e.TenantId != tenant.Id)
        {
            _log.LogWarning("Callback do ifthenpay para encomenda desconhecida {Id}", id);
            return Ok();
        }
        if (!IfthenpayLojaCheckout.ValorBate(amount, e.TotalCents))
        {
            // Nunca confirmar um valor diferente do total — fica registado para o dono ver.
            _log.LogError("Callback do ifthenpay com valor {Valor} diferente do total {Total} da encomenda {Ref}", amount, e.TotalCents / 100m, e.Referencia);
            await _service.RegistarValorDiferenteAsync(e, amount, ct); // 18/12: antes só ficava no log — agora o dono é avisado
            return Ok();
        }
        var metodoTxt = string.IsNullOrWhiteSpace(metodo) ? "ifthenpay" : $"ifthenpay {metodo.Trim()}";
        await _service.ConfirmarPagamentoAsync(e, metodoTxt.Length > 60 ? metodoTxt[..60] : metodoTxt, ct);
        _log.LogInformation("Encomenda {Ref} paga pelo ifthenpay ({Metodo}, {Quando})", e.Referencia, metodo, quando);
        return Ok();
    }

    /// <summary>Eventos do Stripe. Assinatura obrigatória; responde 200 a eventos que não interessam (senão o Stripe repete).</summary>
    [HttpPost("stripe/webhook")]
    public async Task<IActionResult> StripeWebhook(CancellationToken ct)
    {
        string payload;
        using (var reader = new StreamReader(Request.Body)) payload = await reader.ReadToEndAsync(ct);
        if (!Services.Loja.StripeWebhook.AssinaturaValida(payload, Request.Headers["Stripe-Signature"], _stripe.WebhookSecret, DateTimeOffset.UtcNow))
        {
            _log.LogWarning("Webhook do Stripe com assinatura inválida");
            return BadRequest();
        }

        string? tipo, sessionId, paymentStatus, paymentIntent;
        try
        {
            using var doc = JsonDocument.Parse(payload);
            tipo = doc.RootElement.GetProperty("type").GetString();
            var obj = doc.RootElement.GetProperty("data").GetProperty("object");
            if (obj.TryGetProperty("object", out var o) && o.GetString() != "checkout.session") return Ok();
            sessionId = obj.TryGetProperty("id", out var id) ? id.GetString() : null;
            paymentStatus = obj.TryGetProperty("payment_status", out var ps) ? ps.GetString() : null;
            paymentIntent = obj.TryGetProperty("payment_intent", out var pi) && pi.ValueKind == JsonValueKind.String ? pi.GetString() : null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            _log.LogWarning(ex, "Webhook do Stripe ilegível");
            return BadRequest();
        }
        if (string.IsNullOrEmpty(sessionId)) return Ok();

        var e = await _repo.FindByStripeSessionGlobalAsync(sessionId, ct);
        if (e is null)
        {
            _log.LogInformation("Webhook do Stripe para sessão desconhecida {Sessao}", sessionId);
            return Ok();
        }
        Entrar(e.TenantId);

        switch (tipo)
        {
            case "checkout.session.completed" when paymentStatus == "paid":
            case "checkout.session.async_payment_succeeded":
                await _service.ConfirmarPagamentoAsync(e, paymentIntent, ct);
                break;
            case "checkout.session.expired":
            case "checkout.session.async_payment_failed":
                await _service.ExpirarAsync(e, ct);
                break;
        }
        return Ok();
    }

    private async Task<bool> EntrarNaEmpresa(string intakeSlug, CancellationToken ct)
    {
        var tenantId = await _db.Tenants.IgnoreQueryFilters()
            .Where(t => t.IntakeSlug == intakeSlug && t.IsActive).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
        if (tenantId is null) return false;
        Entrar(tenantId.Value);
        return true;
    }

    /// <summary>Identidade mínima do pedido anónimo: só a empresa (para os filtros e serviços correrem dentro dela).</summary>
    private void Entrar(Guid tenantId)
        => HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(HttpTenantContext.TenantIdClaim, tenantId.ToString()) }, authenticationType: null));
}
