using System.Text.RegularExpressions;

namespace RepairDesk.Core.Validation;

/// <summary>
/// 21/12: um pedido chegou com «andre_felgar@hotmail.combia te» — o formulário aceitou-o, o email de aviso ao dono
/// falhou (Reply-To inválido) e o botão «Email» do Mender não abria. Valida-se à entrada e sugere-se a correção
/// óbvia nos fornecedores de email mais comuns.
/// </summary>
public static partial class EmailCliente
{
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[A-Za-z]{2,}$")]
    private static partial Regex Formato();

    private static readonly string[] Dominios =
    [
        "gmail.com", "hotmail.com", "hotmail.pt", "outlook.com", "outlook.pt", "live.com", "live.com.pt", "live.pt",
        "sapo.pt", "yahoo.com", "icloud.com", "me.com", "msn.com", "netcabo.pt", "clix.pt", "iol.pt",
    ];

    public static bool Valido(string? email) => !string.IsNullOrWhiteSpace(email) && email.Length <= 160 && Formato().IsMatch(email.Trim());

    /// <summary>«nome@hotmail.combia te» → «nome@hotmail.com»; «nome@gmial.com» não é adivinhado (devolve null).</summary>
    public static string? Sugestao(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var e = email.Trim().ToLowerInvariant();
        var at = e.IndexOf('@');
        if (at <= 0) return null;
        var local = e[..at].Replace(" ", "");
        var dominio = e[(at + 1)..].Replace(" ", "");
        foreach (var d in Dominios.OrderByDescending(x => x.Length))
            if (dominio.StartsWith(d, StringComparison.Ordinal) && dominio != d)
                return $"{local}@{d}";
        var junto = $"{local}@{dominio}";
        return junto != e && Valido(junto) ? junto : null;
    }
}
