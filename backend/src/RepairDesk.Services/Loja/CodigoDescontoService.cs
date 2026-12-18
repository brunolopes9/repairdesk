using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using RepairDesk.Core.Abstractions;
using RepairDesk.Core.Entities;
using RepairDesk.Core.Enums;
using RepairDesk.Core.Exceptions;
using RepairDesk.Services.Rotina;

namespace RepairDesk.Services.Loja;

public sealed record CodigoDescontoDto(
    Guid Id, string Codigo, bool Percentagem, decimal Valor, int? UtilizacoesMax, int Utilizacoes,
    DateOnly? ValidoAte, decimal? Minimo, bool Ativo, string? Nota, DateTime CriadoEm, string Descricao, string Estado);

/// <param name="Codigo">Vazio = gera um código aleatório (ex.: «LT-8K3Q»).</param>
/// <param name="Valor">Euros (ex.: 8) ou percentagem (ex.: 10).</param>
public sealed record CodigoDescontoWriteRequest(
    string? Codigo, bool Percentagem, decimal Valor, int? UtilizacoesMax, DateOnly? ValidoAte, decimal? Minimo, string? Nota);

public sealed record AtivarCodigoRequest(bool Ativo);

/// <summary>Público: o carrinho pergunta quanto vale o código para os produtos que tem.</summary>
public sealed record ValidarCodigoRequest(string Codigo, IReadOnlyList<CheckoutLinhaRequest> Linhas);
public sealed record ValidarCodigoResultado(string Codigo, string Descricao, decimal Desconto, decimal Subtotal);

/// <summary>Resultado do cálculo: desconto total e a parte de cada linha (pela ordem das linhas recebidas).</summary>
public sealed record DescontoAplicado(CodigoDesconto Codigo, long DescontoCents, IReadOnlyList<long> PorLinha);

public interface ICodigoDescontoService
{
    Task<IReadOnlyList<CodigoDescontoDto>> ListAsync(CancellationToken ct = default);
    Task<CodigoDescontoDto> CriarAsync(CodigoDescontoWriteRequest req, CancellationToken ct = default);
    Task<CodigoDescontoDto> AtivarAsync(Guid id, bool ativo, CancellationToken ct = default);
    /// <summary>Só se nunca foi usado; senão desativa-se (o histórico das encomendas fica).</summary>
    Task ApagarAsync(Guid id, CancellationToken ct = default);
    /// <summary>
    /// Valida o código para estes totais de linha (cêntimos, já com quantidade) e reparte o desconto. Lança
    /// <see cref="ValidationException"/> com a mensagem para o cliente se não valer.
    /// </summary>
    Task<DescontoAplicado> AplicarAsync(string? codigo, IReadOnlyList<long> totaisLinha, CancellationToken ct = default, string? email = null);
}

/// <summary>
/// 14/12/2026 (Bruno): códigos de desconto feitos no Mender para dar a um cliente — valor (ex.: 8 €) ou
/// percentagem, uso único ou limitado, validade opcional. Só descontam nos produtos (portes ficam iguais).
/// </summary>
public sealed class CodigoDescontoService : ICodigoDescontoService
{
    public const int PercentagemMax = 90;
    private static readonly Regex CodigoRx = new("^[A-Z0-9-]{3,40}$", RegexOptions.Compiled);
    private const string Alfabeto = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private readonly ICodigoDescontoRepository _repo;
    private readonly ITenantContext _tenant;
    private readonly IAuditLogger _audit;

    public CodigoDescontoService(ICodigoDescontoRepository repo, ITenantContext tenant, IAuditLogger audit)
    {
        _repo = repo;
        _tenant = tenant;
        _audit = audit;
    }

    public static string Normalizar(string? codigo) => new string((codigo ?? "").Trim().ToUpperInvariant().Where(c => !char.IsWhiteSpace(c)).ToArray());

    public async Task<IReadOnlyList<CodigoDescontoDto>> ListAsync(CancellationToken ct = default)
    {
        var lista = await _repo.ListAsync(ct);
        var usos = await _repo.UsosAsync(lista.Select(c => c.Id).ToList(), ct);
        return lista.Select(c => ToDto(c, usos.GetValueOrDefault(c.Id))).ToList();
    }

    public async Task<CodigoDescontoDto> CriarAsync(CodigoDescontoWriteRequest req, CancellationToken ct = default)
    {
        var tenantId = _tenant.TenantId ?? throw new ForbiddenException("tenant_required", "Sem empresa no contexto.");
        var codigo = Normalizar(req.Codigo);
        if (codigo.Length == 0) codigo = await GerarAsync(ct);
        else if (!CodigoRx.IsMatch(codigo))
            throw new ValidationException("codigo_invalido", "O código só pode ter letras, números e hífen (3 a 40).");
        else if (await _repo.FindByCodigoAsync(codigo, ct) is not null)
            throw new ConflictException("codigo_repetido", $"Já existe o código {codigo}.");

        long valor;
        if (req.Percentagem)
        {
            if (req.Valor != decimal.Truncate(req.Valor) || req.Valor is < 1 or > PercentagemMax)
                throw new ValidationException("valor_invalido", $"Percentagem inteira entre 1 e {PercentagemMax} %.");
            valor = (long)req.Valor;
        }
        else
        {
            if (req.Valor is <= 0 or > 10000) throw new ValidationException("valor_invalido", "Desconto em euros maior que 0.");
            valor = (long)Math.Round(req.Valor * 100m, MidpointRounding.AwayFromZero);
        }
        if (req.UtilizacoesMax is < 1 or > 100000) throw new ValidationException("usos_invalidos", "Número de utilizações: 1 ou mais (vazio = sem limite).");
        if (req.Minimo is < 0) throw new ValidationException("minimo_invalido", "O valor mínimo não pode ser negativo.");
        var nota = string.IsNullOrWhiteSpace(req.Nota) ? null : req.Nota.Trim();
        if (nota is { Length: > 200 }) nota = nota[..200];

        var c = new CodigoDesconto
        {
            TenantId = tenantId, Codigo = codigo, Percentagem = req.Percentagem, Valor = valor,
            UtilizacoesMax = req.UtilizacoesMax, ValidoAte = req.ValidoAte,
            MinimoCents = req.Minimo is > 0 ? (long)Math.Round(req.Minimo.Value * 100m) : null, Nota = nota,
        };
        await _repo.AddAsync(c, ct);
        await _repo.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Create, nameof(CodigoDesconto), c.Id, new { c.Codigo, c.Percentagem, c.Valor, c.UtilizacoesMax }, tenantId, null, ct);
        return ToDto(c, 0);
    }

    public async Task<CodigoDescontoDto> AtivarAsync(Guid id, bool ativo, CancellationToken ct = default)
    {
        var c = await _repo.FindAsync(id, ct) ?? throw new NotFoundException("CodigoDesconto", id);
        c.Ativo = ativo;
        await _repo.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Update, nameof(CodigoDesconto), c.Id, new { c.Codigo, ativo }, c.TenantId, null, ct);
        var usos = await _repo.UsosAsync([c.Id], ct);
        return ToDto(c, usos.GetValueOrDefault(c.Id));
    }

    public async Task ApagarAsync(Guid id, CancellationToken ct = default)
    {
        var c = await _repo.FindAsync(id, ct) ?? throw new NotFoundException("CodigoDesconto", id);
        if ((await _repo.UsosAsync([c.Id], ct)).GetValueOrDefault(c.Id) > 0)
            throw new ConflictException("codigo_usado", "Este código já foi usado numa encomenda paga — desativa-o em vez de apagar.");
        _repo.Remove(c);
        await _repo.SaveAsync(ct);
        await _audit.LogAsync(AuditAction.Delete, nameof(CodigoDesconto), c.Id, new { c.Codigo }, c.TenantId, null, ct);
    }

    public async Task<DescontoAplicado> AplicarAsync(string? codigo, IReadOnlyList<long> totaisLinha, CancellationToken ct = default, string? email = null)
    {
        var texto = Normalizar(codigo);
        // Mensagem igual para «não existe» e «desativado»: não ajuda a adivinhar códigos.
        var c = texto.Length == 0 ? null : await _repo.FindByCodigoAsync(texto, ct);
        if (c is null || !c.Ativo) throw new ValidationException("codigo_desconto_invalido", "Este código de desconto não é válido.");
        if (c.ValidoAte is { } ate && Hoje() > ate)
            throw new ValidationException("codigo_desconto_expirado", "Este código de desconto já expirou.");
        // 18/12: as encomendas por pagar do próprio cliente não contam (pode ter gerado MB e querer pagar por MB WAY).
        if (c.UtilizacoesMax is { } max && (await _repo.UsosAsync([c.Id], ct, email)).GetValueOrDefault(c.Id) >= max)
            throw new ValidationException("codigo_desconto_usado", "Este código de desconto já foi utilizado.");
        var subtotal = totaisLinha.Sum();
        if (c.MinimoCents is { } min && subtotal < min)
            throw new ValidationException("codigo_desconto_minimo", $"Este código só vale em compras a partir de {min / 100m:0.00} €.");

        var desconto = c.Percentagem ? (long)Math.Round(subtotal * c.Valor / 100m, MidpointRounding.AwayFromZero) : c.Valor;
        desconto = Math.Clamp(desconto, 0, subtotal);
        if (desconto <= 0) throw new ValidationException("codigo_desconto_invalido", "Este código de desconto não é válido.");
        return new DescontoAplicado(c, desconto, Repartir(totaisLinha, desconto));
    }

    /// <summary>
    /// Reparte o desconto pelas linhas na proporção do valor de cada uma (arredonda para baixo; o resto vai para a
    /// linha maior). Nunca deixa uma linha negativa. Igual ao «Fazer desconto na fatura» da venda.
    /// </summary>
    public static IReadOnlyList<long> Repartir(IReadOnlyList<long> totais, long desconto)
    {
        var res = new long[totais.Count];
        var soma = totais.Sum();
        if (soma <= 0 || desconto <= 0) return res;
        desconto = Math.Min(desconto, soma);
        for (var i = 0; i < totais.Count; i++) res[i] = desconto * totais[i] / soma;
        var resto = desconto - res.Sum();
        foreach (var i in Enumerable.Range(0, totais.Count).OrderByDescending(i => totais[i]))
        {
            if (resto == 0) break;
            var cabe = Math.Min(resto, totais[i] - res[i]);
            res[i] += cabe;
            resto -= cabe;
        }
        return res;
    }

    public static string Descricao(CodigoDesconto c) => c.Percentagem ? $"{c.Valor} % de desconto"
        : (c.Valor / 100m).ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("pt-PT")) + " € de desconto";

    private static DateOnly Hoje() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, RotinaCalendario.Lisboa));

    private async Task<string> GerarAsync(CancellationToken ct)
    {
        for (var i = 0; i < 10; i++)
        {
            var sb = new StringBuilder("LT-");
            foreach (var b in RandomNumberGenerator.GetBytes(5)) sb.Append(Alfabeto[b % Alfabeto.Length]);
            var r = sb.ToString();
            if (await _repo.FindByCodigoAsync(r, ct) is null) return r;
        }
        throw new ConflictException("codigo", "Não foi possível gerar um código. Tenta outra vez.");
    }

    private static CodigoDescontoDto ToDto(CodigoDesconto c, int usos)
    {
        var estado = !c.Ativo ? "Desativado"
            : c.ValidoAte is { } ate && Hoje() > ate ? "Expirado"
            : c.UtilizacoesMax is { } max && usos >= max ? "Usado"
            : "Ativo";
        return new CodigoDescontoDto(c.Id, c.Codigo, c.Percentagem, c.Percentagem ? c.Valor : c.Valor / 100m, c.UtilizacoesMax, usos,
            c.ValidoAte, c.MinimoCents / 100m, c.Ativo, c.Nota, c.CreatedAt, Descricao(c), estado);
    }
}
