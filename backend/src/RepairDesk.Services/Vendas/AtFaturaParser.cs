using System.Globalization;
using System.Text.RegularExpressions;

namespace RepairDesk.Services.Vendas;

/// <summary>
/// Faturas emitidas no Portal das Finanças («Faturas e Recibos» da AT) — usadas quando o Moloni deixa de
/// dar (limite de documentos do plano). Mesmo contrato que o <see cref="MoloniFaturaParser"/>: determinístico,
/// só a via "Original", e null em vez de inventar quando falta o nº, a data, o cliente ou os totais não batem.
///
/// O texto do PDF da AT sai baralhado (o nome do cliente aparece depois do NIF e os números de cada linha
/// partidos por várias linhas), por isso as linhas da venda saem do quadro do IVA — uma por taxa, com o valor
/// tributável já com os descontos — e a descrição vem do quadro dos bens/serviços. Assim o total e o IVA
/// batem sempre com a fatura.
/// </summary>
public static class AtFaturaParser
{
    private static readonly Regex Numero = new(@"^(?:Fatura(?:-Recibo)?|Fatura Simplificada)\s*<\s*([A-Z]{2,3}\s+[^>\s]+)\s*>", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex Data = new(@"emitida em\s+(\d{2}/\d{2}/\d{4})", RegexOptions.Compiled);
    private static readonly Regex NifCliente = new(@"^N[ÚU]MERO DE IDENTIFICA[ÇC][ÃA]O FISCAL\s+(?<nif>[A-Z]{0,2}\d{6,})\s*$", RegexOptions.Compiled);
    private static readonly Regex Morada = new(@"^(?:SEDE OU )?DOMIC[ÍI]LIO\s+(?<m>.+)$", RegexOptions.Compiled);
    private static readonly Regex Nome = new(@"^NOME(?:\s+(?<n>.+))?$", RegexOptions.Compiled);
    /// <summary>"23,00% - Taxa Normal - Continente 400,00 € 92,00 €" ou "0,00% - M07 - Isento artigo 9.º … 50,00 € 0,00 €".</summary>
    private static readonly Regex LinhaIva = new(@"^(?<taxa>\d+(?:,\d+)?)%\s*-\s*(?<motivo>.*?)\s+(?<base>[\d.]*\d,\d{2})\s*€\s+(?<iva>[\d.]*\d,\d{2})\s*€$", RegexOptions.Compiled);
    private static readonly Regex Total = new(@"TOTAL DO DOCUMENTO\s+([\d.]*\d,\d{2})\s*€", RegexOptions.Compiled);
    /// <summary>Pedaços numéricos das linhas (quantidade, preço, desconto, taxa, total) e a natureza do item.</summary>
    private static readonly Regex Ruido = new(@"^(?:[\d.,\s€%]|N/A|S/IVA|C/IVA|IVA|UN|UNI|H)*$|^(?:Serviço|Servico|Bem|Bens)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Codigo = new(@"^[A-Z]{2,4}\s+-\s+\S+$", RegexOptions.Compiled);
    private const string NifConsumidorFinal = "999999990";

    public static bool Matches(string text)
        => text.Contains("portaldasfinancas.gov.pt", StringComparison.OrdinalIgnoreCase)
            && text.Contains("DADOS DO ADQUIRENTE", StringComparison.OrdinalIgnoreCase)
            && Numero.IsMatch(text);

    public static FaturaVendaLida? Parse(string text)
    {
        var original = SoOriginal(text);
        var linhas = original.Replace("\r", string.Empty).Split('\n')
            .Select(l => Regex.Replace(l, @"\s+", " ").Trim()).Where(l => l.Length > 0).ToList();

        var numero = Numero.Match(original) is { Success: true } n ? Regex.Replace(n.Groups[1].Value, @"\s+", " ") : null;
        var data = Data.Match(original) is { Success: true } d
            && DateTime.TryParseExact(d.Groups[1].Value, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
            ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : (DateTime?)null;
        if (numero is null || data is null) return null;

        // Bloco do adquirente: depois do NIF do emitente ("(NIF) - …") até ao cabeçalho "DADOS DO ADQUIRENTE"
        // (o PDF põe o título da secção depois dos dados). As linhas sem rótulo são o nome.
        var iEmitente = linhas.FindIndex(l => l.Contains("(NIF)", StringComparison.OrdinalIgnoreCase));
        var iAdquirente = linhas.FindIndex(l => l.StartsWith("DADOS DO ADQUIRENTE", StringComparison.OrdinalIgnoreCase));
        if (iEmitente < 0 || iAdquirente <= iEmitente + 1) return null;
        string? nif = null, morada = null;
        var nomePartes = new List<string>();
        foreach (var l in linhas.Skip(iEmitente + 1).Take(iAdquirente - iEmitente - 1))
        {
            if (NifCliente.Match(l) is { Success: true } mn) nif = mn.Groups["nif"].Value;
            else if (Morada.Match(l) is { Success: true } mm) morada = mm.Groups["m"].Value.Trim();
            else if (Nome.Match(l) is { Success: true } mo) { if (mo.Groups["n"].Success) nomePartes.Add(mo.Groups["n"].Value); }
            else nomePartes.Add(l);
        }
        var nome = string.Join(' ', nomePartes).Trim();
        if (nif == NifConsumidorFinal) { nif = null; nome = "Consumidor final"; }
        if (nome.Length == 0) nome = nif is null ? "Consumidor final" : $"Cliente NIF {nif}";

        // Descrição: o quadro dos bens/serviços sem os números nem a natureza do item.
        var iCab = linhas.FindIndex(l => l.Contains("TOTAL C/IMPOSTO", StringComparison.OrdinalIgnoreCase));
        var iQuadroIva = iCab < 0 ? -1 : linhas.FindIndex(iCab + 1, l => l.StartsWith("Taxa |", StringComparison.OrdinalIgnoreCase));
        if (iCab < 0 || iQuadroIva < 0) return null;
        var descricao = string.Join(' ', linhas.Skip(iCab + 1).Take(iQuadroIva - iCab - 1)
            .Where(l => !Ruido.IsMatch(l) && !Codigo.IsMatch(l))
            .Select(l => Regex.Replace(l, @"\s+[\d.]*\d,\d{2}\s*€.*$", string.Empty))); // "… 550,00 € 150,00 € IVA" colados à descrição
        descricao = Regex.Replace(descricao, @"\s+", " ").Trim();
        if (descricao.Length == 0) descricao = "Serviço";

        // Linhas: uma por taxa do quadro do IVA (valor tributável já descontado).
        var porTaxa = new List<(decimal Taxa, int Base, string Motivo)>();
        foreach (var l in linhas.Skip(iQuadroIva + 1))
        {
            var m = LinhaIva.Match(l);
            if (!m.Success) break;
            porTaxa.Add((decimal.Parse(m.Groups["taxa"].Value.Replace(',', '.'), CultureInfo.InvariantCulture),
                Cents(m.Groups["base"].Value), m.Groups["motivo"].Value.Trim()));
        }
        if (porTaxa.Count == 0) return null;

        var total = Total.Match(original) is { Success: true } t ? Cents(t.Groups[1].Value) : (int?)null;
        if (total is null) return null;
        var calculado = porTaxa.Sum(p => (int)Math.Round(p.Base * (1m + p.Taxa / 100m), MidpointRounding.AwayFromZero));
        if (Math.Abs(calculado - total.Value) > porTaxa.Count) return null;

        var itens = porTaxa.Select(p => new FaturaVendaLinha(
            Limitar(porTaxa.Count == 1 ? descricao : $"{descricao} (IVA {p.Taxa.ToString("0.##", CultureInfo.GetCultureInfo("pt-PT"))}%)"),
            1, p.Base, p.Taxa)).ToList();
        var motivo = porTaxa.FirstOrDefault(p => p.Taxa == 0).Motivo is { Length: > 0 } mi ? mi : null;

        return new FaturaVendaLida(numero, data.Value, nome, nif, morada, itens, total.Value, motivo);
    }

    /// <summary>O PDF da AT traz "Original" e "Duplicado" — fica só com o primeiro.</summary>
    private static string SoOriginal(string text)
    {
        var i = text.IndexOf("\nDuplicado", StringComparison.OrdinalIgnoreCase);
        if (i < 0) return text;
        var inicio = text.LastIndexOf("\nFatura", i, StringComparison.Ordinal); // o cabeçalho do Duplicado vem antes da palavra
        return inicio > 0 ? text[..inicio] : text[..i];
    }

    private static string Limitar(string s) => s.Length > 300 ? s[..300] : s;

    private static int Cents(string s)
        => (int)Math.Round(decimal.Parse(s.Replace(".", string.Empty).Replace(',', '.'), CultureInfo.InvariantCulture) * 100m, MidpointRounding.AwayFromZero);
}
