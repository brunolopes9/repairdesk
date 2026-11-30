using System.Text.RegularExpressions;

namespace RepairDesk.Services.Loja;

/// <summary>
/// 30/11 (Bruno, a partir da Micro Wire): a classificação da peça tem de estar à vista em cada produto da loja
/// (etiqueta no cartão e na página) — Compatível, Premium, OEM, Pulled, Service Pack, Soft OLED… «Se não está escrito,
/// não é»: só se deteta pelo que o fornecedor escreveu (nome da fatura / do artigo) — nunca se adivinha.
/// O dono pode escolher outra no editor do produto (ou «nenhuma» para não mostrar).
/// </summary>
public static class QualidadePeca
{
    public const string Nenhuma = "nenhuma";

    /// <summary>Chave → rótulo da etiqueta. A ordem é a do guia (do mais económico ao oficial).</summary>
    public static readonly IReadOnlyList<(string Chave, string Rotulo)> Todas =
    [
        ("compativel", "Compatível"),
        ("premium", "Premium"),
        ("incell", "InCell"),
        ("hard-oled", "Hard OLED"),
        ("soft-oled", "Soft OLED"),
        ("oem", "OEM"),
        ("sem-placa", "Sem placa"),
        ("recondicionado", "Recondicionado"),
        ("pulled", "Pulled"),
        ("original", "Original"),
        ("service-pack", "Service Pack"),
    ];

    // A ordem importa: «Original Remaded» é recondicionado; «pulled (original)» é pulled; «compatível Soft-OLED» é Soft OLED.
    private static readonly (string Chave, Regex Re)[] Regras =
    [
        ("sem-placa", new(@"without\s+board|sem\s+placa|no\s+flex|sin\s+placa", RegexOptions.IgnoreCase)),
        ("service-pack", new(@"service\s*pack|\bGH8\d", RegexOptions.IgnoreCase)),
        ("recondicionado", new(@"remade|remaded|refurbish|recondicionad|reconstru", RegexOptions.IgnoreCase)),
        ("soft-oled", new(@"soft[\s-]*oled", RegexOptions.IgnoreCase)),
        ("hard-oled", new(@"hard[\s-]*oled", RegexOptions.IgnoreCase)),
        ("incell", new(@"in[\s-]?cell", RegexOptions.IgnoreCase)),
        ("pulled", new(@"\bpulled\b|desmontad|take[\s-]?out", RegexOptions.IgnoreCase)),
        ("premium", new(@"\bpremium\b", RegexOptions.IgnoreCase)),
        ("oem", new(@"\boem\b", RegexOptions.IgnoreCase)),
        ("original", new(@"\boriginal\b|\bgenuine\b|\bgenu[ií]n", RegexOptions.IgnoreCase)),
        ("compativel", new(@"compat[ií]vel|compatible\s+quality|aftermarket|high\s+copy|c[oó]pia\s+de\s+alta", RegexOptions.IgnoreCase)),
    ];

    public static bool Valida(string? chave) => chave is null || chave == Nenhuma || Todas.Any(q => q.Chave == chave);

    public static string? Rotulo(string? chave) => Todas.FirstOrDefault(q => q.Chave == chave).Rotulo;

    /// <summary>A primeira qualidade que os textos (nome da fatura, do artigo, título) dizem — ou null.</summary>
    public static string? Detetar(IEnumerable<string?> textos)
    {
        var lista = textos.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!).ToList();
        foreach (var (chave, re) in Regras)
            if (lista.Any(re.IsMatch)) return chave;
        return null;
    }

    /// <summary>A que aparece: a escolhida no editor (exceto «nenhuma»); senão a detetada — só em peças.</summary>
    public static string? Efetiva(string? escolhida, bool ePeca, Func<string?> detetar)
        => escolhida == Nenhuma ? null : escolhida ?? (ePeca ? detetar() : null);

    /// <summary>Peças retiradas de equipamentos (pulled) são bens usados: garantia legal de 18 meses (DL 84/2021).</summary>
    public static bool Usada(string? chave) => chave == "pulled";
}
