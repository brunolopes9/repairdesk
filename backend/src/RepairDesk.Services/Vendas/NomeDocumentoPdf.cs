namespace RepairDesk.Services.Vendas;

/// <summary>
/// Nome legível para os PDFs de documentos de venda (fatura, recibo, orçamento):
/// «2026-12-28 FT EQUIPAMENTOS-1 - Junta de Freguesia.pdf» — ordena por data no Explorador e diz logo o que é.
/// Antes o ficheiro guardado do browser ficava com um GUID (blob) ou só com o nº.
/// </summary>
public static class NomeDocumentoPdf
{
    public static string Criar(DateTime? data, string? numero, string? cliente, string fallback)
    {
        var partes = new List<string>(3);
        if (data is { } d) partes.Add(d.ToString("yyyy-MM-dd"));
        partes.Add(Limpo(string.IsNullOrWhiteSpace(numero) ? fallback : numero!, 60));
        var nome = string.Join(' ', partes);
        if (!string.IsNullOrWhiteSpace(cliente)) nome += " - " + Limpo(cliente!, 60);
        return nome + ".pdf";
    }

    private static string Limpo(string s, int max)
    {
        // Conjunto do Windows (o servidor é Linux, onde Path.GetInvalidFileNameChars só tem '/' e '\0').
        var limpo = new string(s.Trim().Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '-' : c).ToArray());
        while (limpo.Contains("  ")) limpo = limpo.Replace("  ", " ");
        return limpo.Length > max ? limpo[..max].TrimEnd() : limpo;
    }
}
