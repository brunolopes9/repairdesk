using System.Text.RegularExpressions;

namespace RepairDesk.Services.Artigos;

/// <summary>
/// Sprint 582: o modelo do telemóvel a partir da descrição do lote (tal como veio na fatura do fornecedor, muitas vezes
/// em inglês). Vai para a fatura ao cliente, em português: "Película vidro curva – iPhone XR / 11". O texto original
/// do fornecedor fica só dentro do Mender.
/// </summary>
public static partial class ModeloDispositivo
{
    /// <summary>
    /// "Rixus Clear HD Full Curved Edge Tempered Glass For Apple iPhone XR, 11" → "iPhone XR / 11";
    /// "Samsung Galaxy A16 A165 - Full Arc Tempered Glass Black" → "Samsung Galaxy A16 A165";
    /// "Capa silicone Samsung A05s preta" → "Samsung A05s preta". Null quando não se reconhece marca nenhuma.
    /// </summary>
    public static string? Extrair(string? descricao, bool feminino = false)
    {
        if (string.IsNullOrWhiteSpace(descricao)) return null;
        var m = MarcaRegex().Match(descricao);
        if (!m.Success) return null;
        var resto = descricao[m.Index..];
        // Corta o que vem depois do modelo: " - Tempered Glass", "(60Hz)", "With Fit Box"…
        resto = Cauda().Split(resto)[0];
        resto = PalavrasIngles().Replace(resto, " ");
        resto = Lixo().Replace(resto, " ");
        resto = AppleIphone().Replace(resto, "iPhone");
        resto = Iph().Replace(resto, "iPhone ");
        resto = CodigoInterno().Replace(resto, " ");
        resto = Virgulas().Replace(resto, " / ");
        resto = Barras().Replace(resto, " / ");
        resto = Espacos().Replace(resto, " ").Trim(' ', ',', '/', '-', '.', ':');
        // Sprint 587: marcas como se escrevem ("SAMSUNG GALAXY" → "Samsung Galaxy", "IPHONE" → "iPhone").
        foreach (var marca in Marcas) resto = Regex.Replace(resto, $@"\b{marca}\b", marca, RegexOptions.IgnoreCase);
        // Sprint 583: a cor concorda com o artigo — "Capa – iPhone 14 preta", "Cabo – … preto".
        foreach (var (en, masc, fem) in Cores) resto = Regex.Replace(resto, $@"\b{en}\b", feminino ? fem : masc, RegexOptions.IgnoreCase);
        return resto.Length is 0 or > 80 ? null : resto;
    }

    /// <summary>
    /// Texto da linha da fatura ao cliente para um lote de um artigo agrupado: "Película vidro curva – iPhone XR / 11".
    /// <paramref name="modeloManual"/> (escrito no balcão) ganha sempre. Sem modelo: a descrição do lote se começar pelo
    /// mesmo nome (ex.: "Cabo Hoco X88 Lightning 2M" num artigo "Cabo"), senão só o nome do artigo — nunca o texto
    /// do fornecedor noutra língua.
    /// </summary>
    public static string TextoFatura(string nomeArtigo, string descricaoLote, string? modeloManual = null)
    {
        // Sprint 588: o tipo da folha/película (mate, privacidade, UV…) vem do lote — "Película de hidrogel mate – iPhone 14".
        var nome = nomeArtigo + Variante(nomeArtigo, descricaoLote);
        if (!string.IsNullOrWhiteSpace(modeloManual)) return $"{nome} – {modeloManual.Trim()}";
        if (Extrair(descricaoLote, Feminino(nomeArtigo)) is { } modelo) return $"{nome} – {modelo}";
        return DescricaoServe(nomeArtigo, descricaoLote) ? descricaoLote.Trim() : nome;
    }

    /// <summary>
    /// Sprint 585: nome em português de uma peça de reparação para a fatura ao cliente, a partir da descrição do
    /// fornecedor: "PIXDURA For Apple iPhone 14 Display And Digitizer…" → "Ecrã iPhone 14". Null se não se
    /// reconhece o tipo de peça ou o modelo (fica a descrição, para editar à mão).
    /// </summary>
    public static string? NomePeca(string? descricao)
    {
        if (string.IsNullOrWhiteSpace(descricao)) return null;
        var tipo = TiposPeca.FirstOrDefault(t => t.Regex.IsMatch(descricao)).Nome;
        if (tipo is null || Extrair(descricao, feminino: tipo is "Bateria" or "Tampa traseira" or "Câmara" or "Lente da câmara" or "Moldura") is not { } modelo) return null;
        return Qualidade(descricao) is { } q ? $"{tipo} {modelo} ({q})" : $"{tipo} {modelo}";
    }

    /// <summary>
    /// 23/11: a qualidade faz parte da peça — uma bateria original (46,95 €), uma OEM (10,95 €) e uma sem placa (6,90 €)
    /// do mesmo iPhone são artigos DIFERENTES (custo, preço e garantia diferentes). Sem isto juntavam-se num só artigo.
    /// </summary>
    public static string? Qualidade(string descricao)
    {
        foreach (var (rx, nome) in Qualidades)
            if (rx.IsMatch(descricao)) return nome;
        return null;
    }

    // A ordem importa: «Original Remaded» é remanufaturado, não original; «Service Pack» é original da marca.
    private static readonly (Regex Rx, string Nome)[] Qualidades =
    [
        (new Regex(@"without\s+board|sem\s+placa|no\s+flex|sin\s+placa", RegexOptions.IgnoreCase), "sem placa"),
        (new Regex(@"service\s*pack|\bGH8\d", RegexOptions.IgnoreCase), "Service Pack"),
        (new Regex(@"remade|remaded|refurbished|recondicionad", RegexOptions.IgnoreCase), "recondicionado"),
        (new Regex(@"soft[\s-]*oled", RegexOptions.IgnoreCase), "Soft-OLED"),
        (new Regex(@"hard[\s-]*oled", RegexOptions.IgnoreCase), "Hard-OLED"),
        (new Regex(@"in[\s-]?cell|incell", RegexOptions.IgnoreCase), "In-Cell"),
        (new Regex(@"\bpulled\b|desmontad", RegexOptions.IgnoreCase), "pulled"),
        (new Regex(@"\boem\b|run\s+diagnostics|compat[ií]vel|aftermarket", RegexOptions.IgnoreCase), "OEM"),
        (new Regex(@"\boriginal\b|\bgenuine\b|\bgenu[ií]n", RegexOptions.IgnoreCase), "original"),
    ];

    // A ordem importa: "Battery Cover" é tampa, não bateria; "Charging Port Flex" é conector.
    private static readonly (string Nome, Regex Regex)[] TiposPeca =
    [
        ("Tampa traseira", new Regex(@"battery\s+cover|back\s*(?:cover|glass|housing)|housing|tampa|carcasa|tapa\s+trasera|rear\s+cover", RegexOptions.IgnoreCase)),
        ("Conector de carga", new Regex(@"charging|dock|conector|charge\s+port|placa\s+de\s+carga", RegexOptions.IgnoreCase)),
        ("Ecrã", new Regex(@"display|lcd|oled|digitizer|screen|pantalla|ecr[ãa]|\btouch\b", RegexOptions.IgnoreCase)),
        // 23/11: «Flex de bateria JCID» é um flex, não uma bateria (ia buscar fotos de baterias).
        ("Flex de bateria", new Regex(@"flex\w*\s+(?:de\s+)?bater|battery\s+flex", RegexOptions.IgnoreCase)),
        ("Bateria", new Regex(@"battery|bater[ií]a", RegexOptions.IgnoreCase)),
        // 25/11: «Camera Lens Protector» é um protetor (acessório), não a câmara (peça).
        ("Protetor de câmara", new Regex(@"lens\s+protector|camera\s+(?:lens\s+)?(?:protector|glass)|protetor\s+(?:de\s+)?c[aâ]mara", RegexOptions.IgnoreCase)),
        // 30/11: «Lente da câmara J3» é o vidro da lente (0,50 €), não o módulo da câmara — ficava «Câmara J3».
        ("Lente da câmara", new Regex(@"\blente\b|camera\s+lens\b(?!\s+(?:scratch|repair))|\blens\s+(?:glass|cover)", RegexOptions.IgnoreCase)),
        ("Câmara", new Regex(@"camera|c[aâ]mara", RegexOptions.IgnoreCase)),
        ("Altifalante", new Regex(@"speaker|altifalante|ringer|buzzer", RegexOptions.IgnoreCase)),
        ("Moldura", new Regex(@"\bframe\b|moldura", RegexOptions.IgnoreCase)),
    ];

    /// <summary>
    /// Sprint 583: a linha sairia só com o nome do artigo ("Película vidro") — o balcão pede o modelo à mão para a fatura
    /// (e a garantia) dizerem sempre para que telemóvel é.
    /// </summary>
    public static bool PrecisaModelo(string nomeArtigo, string descricaoLote)
        => Extrair(descricaoLote) is null && !DescricaoServe(nomeArtigo, descricaoLote);

    private static readonly (Regex Lote, string Texto)[] Variantes =
    [
        (new Regex(@"privacy|privacidade|anti-?spy", RegexOptions.IgnoreCase), "de privacidade"),
        (new Regex(@"\bmatt?e\b|\bfosc[ao]\b", RegexOptions.IgnoreCase), "mate"),
        (new Regex(@"\bUV\b"), "UV"),
        (new Regex(@"blue\s*light|anti-?blue|luz\s+azul", RegexOptions.IgnoreCase), "anti-luz azul"),
    ];

    /// <summary>" mate", " de privacidade"… quando o lote o diz e o nome do artigo ainda não.</summary>
    private static string Variante(string nomeArtigo, string descricaoLote)
    {
        var v = Variantes.FirstOrDefault(x => x.Lote.IsMatch(descricaoLote)).Texto;
        if (v is null) return "";
        var chave = v.Split(' ')[^1];
        return nomeArtigo.Contains(chave, StringComparison.OrdinalIgnoreCase) ? "" : " " + v;
    }

    private static bool DescricaoServe(string nomeArtigo, string descricaoLote)
    {
        var primeira = PrimeiraPalavra(nomeArtigo);
        return descricaoLote.TrimStart().StartsWith(primeira, StringComparison.CurrentCultureIgnoreCase);
    }

    private static string PrimeiraPalavra(string nome) => nome.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? nome;

    /// <summary>Género do artigo pela 1.ª palavra: "Capa", "Película" → feminino; "Cabo", "Carregador", "Cartão" → masculino.</summary>
    private static bool Feminino(string nomeArtigo)
    {
        var p = PrimeiraPalavra(nomeArtigo).ToLowerInvariant();
        return p.EndsWith('a') || p.EndsWith("ção") || p.EndsWith("gem") || p.EndsWith("ade");
    }

    private static readonly string[] Marcas =
        ["iPhone", "iPad", "Samsung", "Galaxy", "Xiaomi", "Redmi", "Poco", "Oppo", "Huawei", "Honor", "Realme", "Motorola", "OnePlus", "Google", "Pixel", "Nokia", "Vivo"];

    private static readonly (string En, string Masc, string Fem)[] Cores =
    [
        ("Black", "preto", "preta"), ("White", "branco", "branca"), ("Blue", "azul", "azul"), ("Red", "vermelho", "vermelha"),
        ("Green", "verde", "verde"), ("Pink", "rosa", "rosa"), ("Clear", "transparente", "transparente"),
    ];

    [GeneratedRegex(@"\b(?:Apple\s+iPhone|iPhone|iph(?=\s)|Samsung|Galaxy|Xiaomi|Redmi|Poco|Oppo|Huawei|Honor|Realme|Motorola|Moto\s+[EG]\d|OnePlus|Google\s+Pixel|Pixel\s+\d|Nokia|Vivo|Microsoft\s+Surface|iPad)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MarcaRegex();

    [GeneratedRegex(@"\s+-\s+|\s*\(|\s+(?:With|Display|Battery|Full\s+Front|Tempered|Glass|Screen|telem[oó]vel|pantalla|marco|tapa|trasera|carcasa|bater[ií]a|apn|\d+(?:[.,]\d+)?\s*inch)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Cauda();

    [GeneratedRegex(@"\b(?:For|Black\s+OEM|OEM)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PalavrasIngles();

    /// <summary>25/11: restos do texto do fornecedor que não são modelo nem cor — «Refurbished) Black», «Retail Packaging) Clear», «Rings)».</summary>
    [GeneratedRegex(@"\b(?:Refurbished|Remade|Remaded|Retail\s+Packaging|Packaging|All\s+Colou?rs|Rings)\b\)?|\)", RegexOptions.IgnoreCase)]
    private static partial Regex Lixo();

    [GeneratedRegex(@"Apple\s+iPhone", RegexOptions.IgnoreCase)]
    private static partial Regex AppleIphone();

    [GeneratedRegex(@"\biph\s+", RegexOptions.IgnoreCase)]
    private static partial Regex Iph();

    // Códigos internos de fabricante (2411DRN47C, 23049PCD8G): 4 dígitos + 4 ou mais letras/dígitos.
    [GeneratedRegex(@"\b\d{4}[A-Z0-9]{4,}\b")]
    private static partial Regex CodigoInterno();

    [GeneratedRegex(@"(?:\s*/\s*)+")]
    private static partial Regex Barras();

    [GeneratedRegex(@"\s*,\s*")]
    private static partial Regex Virgulas();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Espacos();
}
