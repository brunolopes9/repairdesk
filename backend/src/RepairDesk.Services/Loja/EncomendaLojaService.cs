using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RepairDesk.Common.Helpers;
using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Entities;
using RepairDesk.Core.Enums;
using RepairDesk.Core.Exceptions;
using RepairDesk.Services.Artigos;
using RepairDesk.Services.Moloni;
using RepairDesk.Services.Push;
using RepairDesk.Services.Vendas;

namespace RepairDesk.Services.Loja;

// ---- Pedidos e respostas -------------------------------------------------------------------------

public sealed record CheckoutLinhaRequest(string Slug, int Quantidade);

/// <summary><c>Website</c> é o campo-armadilha (escondido) — só os bots o preenchem.</summary>
public sealed record CheckoutRequest(
    IReadOnlyList<CheckoutLinhaRequest> Linhas, string Nome, string Email, string Telefone, string? Nif,
    string Morada, string CodigoPostal, string Localidade, string? Notas, bool AceitaTermos, string? Website = null,
    /// <summary>23/11: «mbway» ou «mb» pagam dentro do site; «link» (ou vazio) abre a página do ifthenpay (cartão, Apple/Google Pay).</summary>
    string? Metodo = null, string? TelefoneMbWay = null,
    /// <summary>14/12: código de desconto escrito no carrinho (opcional).</summary>
    string? CodigoDesconto = null,
    /// <summary>15/12: morada de faturação diferente da de entrega (todos null = a mesma). Nome opcional.</summary>
    string? FaturacaoNome = null, string? FaturacaoMorada = null, string? FaturacaoCodigoPostal = null, string? FaturacaoLocalidade = null);

/// <param name="UrlPagamento">Só no pagamento por página externa (cartão…). Null quando se paga no site (MB WAY/Multibanco).</param>
/// <param name="Token">23/11: para o site seguir o pagamento (página da encomenda) sem sair da loja.</param>
public sealed record CheckoutResultado(string Referencia, string? UrlPagamento, string? Token = null, PagamentoNoSiteDto? Pagamento = null);

public sealed record EncomendaPublicaLinhaDto(string Titulo, string Slug, int Quantidade, decimal PrecoUnitario);

/// <summary>O que o cliente vê na página de seguimento — sem morada completa nem dados de pagamento. <c>Email</c> só vai
/// com o link privado da encomenda (token): a página de confirmação passa-o ao convite do Google Avaliações do Consumidor.</summary>
public sealed record EncomendaPublicaDto(
    string Referencia, EncomendaLojaEstado Estado, string EstadoTexto, DateTime CriadaEm, string Nome,
    IReadOnlyList<EncomendaPublicaLinhaDto> Linhas, decimal Subtotal, decimal Portes, decimal Total,
    string Transportadora, string? NumeroSeguimento, DateTime? PagaEm, DateTime? EnviadaEm, DateTime? EntregueEm,
    string? Email = null,
    /// <summary>23/11: pagamento no site — a referência Multibanco volta a aparecer; «recusado»/«expirado» no MB WAY.</summary>
    PagamentoNoSiteDto? Pagamento = null, string? PagamentoEstado = null,
    /// <summary>14/12: desconto do código (0 = sem desconto).</summary>
    decimal Desconto = 0, string? CodigoDesconto = null,
    /// <summary>17/12: histórico na página do cliente.</summary>
    DateTime? EmPreparacaoEm = null, DateTime? CanceladaEm = null);

public sealed record EncomendaLojaLinhaDto(Guid ProdutoLojaId, Guid? ArtigoId, string Slug, string Titulo, int Quantidade, decimal PrecoUnitario);

/// <summary>Vista do dono.</summary>
public sealed record EncomendaLojaDto(
    Guid Id, int Numero, string Referencia, EncomendaLojaEstado Estado, DateTime CriadaEm,
    string Nome, string Email, string Telefone, string? Nif, string Morada, string CodigoPostal, string Localidade, string? Notas,
    string Transportadora, decimal Subtotal, decimal Portes, decimal Total,
    DateTime? PagaEm, DateTime? EnviadaEm, DateTime? EntregueEm, DateTime? CanceladaEm, string? NumeroSeguimento,
    Guid? VendaId, string? Problema, IReadOnlyList<EncomendaLojaLinhaDto> Linhas,
    decimal Desconto = 0, string? CodigoDesconto = null, string? MetodoPagamento = null,
    /// <summary>14/12: fatura da venda (null = por emitir) e quando foi enviada ao cliente.</summary>
    string? FaturaNumero = null, DateTime? FaturaEnviadaEm = null,
    /// <summary>15/12: morada de faturação (null = a de entrega).</summary>
    string? FaturacaoNome = null, string? FaturacaoMorada = null, string? FaturacaoCodigoPostal = null, string? FaturacaoLocalidade = null);

public sealed record MudarEstadoEncomendaRequest(EncomendaLojaEstado Estado, string? NumeroSeguimento = null);

/// <summary>14/12: manda os emails de exemplo ao dono para ver como ficam. <c>Para</c> vazio = email da empresa.</summary>
public sealed record EmailsTesteRequest(string? Para);
public sealed record EmailsTesteResultado(string Para, int Enviados);

public interface IEncomendaLojaService
{
    /// <summary>Público: valida o carrinho com os preços do servidor, cria a encomenda e a página de pagamento do Stripe.</summary>
    Task<CheckoutResultado> CheckoutAsync(CheckoutRequest req, CancellationToken ct = default, Guid? clienteLojaId = null);
    /// <summary>Webhook: pagamento confirmado. Idempotente (o Stripe pode repetir o evento).</summary>
    Task ConfirmarPagamentoAsync(EncomendaLoja encomenda, string? paymentIntentId, CancellationToken ct = default);
    /// <summary>Webhook: a sessão expirou ou o pagamento assíncrono (Multibanco) falhou.</summary>
    Task ExpirarAsync(EncomendaLoja encomenda, CancellationToken ct = default);
    /// <summary>Público: estado para a página de seguimento (precisa do token do link).</summary>
    Task<EncomendaPublicaDto> EstadoPublicoAsync(string referencia, string token, CancellationToken ct = default);
    /// <summary>23/11: métodos para o site mostrar («mbway», «mb» no site; «link» = página externa com cartão/Apple/Google Pay).</summary>
    Task<IReadOnlyList<string>> MetodosPagamentoAsync(CancellationToken ct = default);
    /// <summary>23/11: pergunta ao ifthenpay pelos pagamentos no site ainda pendentes (Multibanco pago mais tarde). Devolve quantos confirmou.</summary>
    Task<int> VerificarPagamentosPendentesAsync(CancellationToken ct = default);
    /// <summary>18/12: o ifthenpay avisou um pagamento com valor diferente do total — não se confirma, mas o dono fica a saber.</summary>
    Task RegistarValorDiferenteAsync(EncomendaLoja e, string? valorRecebido, CancellationToken ct = default);

    Task<IReadOnlyList<EncomendaLojaDto>> ListAsync(CancellationToken ct = default);
    Task<EncomendaLojaDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<EncomendaLojaDto> MudarEstadoAsync(Guid id, MudarEstadoEncomendaRequest req, CancellationToken ct = default);
    /// <summary>14/12: emite a fatura-recibo no Moloni com os dados da encomenda (nome, NIF, morada, desconto). Não envia.</summary>
    Task<EncomendaLojaDto> EmitirFaturaAsync(Guid id, CancellationToken ct = default);
    /// <summary>22/12: a fatura que «Emitir» vai criar (cliente, linhas, IVA, total) — sem emitir.</summary>
    Task<MoloniPreviaDto> PreVisualizarFaturaAsync(Guid id, CancellationToken ct = default);
    /// <summary>14/12: envia a fatura (PDF em anexo) ao cliente — depois de o dono a rever.</summary>
    Task<EncomendaLojaDto> EnviarFaturaAsync(Guid id, CancellationToken ct = default);
    Task<EmailsTesteResultado> EmailsTesteAsync(EmailsTesteRequest req, CancellationToken ct = default);
    /// <summary>Público (carrinho): quanto vale o código para estes produtos, com os preços do servidor.</summary>
    Task<ValidarCodigoResultado> ValidarCodigoAsync(ValidarCodigoRequest req, CancellationToken ct = default);
}

/// <summary>
/// Sprint 656: encomendas da loja do lopestech.pt. O browser só manda slugs e quantidades — preço, portes e
/// disponibilidade são sempre do servidor. Paga → venda «Pronta» no Mender (o stock sai) para o dono faturar e enviar.
/// </summary>
public sealed class EncomendaLojaService : IEncomendaLojaService
{
    // 13/11/2026: o Bruno passou o envio para os CTT, 5 € por encomenda.
    public const string Transportadora = "CTT";
    public const long PortesCents = 490; // 19/11 (Bruno): CTT 4,90 € sempre — igual ao site (ENVIO_EUR)
    public const int MaxLinhas = 20;
    public const int MaxQuantidade = 10;
    /// <summary>14/12 (Bruno): as referências públicas são «LT-» + nº da encomenda + isto — a 1.ª encomenda não parece a 1.ª.</summary>
    public const int SomaNumeroPublico = 169;
    private const string AlfabetoReferencia = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // sem 0/O, 1/I

    private static readonly Regex EmailRx = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);
    private static readonly Regex CodigoPostalRx = new(@"^\d{4}-\d{3}$", RegexOptions.Compiled);

    private readonly IEncomendaLojaRepository _repo;
    private readonly ILojaService _loja;
    private readonly IArtigoService _artigos;
    private readonly IVendaService _vendas;
    private readonly IStripeCheckout _stripe;
    private readonly StripeOptions _opt;
    private readonly ITenantContext _tenant;
    private readonly IAuditLogger _audit;
    private readonly IEmailSender _email;
    private readonly IStaffPushQueue _push;
    private readonly ILogger<EncomendaLojaService> _log;
    private readonly IPagamentoNoSite? _noSite;
    private readonly ITenantRepository? _tenants;
    private readonly ICodigoDescontoService? _descontos;
    private readonly IMoloniService? _moloni;
    private readonly ISecretProtector? _secrets;
    private readonly IClienteRepository? _clientes;

    public EncomendaLojaService(IEncomendaLojaRepository repo, ILojaService loja, IArtigoService artigos, IVendaService vendas,
        IStripeCheckout stripe, IOptions<StripeOptions> opt, ITenantContext tenant, IAuditLogger audit, IEmailSender email,
        IStaffPushQueue push, ILogger<EncomendaLojaService> log, IPagamentoNoSite? noSite = null, ITenantRepository? tenants = null,
        ICodigoDescontoService? descontos = null, IMoloniService? moloni = null, ISecretProtector? secrets = null,
        IClienteRepository? clientes = null)
    {
        _clientes = clientes;
        _descontos = descontos;
        _moloni = moloni;
        _secrets = secrets;
        _noSite = noSite;
        _tenants = tenants;
        _repo = repo;
        _loja = loja;
        _artigos = artigos;
        _vendas = vendas;
        _stripe = stripe;
        _opt = opt.Value;
        _tenant = tenant;
        _audit = audit;
        _email = email;
        _push = push;
        _log = log;
    }

    // ---- Checkout ------------------------------------------------------------------------------------

    public async Task<CheckoutResultado> CheckoutAsync(CheckoutRequest req, CancellationToken ct = default, Guid? clienteLojaId = null)
    {
        var tenantId = _tenant.TenantId ?? throw new ValidationException("sem_empresa", "Loja desconhecida.");
        if (!await _stripe.ConfiguradoAsync(ct))
            throw new ValidationException("pagamentos_inativos", "Os pagamentos online ainda não estão ativos. Fala connosco pelo WhatsApp 920 182 332.");

        var dados = ValidarCliente(req);
        var pedidas = (req.Linhas ?? Array.Empty<CheckoutLinhaRequest>())
            .Where(l => l is not null && !string.IsNullOrWhiteSpace(l.Slug))
            .GroupBy(l => l.Slug.Trim())
            .Select(g => (Slug: g.Key, Quantidade: g.Sum(l => l.Quantidade)))
            .ToList();
        if (pedidas.Count == 0) throw new ValidationException("carrinho_vazio", "O carrinho está vazio.");
        if (pedidas.Count > MaxLinhas) throw new ValidationException("carrinho_grande", $"No máximo {MaxLinhas} produtos diferentes por encomenda.");

        var produtos = (await _loja.ProdutosParaVendaAsync(pedidas.Select(p => p.Slug).ToList(), ct)).ToDictionary(p => p.Slug);
        // 18/12: encomendas por pagar (dentro da janela) seguram as unidades — o email diz «fica reservada».
        var reservadas = await _repo.UnidadesReservadasAsync(produtos.Values.Select(p => p.Id).ToList(), dados.Email, ct);
        var linhas = new List<EncomendaLojaLinha>();
        foreach (var (slug, qtd) in pedidas)
        {
            if (!produtos.TryGetValue(slug, out var p))
                throw new ValidationException("produto_indisponivel", "Um dos produtos do carrinho já não está à venda. Atualiza a página.");
            if (qtd is < 1 or > MaxQuantidade)
                throw new ValidationException("quantidade_invalida", $"«{p.Titulo}»: quantidade entre 1 e {MaxQuantidade}.");
            if (p.ArtigoId is null || p.Disponibilidade != LojaDisponibilidade.EmStock)
                throw new ValidationException("produto_sem_stock", $"«{p.Titulo}» não está em stock para envio imediato.");
            if (p.Unidades is { } un && qtd > un - reservadas.GetValueOrDefault(p.Id))
                throw new ValidationException("stock_insuficiente", Math.Max(0, un - reservadas.GetValueOrDefault(p.Id)) == 0
                    ? $"«{p.Titulo}» está reservado noutra encomenda à espera de pagamento. Volta a tentar mais tarde ou fala pelo WhatsApp 920 182 332."
                    : $"«{p.Titulo}»: só há {un - reservadas.GetValueOrDefault(p.Id)} disponível(eis).");
            linhas.Add(new EncomendaLojaLinha
            {
                TenantId = tenantId, ProdutoLojaId = p.Id, ArtigoId = p.ArtigoId, Slug = p.Slug, Titulo = p.Titulo,
                Quantidade = qtd, PrecoUnitarioCents = p.PrecoCents,
            });
        }

        // 14/12: código de desconto — só nos produtos, repartido pelas linhas (vai assim para a venda e para a fatura).
        DescontoAplicado? desconto = null;
        if (!string.IsNullOrWhiteSpace(req.CodigoDesconto))
        {
            if (_descontos is null) throw new ValidationException("codigo_desconto_invalido", "Este código de desconto não é válido.");
            desconto = await _descontos.AplicarAsync(req.CodigoDesconto, linhas.Select(l => l.PrecoUnitarioCents * l.Quantidade).ToList(), ct, dados.Email);
            for (var i = 0; i < linhas.Count; i++) linhas[i].DescontoCents = desconto.PorLinha[i];
        }

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var subtotal = linhas.Sum(l => l.PrecoUnitarioCents * l.Quantidade);
        var descontoCents = desconto?.DescontoCents ?? 0;
        var e = new EncomendaLoja
        {
            TenantId = tenantId,
            Referencia = await NovaReferenciaAsync(ct),
            TokenHash = Hash(token),
            TokenCifrado = _secrets?.Protect(token),
            Estado = EncomendaLojaEstado.AguardaPagamento,
            Nome = dados.Nome, Email = dados.Email, Telefone = dados.Telefone, Nif = dados.Nif,
            Morada = dados.Morada, CodigoPostal = dados.CodigoPostal, Localidade = dados.Localidade, Notas = dados.Notas,
            FaturacaoNome = dados.Faturacao?.Nome, FaturacaoMorada = dados.Faturacao?.Morada,
            FaturacaoCodigoPostal = dados.Faturacao?.CodigoPostal, FaturacaoLocalidade = dados.Faturacao?.Localidade,
            Transportadora = Transportadora, PortesCents = PortesCents, SubtotalCents = subtotal,
            DescontoCents = descontoCents, CodigoDescontoId = desconto?.Codigo.Id, CodigoDesconto = desconto?.Codigo.Codigo,
            TotalCents = subtotal - descontoCents + PortesCents,
            Linhas = linhas,
            ClienteLojaId = clienteLojaId,
        };
        foreach (var l in linhas) l.EncomendaId = e.Id;
        await _repo.AddAsync(e, ct);
        await _repo.SaveAsync(ct);
        // O nº só existe depois de gravar: a referência passa a «LT-<nº + 169>» (antes de falar com o ifthenpay, que a usa).
        var publica = $"LT-{e.Numero + SomaNumeroPublico}";
        if (e.Numero > 0 && !await _repo.ReferenciaExisteAsync(publica, ct))
        {
            e.Referencia = publica;
            await _repo.SaveAsync(ct);
        }

        var site = _opt.SiteBase.TrimEnd('/');
        var seguimento = $"{site}/loja/encomenda?ref={e.Referencia}&t={token}";

        // 23/11: MB WAY e Multibanco pagam-se dentro do site — o cliente nunca sai da loja.
        var metodo = (req.Metodo ?? "").Trim().ToLowerInvariant();
        if (metodo is "mbway" or "mb")
        {
            if (_noSite is null || !(await _noSite.MetodosAsync(ct)).Contains(metodo))
                throw new ValidationException("metodo_indisponivel", "Esse método de pagamento não está disponível. Escolhe outro.");
            PagamentoNoSiteDto pag;
            try { pag = await _noSite.IniciarAsync(e, metodo, req.TelefoneMbWay, ct); }
            catch (DomainException)
            {
                e.Estado = EncomendaLojaEstado.Cancelada;
                e.CanceladaEm = DateTime.UtcNow;
                e.Problema = "O pagamento não foi aceite ao criar a encomenda.";
                await _repo.SaveAsync(ct);
                throw;
            }
            e.StripeSessionId = IfthenpayLojaCheckout.SessaoDe(e.Referencia); // o callback do ifthenpay encontra-a por aqui
            await _repo.SaveAsync(ct);
            await _audit.LogAsync(AuditAction.Create, nameof(EncomendaLoja), e.Id,
                new { e.Referencia, total = e.TotalCents, linhas = linhas.Count, metodo, desconto = descontoCents, codigo = e.CodigoDesconto }, tenantId, null, ct);
            if (metodo == "mb")
                await EmailCliente(e, EmailsEncomendaLoja.ReferenciaMultibanco(e, pag.Entidade ?? "", pag.Referencia ?? "", pag.Valor, pag.Validade, seguimento), ct);
            await AvisarNovaEncomenda(e, metodo == "mb" ? "Multibanco" : "MB WAY", ct);
            return new CheckoutResultado(e.Referencia, null, token, pag);
        }
        var stripeLinhas = linhas.Select(l => new StripeLinha(l.Titulo, l.PrecoUnitarioCents, l.Quantidade)).ToList();
        stripeLinhas.Add(new StripeLinha($"Envio {Transportadora} (24 h)", PortesCents, 1));
        // Pagamento por página (ifthenpay soma as linhas): o desconto entra como linha negativa.
        if (descontoCents > 0) stripeLinhas.Add(new StripeLinha($"Desconto {e.CodigoDesconto}", -descontoCents, 1));
        StripeSessao sessao;
        try
        {
            sessao = await _stripe.CriarSessaoAsync(new StripeSessaoPedido(e.Id, tenantId, e.Referencia, e.Email, stripeLinhas,
                seguimento + "&pago=1", $"{site}/loja/finalizar?cancelado=1"), ct);
        }
        catch (DomainException)
        {
            e.Estado = EncomendaLojaEstado.Cancelada;
            e.CanceladaEm = DateTime.UtcNow;
            e.Problema = "Não foi possível abrir a página de pagamento.";
            await _repo.SaveAsync(ct);
            throw;
        }
        e.StripeSessionId = sessao.Id;
        await _repo.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Create, nameof(EncomendaLoja), e.Id,
            new { e.Referencia, total = e.TotalCents, linhas = linhas.Count }, tenantId, null, ct);
        await AvisarNovaEncomenda(e, "cartão / Apple Pay / Google Pay", ct);
        return new CheckoutResultado(e.Referencia, sessao.Url);
    }

    private sealed record DadosCliente(string Nome, string Email, string Telefone, string? Nif, string Morada, string CodigoPostal, string Localidade, string? Notas,
        MoradaFaturacao? Faturacao = null);

    private sealed record MoradaFaturacao(string? Nome, string Morada, string CodigoPostal, string Localidade);

    /// <summary>Morada de faturação opcional: tudo vazio = a de entrega; se vier alguma coisa, morada/CP/localidade são obrigatórios.</summary>
    private static MoradaFaturacao? ValidarFaturacao(CheckoutRequest r)
    {
        static string? T(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var (nome, morada, cp, loc) = (T(r.FaturacaoNome), T(r.FaturacaoMorada), T(r.FaturacaoCodigoPostal), T(r.FaturacaoLocalidade));
        if (morada is null && cp is null && loc is null) return null;
        if (nome is { Length: > 120 }) throw new ValidationException("faturacao_nome_invalido", "O nome da faturação é demasiado longo.");
        if (morada is null or { Length: < 5 or > 200 }) throw new ValidationException("faturacao_morada_invalida", "Escreve a morada de faturação.");
        if (cp is null || !CodigoPostalRx.IsMatch(cp)) throw new ValidationException("faturacao_cp_invalido", "Código postal da faturação no formato 0000-000.");
        if (loc is null or { Length: < 2 or > 80 }) throw new ValidationException("faturacao_localidade_invalida", "Escreve a localidade da faturação.");
        return new MoradaFaturacao(nome is { Length: >= 3 } ? nome : null, morada, cp, loc);
    }

    private static DadosCliente ValidarCliente(CheckoutRequest r)
    {
        if (!r.AceitaTermos) throw new ValidationException("termos", "Tens de aceitar os termos e a política de devolução.");
        var nome = (r.Nome ?? "").Trim();
        if (nome.Length is < 3 or > 120) throw new ValidationException("nome_invalido", "Escreve o teu nome completo.");
        var email = (r.Email ?? "").Trim().ToLowerInvariant();
        if (email.Length > 160 || !EmailRx.IsMatch(email)) throw new ValidationException("email_invalido", "O email não parece válido.");
        var tel = new string((r.Telefone ?? "").Where(c => char.IsDigit(c) || c == '+').ToArray());
        if (tel.Count(char.IsDigit) is < 9 or > 15) throw new ValidationException("telefone_invalido", "O telefone não parece válido.");
        string? nif = null;
        if (!string.IsNullOrWhiteSpace(r.Nif))
        {
            nif = NifValidator.Normalize(r.Nif);
            if (!NifValidator.IsValid(nif)) throw new ValidationException("nif_invalido", "O NIF não é válido (deixa vazio se não queres fatura com NIF).");
        }
        var morada = (r.Morada ?? "").Trim();
        if (morada.Length is < 5 or > 200) throw new ValidationException("morada_invalida", "Escreve a morada de entrega.");
        var cp = (r.CodigoPostal ?? "").Trim();
        if (!CodigoPostalRx.IsMatch(cp)) throw new ValidationException("cp_invalido", "Código postal no formato 0000-000 (só enviamos para Portugal).");
        var loc = (r.Localidade ?? "").Trim();
        if (loc.Length is < 2 or > 80) throw new ValidationException("localidade_invalida", "Escreve a localidade.");
        var notas = string.IsNullOrWhiteSpace(r.Notas) ? null : r.Notas.Trim();
        if (notas is { Length: > 500 }) notas = notas[..500];
        return new DadosCliente(nome, email, tel, nif, morada, cp, loc, notas, ValidarFaturacao(r));
    }

    private async Task<string> NovaReferenciaAsync(CancellationToken ct)
    {
        for (var i = 0; i < 10; i++)
        {
            var sb = new StringBuilder("LT-");
            foreach (var b in RandomNumberGenerator.GetBytes(6)) sb.Append(AlfabetoReferencia[b % AlfabetoReferencia.Length]);
            var r = sb.ToString();
            if (!await _repo.ReferenciaExisteAsync(r, ct)) return r;
        }
        throw new ConflictException("referencia", "Não foi possível criar a encomenda. Tenta outra vez.");
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    // ---- Webhook -------------------------------------------------------------------------------------

    public async Task ConfirmarPagamentoAsync(EncomendaLoja e, string? paymentIntentId, CancellationToken ct = default)
    {
        if (e.Estado is not (EncomendaLojaEstado.AguardaPagamento or EncomendaLojaEstado.Expirada or EncomendaLojaEstado.Cancelada))
            return; // já tratada (o Stripe repete eventos)
        if (e.PagaEm is not null) return;

        e.PagaEm = DateTime.UtcNow;
        e.StripePaymentIntentId = paymentIntentId ?? e.StripePaymentIntentId;
        if (e.Estado != EncomendaLojaEstado.AguardaPagamento)
            e.Problema = "Pagamento recebido depois de a encomenda ter expirado/sido cancelada — confirma o stock ou reembolsa.";
        e.Estado = EncomendaLojaEstado.Paga;
        e.CanceladaEm = null;
        // 18/12: reivindica o pagamento ANTES de criar a venda — se o callback, o polling do site e o job confirmarem ao
        // mesmo tempo, só o primeiro a gravar segue; os outros recebem conflito e saem (sem 2.ª venda nem stock a dobrar).
        e.Versao = Guid.NewGuid();
        try { await _repo.SaveAsync(ct); }
        catch (ConflictException) { _log.LogInformation("Pagamento da encomenda {Ref} já confirmado por outro processo.", e.Referencia); return; }

        try
        {
            var linhas = await LinhasDaVendaAsync(e, ct);
            // 14/12: o desconto do código reparte-se pelas linhas de produto da venda (o artigo pode sair de mais de um lote).
            if (e.DescontoCents > 0)
            {
                var partes = CodigoDescontoService.Repartir(linhas.Select(l => (long)l.PrecoUnitarioCents * l.Quantidade).ToList(), e.DescontoCents);
                linhas = linhas.Select((l, i) => l with { DescontoCents = (int)partes[i] }).ToList();
            }
            linhas.Add(new VendaLinhaWriteRequest(null, null, $"Portes de envio ({Transportadora})", 1, (int)PortesCents));
            var notas = $"Encomenda online {e.Referencia} — {e.Nome}, {e.Telefone}, {e.Email}"
                        + (e.Nif is null ? "" : $", NIF {e.Nif}")
                        + $". Enviar para: {e.Morada}, {e.CodigoPostal} {e.Localidade}." + (e.Notas is null ? "" : $" Nota: {e.Notas}");
            var venda = await _vendas.CreateAsync(new VendaWriteRequest(VendaTipo.Produto, await ClienteDaEncomendaAsync(e, ct), null, null,
                notas.Length > 1000 ? notas[..1000] : notas, linhas, VendaEstado.Pronta, MetodoVenda(e)), ct);
            e.VendaId = venda.Id;
        }
        catch (DomainException ex)
        {
            // Pago mas sem stock (vendido ao balcão entretanto, artigo apagado…) — fica registado para o dono resolver.
            e.Problema = $"Pago, mas a venda não foi criada: {ex.Message}";
            _log.LogWarning("Encomenda {Ref} paga sem venda: {Erro}", e.Referencia, ex.Message);
        }
        await _repo.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(EncomendaLoja), e.Id, new { e.Referencia, estado = "Paga", e.VendaId, e.Problema }, e.TenantId, null, ct);

        await EmailDono(e, $"✅ Encomenda {e.Referencia} PAGA — {e.TotalCents / 100m:0.00} € ({e.Nome})",
            $"A encomenda {e.Referencia} foi paga ({e.MetodoPagamento ?? "online"}). Prepara o envio por CTT."
            + (e.Problema is null ? "" : $"\n\n⚠ {e.Problema}"), ct);
        await Avisar(e, $"🛒 Encomenda online {e.Referencia} paga", $"{e.Nome} · {e.TotalCents / 100m:0.00} € · {e.Linhas.Sum(l => l.Quantidade)} artigo(s)"
            + (e.Problema is null ? "" : " · ⚠ ver problema"), ct);
        await EmailCliente(e, EmailsEncomendaLoja.Confirmada(e, LinkSeguimento(e)), ct);
    }

    /// <summary>
    /// 22/12: as linhas da venda, artigo a artigo (lotes FIFO). Na fatura vai o nome do produto como está na loja — é o
    /// que o cliente comprou, em português (antes ia o nome do fornecedor do artigo, ex.: «Batería … y 2»). Só quando
    /// vários produtos da loja apontam para o mesmo artigo com nomes diferentes fica o nome do artigo.
    /// </summary>
    private async Task<List<VendaLinhaWriteRequest>> LinhasDaVendaAsync(EncomendaLoja e, CancellationToken ct)
    {
        var linhas = new List<VendaLinhaWriteRequest>();
        // Artigos diferentes nunca partilham lotes — um pedido por artigo não tira a mesma unidade duas vezes.
        foreach (var g in e.Linhas.Where(l => l.ArtigoId is not null).GroupBy(l => l.ArtigoId!.Value))
        {
            var doArtigo = await _artigos.LinhasVendaAsync(
                g.Select(l => new BalcaoLinhaRequest(g.Key, l.Quantidade, (int)l.PrecoUnitarioCents)).ToList(), ct);
            var titulos = g.Select(l => l.Titulo.Trim()).Where(t => t.Length > 0).Distinct().ToList();
            linhas.AddRange(titulos.Count == 1 ? doArtigo.Select(l => l with { Descricao = titulos[0] }) : doArtigo);
        }
        return linhas;
    }

    /// <summary>
    /// 22/12: o cliente da encomenda passa a cliente do Mender (a venda deixa de aparecer como «Consumidor final»).
    /// Com NIF: o cliente com esse NIF ou um novo (nunca outro cliente só pelo email — teria outro NIF). Sem NIF: o do
    /// mesmo email ou um novo. Falhar aqui não pode impedir a venda de um pagamento já recebido.
    /// </summary>
    internal async Task<Guid?> ClienteDaEncomendaAsync(EncomendaLoja e, CancellationToken ct)
    {
        if (_clientes is null) return null;
        try
        {
            var nif = e.Nif is null ? null : NifValidator.Normalize(e.Nif);
            if (nif is not null && !NifValidator.IsValid(nif)) nif = null;
            var email = e.Email.Trim();
            var c = nif is not null ? await _clientes.FindByNifAsync(nif, ct) : await _clientes.FindByEmailAsync(email, ct);
            if (c is null)
            {
                c = new Cliente { Nome = e.Nome.Trim(), Email = email, Telefone = SemEspacos(e.Telefone), Nif = nif };
                if (nif is not null)
                {
                    var nomeFiscal = (e.FaturacaoNome ?? e.Nome).Trim();
                    c.NomeFaturacao = string.Equals(nomeFiscal, c.Nome, StringComparison.OrdinalIgnoreCase) ? null : nomeFiscal;
                    c.Morada = e.FaturacaoMorada ?? e.Morada;
                    c.CodigoPostal = e.FaturacaoCodigoPostal ?? e.CodigoPostal;
                    c.Localidade = e.FaturacaoLocalidade ?? e.Localidade;
                }
                await _clientes.AddAsync(c, ct);
            }
            else
            {
                c.Email ??= email;
                c.Telefone ??= SemEspacos(e.Telefone);
            }
            await _clientes.SaveAsync(ct);
            return c.Id;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Encomenda {Ref}: não foi possível ligar o cliente — a venda fica sem cliente.", e.Referencia);
            return null;
        }
    }

    private static string? SemEspacos(string? s) => string.IsNullOrWhiteSpace(s) ? null : new string(s.Where(ch => !char.IsWhiteSpace(ch)).ToArray());

    public async Task RegistarValorDiferenteAsync(EncomendaLoja e, string? valorRecebido, CancellationToken ct = default)
    {
        var txt = (valorRecebido ?? "?").Trim();
        if (txt.Length > 20) txt = txt[..20];
        var problema = $"Pagamento de {txt} € recebido, mas o total é {e.TotalCents / 100m:0.00} € — confirma no ifthenpay antes de enviar.";
        if (e.Problema == problema) return; // o ifthenpay repete o callback
        e.Problema = problema;
        await _repo.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(EncomendaLoja), e.Id, new { e.Referencia, operation = "valor_diferente", valorRecebido = txt }, e.TenantId, null, ct);
        await EmailDono(e, $"⚠ Encomenda {e.Referencia}: pagamento com valor diferente ({txt} €)", problema, ct);
        await Avisar(e, $"⚠ Encomenda {e.Referencia}: valor pago diferente", problema, ct);
    }

    public async Task ExpirarAsync(EncomendaLoja e, CancellationToken ct = default)
    {
        if (e.Estado != EncomendaLojaEstado.AguardaPagamento) return;
        e.Estado = EncomendaLojaEstado.Expirada;
        await _repo.SaveAsync(ct);
    }

    // ---- Seguimento público ----------------------------------------------------------------------------

    public async Task<EncomendaPublicaDto> EstadoPublicoAsync(string referencia, string token, CancellationToken ct = default)
    {
        var e = string.IsNullOrWhiteSpace(referencia) || string.IsNullOrWhiteSpace(token) ? null
            : await _repo.FindByReferenciaAsync(referencia.Trim().ToUpperInvariant(), ct);
        if (e is null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(e.TokenHash), Encoding.ASCII.GetBytes(Hash(token.Trim()))))
            throw new NotFoundException("EncomendaLoja", referencia);
        var estadoPagamento = await VerificarAsync(e, ct);
        return new EncomendaPublicaDto(e.Referencia, e.Estado, EstadoTexto(e.Estado), e.CreatedAt, PrimeiroNome(e.Nome),
            e.Linhas.Select(l => new EncomendaPublicaLinhaDto(l.Titulo, l.Slug, l.Quantidade, l.PrecoUnitarioCents / 100m)).ToList(),
            e.SubtotalCents / 100m, e.PortesCents / 100m, e.TotalCents / 100m, e.Transportadora, e.NumeroSeguimento,
            e.PagaEm, e.EnviadaEm, e.EntregueEm, e.Email,
            e.Estado == EncomendaLojaEstado.AguardaPagamento ? PagamentoNoSiteIfthenpay.Dto(e) : null, estadoPagamento,
            e.DescontoCents / 100m, e.CodigoDesconto, e.EmPreparacaoEm, e.CanceladaEm);
    }

    /// <summary>Pagamento no site ainda pendente → pergunta ao ifthenpay e confirma se já entrou. Devolve «pendente»,
    /// «recusado», «expirado» (ou null quando não há nada a verificar).</summary>
    private async Task<string?> VerificarAsync(EncomendaLoja e, CancellationToken ct)
    {
        if (_noSite is null || e.Estado != EncomendaLojaEstado.AguardaPagamento || e.MetodoPagamento is not ("mb" or "mbway")) return null;
        var estado = await _noSite.EstadoAsync(e, ct);
        switch (estado)
        {
            case EstadoPagamentoNoSite.Pago:
                await ConfirmarPagamentoAsync(e, $"ifthenpay {e.MetodoPagamento}", ct);
                return null;
            case EstadoPagamentoNoSite.Expirado when e.MetodoPagamento == "mb":
                await ExpirarAsync(e, ct);
                return "expirado";
            default:
                return estado.ToString().ToLowerInvariant();
        }
    }

    public async Task<IReadOnlyList<string>> MetodosPagamentoAsync(CancellationToken ct = default)
    {
        var l = new List<string>();
        if (_noSite is not null) l.AddRange((await _noSite.MetodosAsync(ct)).OrderBy(m => m == "mbway" ? 0 : 1));
        if (await _stripe.ConfiguradoAsync(ct)) l.Add("link");
        return l;
    }

    /// <summary>
    /// 18/12: uma referência Multibanco por pagar ~20 h depois recebe UM lembrete (antes de expirar). Muitas compras
    /// ficam esquecidas — o lembrete com a referência à mão recupera parte delas. Idempotente (LembretePagamentoEm).
    /// </summary>
    private async Task LembrarPagamentoAsync(EncomendaLoja e, CancellationToken ct)
    {
        var agora = DateTime.UtcNow;
        if (e.Estado != EncomendaLojaEstado.AguardaPagamento || e.MetodoPagamento != "mb" || e.LembretePagamentoEm is not null) return;
        if (e.MbReferencia is null || e.MbValidade is not { } validade || agora - e.CreatedAt < TimeSpan.FromHours(20) || agora > validade) return;
        e.LembretePagamentoEm = agora;
        await _repo.SaveAsync(ct);
        await EmailCliente(e, EmailsEncomendaLoja.LembretePagamento(e, e.MbEntidade ?? "", e.MbReferencia, e.TotalCents / 100m, validade, LinkSeguimento(e)), ct);
    }

    public async Task<int> VerificarPagamentosPendentesAsync(CancellationToken ct = default)
    {
        if (_noSite is null) return 0;
        var limite = DateTime.UtcNow.AddDays(-(PagamentoNoSiteIfthenpay.DiasMultibanco + 2));
        var n = 0;
        var pendentes = (await _repo.ListAsync(ct)).Where(x => x.Estado == EncomendaLojaEstado.AguardaPagamento
            && x.MetodoPagamento is "mb" or "mbway" && x.CreatedAt > limite).Select(x => x.Id).ToList();
        foreach (var id in pendentes)
        {
            if (await _repo.FindAsync(id, ct) is not { } e) continue;
            await VerificarAsync(e, ct);
            if (e.Estado == EncomendaLojaEstado.Paga) { n++; continue; }
            await LembrarPagamentoAsync(e, ct);
        }
        // 18/12: pagamentos por link (cartão/Apple/Google Pay) abandonados — o link do ifthenpay expira em 3 dias; a encomenda
        // deixava de aparecer como pendente só à mão. Expira-se (o stock e o código de desconto ficam livres).
        var linkLimite = DateTime.UtcNow.AddDays(-3);
        foreach (var id in (await _repo.ListAsync(ct)).Where(x => x.Estado == EncomendaLojaEstado.AguardaPagamento
            && x.MetodoPagamento is not ("mb" or "mbway") && x.CreatedAt < linkLimite).Select(x => x.Id).ToList())
            if (await _repo.FindAsync(id, ct) is { } velha) await ExpirarAsync(velha, ct);
        return n;
    }

    public static string EstadoTexto(EncomendaLojaEstado e) => e switch
    {
        EncomendaLojaEstado.AguardaPagamento => "A aguardar pagamento",
        EncomendaLojaEstado.Paga => "Paga — a preparar",
        EncomendaLojaEstado.EmPreparacao => "Em preparação",
        EncomendaLojaEstado.Enviada => "Enviada",
        EncomendaLojaEstado.Entregue => "Entregue",
        EncomendaLojaEstado.Cancelada => "Cancelada",
        _ => "Pagamento não concluído",
    };

    // ---- Dono ----------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<EncomendaLojaDto>> ListAsync(CancellationToken ct = default)
    {
        var lista = await _repo.ListAsync(ct);
        var r = new List<EncomendaLojaDto>(lista.Count);
        foreach (var e in lista) r.Add(ToDto(e, await FaturaAsync(e, ct)));
        return r;
    }

    public async Task<EncomendaLojaDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var e = await Load(id, ct);
        return ToDto(e, await FaturaAsync(e, ct));
    }

    /// <summary>Nº da fatura da venda — só nas encomendas pagas que ainda interessam (poucas; a venda é lida uma a uma).</summary>
    private async Task<string?> FaturaAsync(EncomendaLoja e, CancellationToken ct)
    {
        if (e.VendaId is not { } v || e.PagaEm is null) return null;
        try { return (await _vendas.GetAsync(v, ct)).InvoiceNumber; }
        catch (NotFoundException) { return null; }
    }

    public async Task<EncomendaLojaDto> MudarEstadoAsync(Guid id, MudarEstadoEncomendaRequest req, CancellationToken ct = default)
    {
        var e = await Load(id, ct);
        var de = e.Estado;
        var para = req.Estado;
        var seguimentoAntes = e.NumeroSeguimento;
        if (de == para && para != EncomendaLojaEstado.Enviada) return await GetAsync(id, ct);

        var permitido = (de, para) switch
        {
            (EncomendaLojaEstado.Paga, EncomendaLojaEstado.EmPreparacao) => true,
            (EncomendaLojaEstado.Paga or EncomendaLojaEstado.EmPreparacao or EncomendaLojaEstado.Enviada, EncomendaLojaEstado.Enviada) => true,
            (EncomendaLojaEstado.Enviada, EncomendaLojaEstado.Entregue) => true,
            (EncomendaLojaEstado.AguardaPagamento or EncomendaLojaEstado.Paga or EncomendaLojaEstado.EmPreparacao or EncomendaLojaEstado.Expirada,
                EncomendaLojaEstado.Cancelada) => true,
            _ => false,
        };
        if (!permitido)
            throw new ConflictException("transicao_invalida", $"Não se passa de «{EstadoTexto(de)}» para «{EstadoTexto(para)}».");

        switch (para)
        {
            case EncomendaLojaEstado.EmPreparacao:
                e.EmPreparacaoEm ??= DateTime.UtcNow;
                break;
            case EncomendaLojaEstado.Enviada:
                var nr = req.NumeroSeguimento?.Trim();
                if (nr is { Length: > 80 }) throw new ValidationException("seguimento_longo", "Nº de seguimento até 80 caracteres.");
                e.NumeroSeguimento = string.IsNullOrEmpty(nr) ? e.NumeroSeguimento : nr;
                e.EnviadaEm ??= DateTime.UtcNow;
                break;
            case EncomendaLojaEstado.Entregue:
                e.EntregueEm = DateTime.UtcNow;
                // Ao emitir a fatura a venda já passou a Entregue — não se repete.
                if (e.VendaId is { } v && (await _vendas.GetAsync(v, ct)).Estado != VendaEstado.Entregue)
                    await _vendas.MudarEstadoAsync(v, new MudarEstadoVendaRequest(VendaEstado.Entregue, MetodoVenda(e)), ct);
                break;
            case EncomendaLojaEstado.Cancelada:
                e.CanceladaEm = DateTime.UtcNow;
                // Devolve o stock. O reembolso do pagamento faz-se no painel do Stripe.
                if (e.VendaId is { } vc) await _vendas.MudarEstadoAsync(vc, new MudarEstadoVendaRequest(VendaEstado.Cancelada), ct);
                break;
        }
        e.Estado = para;
        await _repo.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(EncomendaLoja), e.Id, new { e.Referencia, de, para, e.NumeroSeguimento }, e.TenantId, null, ct);

        // 17/12 (Bruno, como a Dional: «Preparação em curso»): email quando começa a preparação.
        if (para == EncomendaLojaEstado.EmPreparacao && de != EncomendaLojaEstado.EmPreparacao)
            await EmailCliente(e, EmailsEncomendaLoja.EmPreparacao(e, LinkSeguimento(e)), ct);
        // 22/12: o código CTT posto (ou corrigido) depois de marcar enviada também chega ao cliente.
        if (para == EncomendaLojaEstado.Enviada && (de != EncomendaLojaEstado.Enviada
                || (e.NumeroSeguimento is not null && e.NumeroSeguimento != seguimentoAntes)))
            await EmailCliente(e, EmailsEncomendaLoja.Enviada(e, LinkSeguimento(e)), ct);
        if (para == EncomendaLojaEstado.Entregue)
            await EmailCliente(e, EmailsEncomendaLoja.Entregue(e, LinkSeguimento(e)), ct);
        return await GetAsync(id, ct);
    }

    // ---- Fatura (14/12) --------------------------------------------------------------------------------

    public async Task<EncomendaLojaDto> EmitirFaturaAsync(Guid id, CancellationToken ct = default)
    {
        if (_moloni is null || !await _moloni.ConfiguradoAsync(ct))
            throw new ValidationException("moloni_inativo", "A ligação ao Moloni ON não está configurada (Definições → Moloni ON).");
        var e = await Load(id, ct);
        if (e.PagaEm is null || e.VendaId is not { } vendaId)
            throw new ValidationException("encomenda_sem_venda", e.PagaEm is null ? "A encomenda ainda não está paga." : "A encomenda não tem venda (ver o problema indicado).");
        if (e.Estado == EncomendaLojaEstado.Cancelada) throw new ValidationException("encomenda_cancelada", "A encomenda está cancelada.");
        var venda = await _vendas.GetAsync(vendaId, ct);
        if (venda.InvoiceNumber is not null) throw new ConflictException("ja_tem_fatura", $"Esta encomenda já tem a fatura {venda.InvoiceNumber}.");

        // Pago no site = entregue ao cliente para efeitos da fatura-recibo (o Moloni só fatura vendas entregues).
        if (venda.Estado != VendaEstado.Entregue)
            await _vendas.MudarEstadoAsync(vendaId, new MudarEstadoVendaRequest(VendaEstado.Entregue, MetodoVenda(e)), ct);
        await _moloni.EmitirAsync(vendaId, PedidoFatura(e), ct);
        await _audit.LogAsync(AuditAction.Update, nameof(EncomendaLoja), e.Id, new { e.Referencia, operation = "fatura_emitida" }, e.TenantId, null, ct);
        return await GetAsync(id, ct);
    }

    public async Task<MoloniPreviaDto> PreVisualizarFaturaAsync(Guid id, CancellationToken ct = default)
    {
        if (_moloni is null) throw new ValidationException("moloni_inativo", "A ligação ao Moloni ON não está configurada.");
        var e = await Load(id, ct);
        if (e.VendaId is not { } vendaId)
            throw new ValidationException("encomenda_sem_venda", e.PagaEm is null ? "A encomenda ainda não está paga." : "A encomenda não tem venda (ver o problema indicado).");
        return await _moloni.PreVisualizarAsync(vendaId, PedidoFatura(e), ct);
    }

    /// <summary>O pedido de fatura de uma encomenda — o mesmo na pré-visualização e na emissão.</summary>
    private static MoloniEmitirRequest PedidoFatura(EncomendaLoja e)
    {
        var comNif = e.Nif is { } nif ? new MoloniDadosFiscais(nif, e.FaturacaoNome ?? e.Nome,
            e.FaturacaoMorada ?? e.Morada, e.FaturacaoCodigoPostal ?? e.CodigoPostal, e.FaturacaoLocalidade ?? e.Localidade) : null;
        return new MoloniEmitirRequest(MoloniDocumento.FaturaRecibo, PaymentMethod: MetodoVenda(e),
            Notas: $"Encomenda online {e.Referencia} (lopestech.pt/loja)", SemNif: comNif is null, ComNif: comNif);
    }

    public async Task<EncomendaLojaDto> EnviarFaturaAsync(Guid id, CancellationToken ct = default)
    {
        if (_moloni is null) throw new ValidationException("moloni_inativo", "A ligação ao Moloni ON não está configurada.");
        if (!_email.IsConfigured) throw new ValidationException("email_inativo", "O envio de emails não está configurado no servidor.");
        var e = await Load(id, ct);
        if (e.VendaId is not { } vendaId) throw new ValidationException("encomenda_sem_venda", "A encomenda não tem venda.");
        var numero = (await _vendas.GetAsync(vendaId, ct)).InvoiceNumber
            ?? throw new ValidationException("sem_fatura", "Emite a fatura primeiro.");
        var (pdf, nome) = await _moloni.PdfAsync(vendaId, "fatura", ct);
        var m = EmailsEncomendaLoja.Fatura(e, numero, LinkSeguimento(e));
        // Aqui o erro sobe: o dono carregou no botão e tem de saber se o email não saiu.
        await _email.SendAsync(new EmailMessage(e.Email, m.Assunto, m.Html, m.Texto, [new EmailAnexo(nome, pdf)],
            EmailsEncomendaLoja.ResponderPara, EmailsEncomendaLoja.Remetente), ct);
        await CopiaAoDono(e, m, [new EmailAnexo(nome, pdf)], ct);
        e.FaturaEnviadaEm = DateTime.UtcNow;
        await _repo.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(EncomendaLoja), e.Id, new { e.Referencia, operation = "fatura_enviada", numero, para = e.Email }, e.TenantId, null, ct);
        return await GetAsync(id, ct);
    }

    public async Task<ValidarCodigoResultado> ValidarCodigoAsync(ValidarCodigoRequest req, CancellationToken ct = default)
    {
        if (_descontos is null) throw new ValidationException("codigo_desconto_invalido", "Este código de desconto não é válido.");
        var pedidas = (req.Linhas ?? Array.Empty<CheckoutLinhaRequest>())
            .Where(l => l is not null && !string.IsNullOrWhiteSpace(l.Slug) && l.Quantidade is >= 1 and <= MaxQuantidade)
            .GroupBy(l => l.Slug.Trim()).Select(g => (Slug: g.Key, Quantidade: g.Sum(l => l.Quantidade))).Take(MaxLinhas).ToList();
        if (pedidas.Count == 0) throw new ValidationException("carrinho_vazio", "O carrinho está vazio.");
        var produtos = (await _loja.ProdutosParaVendaAsync(pedidas.Select(p => p.Slug).ToList(), ct)).ToDictionary(p => p.Slug);
        var totais = pedidas.Where(p => produtos.ContainsKey(p.Slug)).Select(p => produtos[p.Slug].PrecoCents * p.Quantidade).ToList();
        if (totais.Count == 0) throw new ValidationException("produto_indisponivel", "Os produtos do carrinho já não estão à venda. Atualiza a página.");
        var d = await _descontos.AplicarAsync(req.Codigo, totais, ct);
        return new ValidarCodigoResultado(d.Codigo.Codigo, CodigoDescontoService.Descricao(d.Codigo), d.DescontoCents / 100m, totais.Sum() / 100m);
    }

    public async Task<EmailsTesteResultado> EmailsTesteAsync(EmailsTesteRequest req, CancellationToken ct = default)
    {
        if (!_email.IsConfigured) throw new ValidationException("email_inativo", "O envio de emails não está configurado no servidor.");
        var para = (req.Para ?? "").Trim().ToLowerInvariant();
        if (para.Length == 0 && _tenants is not null && _tenant.TenantId is { } t)
            para = (await _tenants.FindByIdAsync(t, ct))?.Email?.Trim().ToLowerInvariant() ?? "";
        if (para.Length > 160 || !EmailRx.IsMatch(para)) throw new ValidationException("email_invalido", "Escreve um email válido para receber os testes.");

        var e = EmailsEncomendaLoja.Exemplo();
        // 17/12: abre uma encomenda de EXEMPLO na página de seguimento (o site mostra-a sem ir ao servidor).
        var link = $"{_opt.SiteBase.TrimEnd('/')}/loja/encomenda?ref={e.Referencia}&t=exemplo";
        var emails = new List<EmailEncomenda>
        {
            EmailsEncomendaLoja.ReferenciaMultibanco(e, "12537", "544 241 017", e.TotalCents / 100m, DateTime.Today.AddDays(3), link),
            EmailsEncomendaLoja.LembretePagamento(e, "12537", "544 241 017", e.TotalCents / 100m, DateTime.Today.AddDays(2), link),
            EmailsEncomendaLoja.Confirmada(e, link),
            EmailsEncomendaLoja.Fatura(e, "FR REPARACAO/123", link),
        };
        e.Estado = EncomendaLojaEstado.Enviada;
        emails.Add(EmailsEncomendaLoja.EmPreparacao(e, link));
        emails.Add(EmailsEncomendaLoja.Enviada(e, link));
        e.Estado = EncomendaLojaEstado.Entregue;
        emails.Add(EmailsEncomendaLoja.Entregue(e, link));
        var n = 0;
        foreach (var m in emails)
        {
            await _email.SendAsync(new EmailMessage(para, $"[TESTE {++n}/{emails.Count}] {m.Assunto}", m.Html, m.Texto,
                null, EmailsEncomendaLoja.ResponderPara, EmailsEncomendaLoja.Remetente), ct);
        }
        return new EmailsTesteResultado(para, n);
    }

    // ---- Auxiliares ----------------------------------------------------------------------------------

    private async Task<EncomendaLoja> Load(Guid id, CancellationToken ct)
        => await _repo.FindAsync(id, ct) ?? throw new NotFoundException("EncomendaLoja", id);

    private static string PrimeiroNome(string nome) => nome.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? nome;

    private async Task Avisar(EncomendaLoja e, string titulo, string corpo, CancellationToken ct)
    {
        try { await _push.EnqueueAsync(new StaffPushJob(e.TenantId, titulo, corpo, "/loja/encomendas", $"encomenda-{e.Id:N}"), ct); }
        catch (Exception ex) { _log.LogWarning(ex, "Aviso da encomenda {Ref} não enviado", e.Referencia); }
    }

    /// <summary>
    /// 23/11 (Bruno: «tenho de ver e-mails quando recebo encomendas»): push + email ao dono logo que a encomenda é
    /// criada (ainda à espera do pagamento) — assim vê também as que ficam a meio. O pagamento confirmado avisa outra vez.
    /// </summary>
    private async Task AvisarNovaEncomenda(EncomendaLoja e, string metodo, CancellationToken ct)
    {
        await Avisar(e, $"🛒 Nova encomenda {e.Referencia} — à espera de pagamento", $"{e.Nome} · {e.TotalCents / 100m:0.00} € · {metodo}", ct);
        await EmailDono(e, $"🛒 Nova encomenda {e.Referencia} — {e.TotalCents / 100m:0.00} € ({e.Nome}) · à espera de pagamento",
            $"Entrou uma encomenda na loja online. Pagamento escolhido: {metodo}. Ainda NÃO está paga — recebes outro email quando o pagamento entrar.", ct);
    }

    /// <summary>Email ao dono (email da empresa em Definições) com o resumo da encomenda — nunca falha a operação.</summary>
    private async Task EmailDono(EncomendaLoja e, string assunto, string intro, CancellationToken ct)
    {
        if (!_email.IsConfigured || _tenants is null) return;
        try
        {
            var dono = (await _tenants.FindByIdAsync(e.TenantId, ct))?.Email;
            if (string.IsNullOrWhiteSpace(dono)) return;
            var linhas = string.Join("\n", e.Linhas.Select(l => $"  • {l.Quantidade}× {l.Titulo} — {l.PrecoUnitarioCents * l.Quantidade / 100m:0.00} €"));
            var texto = $"{intro}\n\nEncomenda {e.Referencia}\n{linhas}\n  • Envio {Transportadora} — {e.PortesCents / 100m:0.00} €\n"
                + $"Total: {e.TotalCents / 100m:0.00} €\n\nCliente: {e.Nome}\nTelemóvel: {e.Telefone}\nEmail: {e.Email}"
                + (e.Nif is null ? "" : $"\nNIF: {e.Nif}")
                + $"\nMorada: {e.Morada}, {e.CodigoPostal} {e.Localidade}"
                + (e.FaturacaoMorada is null ? "" : $"\nFaturação: {e.FaturacaoNome ?? e.Nome}, {e.FaturacaoMorada}, {e.FaturacaoCodigoPostal} {e.FaturacaoLocalidade}")
                + (e.Notas is null ? "" : $"\nNota: {e.Notas}")
                + "\n\nVer no Mender: https://app.lopestech.pt/loja/encomendas";
            var html = "<pre style=\"font-family:system-ui,sans-serif;font-size:14px;white-space:pre-wrap\">"
                + System.Net.WebUtility.HtmlEncode(texto) + "</pre>";
            await _email.SendAsync(new EmailMessage(dono, assunto, html, texto), ct);
        }
        catch (Exception ex) { _log.LogWarning(ex, "Email ao dono da encomenda {Ref} não enviado", e.Referencia); }
    }

    /// <summary>Email ao cliente — nunca falha a operação (o seguimento continua disponível no link).</summary>
    private async Task EmailCliente(EncomendaLoja e, EmailEncomenda m, CancellationToken ct)
    {
        if (!_email.IsConfigured) return;
        try
        {
            await _email.SendAsync(new EmailMessage(e.Email, m.Assunto, m.Html, m.Texto, null,
                EmailsEncomendaLoja.ResponderPara, EmailsEncomendaLoja.Remetente), ct);
        }
        catch (Exception ex) { _log.LogWarning(ex, "Email da encomenda {Ref} não enviado", e.Referencia); }
        await CopiaAoDono(e, m, null, ct);
    }

    /// <summary>
    /// 17/12 (Bruno: «quero receber como se fosse no lugar deles»): cada email que o cliente recebe vai também, igual
    /// (mesmo link de seguimento e mesmo anexo), para o email da empresa — com «[Cópia do cliente]» no assunto.
    /// Nunca falha a operação.
    /// </summary>
    private async Task CopiaAoDono(EncomendaLoja e, EmailEncomenda m, IReadOnlyList<EmailAnexo>? anexos, CancellationToken ct)
    {
        try
        {
            var dono = _tenants is null ? null : (await _tenants.FindByIdAsync(e.TenantId, ct))?.Email;
            if (string.IsNullOrWhiteSpace(dono) || string.Equals(dono, e.Email, StringComparison.OrdinalIgnoreCase)) return;
            await _email.SendAsync(new EmailMessage(dono, $"[Cópia do cliente] {m.Assunto}", m.Html, m.Texto, anexos,
                null, EmailsEncomendaLoja.Remetente), ct);
        }
        catch (Exception ex) { _log.LogWarning(ex, "Cópia ao dono do email da encomenda {Ref} não enviada", e.Referencia); }
    }

    /// <summary>Link privado de seguimento (precisa do token, guardado cifrado desde 14/12). Encomendas antigas → a loja.</summary>
    private string LinkSeguimento(EncomendaLoja e)
    {
        var site = _opt.SiteBase.TrimEnd('/');
        if (e.TokenCifrado is null || _secrets is null) return $"{site}/loja";
        try { return $"{site}/loja/encomenda?ref={e.Referencia}&t={_secrets.Unprotect(e.TokenCifrado)}"; }
        catch (Exception ex) { _log.LogWarning(ex, "Token da encomenda {Ref} ilegível", e.Referencia); return $"{site}/loja"; }
    }

    /// <summary>Forma de pagamento da venda / fatura-recibo pelo método usado no site.</summary>
    private static PaymentMethod MetodoVenda(EncomendaLoja e) => e.MetodoPagamento switch
    {
        "mbway" => PaymentMethod.MBWay,
        "mb" => PaymentMethod.Multibanco,
        _ => PaymentMethod.Cartao,
    };

    private static EncomendaLojaDto ToDto(EncomendaLoja e, string? fatura = null) => new(
        e.Id, e.Numero, e.Referencia, e.Estado, e.CreatedAt, e.Nome, e.Email, e.Telefone, e.Nif, e.Morada, e.CodigoPostal, e.Localidade, e.Notas,
        e.Transportadora, e.SubtotalCents / 100m, e.PortesCents / 100m, e.TotalCents / 100m,
        e.PagaEm, e.EnviadaEm, e.EntregueEm, e.CanceladaEm, e.NumeroSeguimento, e.VendaId, e.Problema,
        e.Linhas.Select(l => new EncomendaLojaLinhaDto(l.ProdutoLojaId, l.ArtigoId, l.Slug, l.Titulo, l.Quantidade, l.PrecoUnitarioCents / 100m)).ToList(),
        e.DescontoCents / 100m, e.CodigoDesconto, e.MetodoPagamento, fatura, e.FaturaEnviadaEm,
        e.FaturacaoNome, e.FaturacaoMorada, e.FaturacaoCodigoPostal, e.FaturacaoLocalidade);
}
