using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using RepairDesk.Core.Enums;
using RepairDesk.Core.Exceptions;
using RepairDesk.Services.Documents;

namespace RepairDesk.Services.Loja;

/// <summary>O que a IA propõe para um produto da loja — o dono revê e o formulário grava sozinho.</summary>
public sealed record TextoProdutoGerado(string Descricao, IReadOnlyList<SpecLoja> Specs, string SeoTitulo, string SeoDescricao);

public interface ITextoProdutoIa
{
    Task<TextoProdutoGerado> GerarAsync(GuardarProdutoLojaRequest produto, CancellationToken ct = default);
}

/// <summary>
/// Sprint 672: descrição, especificações e textos do Google de um produto da loja, escritos pelo Claude através do
/// serviço «ia» (subscrição do dono — 0 € de API). Só usa os dados do formulário: nunca inventa números que não lá estão.
/// </summary>
public sealed class TextoProdutoIa : ITextoProdutoIa
{
    private readonly HttpClient _http;
    private readonly ILlmUsageTracker _tracker;
    private readonly ILogger<TextoProdutoIa> _logger;
    private readonly string? _url;
    private readonly string? _secret;
    private readonly IFichaFornecedor? _ficha;
    private readonly RepairDesk.Core.Abstractions.IArtigoRepository? _artigos;

    public TextoProdutoIa(HttpClient http, IConfiguration config, ILlmUsageTracker tracker, ILogger<TextoProdutoIa> logger,
        IFichaFornecedor? ficha = null, RepairDesk.Core.Abstractions.IArtigoRepository? artigos = null)
    {
        _ficha = ficha;
        _artigos = artigos;
        _http = http;
        _tracker = tracker;
        _logger = logger;
        _url = config["Ia:RunnerUrl"]?.TrimEnd('/');
        _secret = config["Ia:RunnerSecret"];
    }

    // 30/11 (Bruno, a partir da Micro Wire): descrição estruturada (intro, especificações, quando substituir, notas para o
    // técnico, o que distingue esta qualidade, perguntas) e a qualidade NUNCA inventada — só a que vem nos dados.
    private const string Sistema = """
        És o redator da loja online da LopesTech, a minha oficina de reparação de telemóveis e computadores em Viseu (sou o Bruno).
        Vendo peças de substituição, acessórios e equipamentos, com envio CTT para todo o país no dia útil seguinte.
        Escreves em português de Portugal (PT-PT: «ecrã», «telemóvel», «carregar», nunca português do Brasil), claro, técnico e honesto —
        sem jargão de vendas, sem exageros, sem emojis. Quando falas da loja, fala na 1.ª pessoa do singular («eu faço a montagem em Viseu»).
        Nunca escrevas o endereço do site nem links.
        Regras de verdade (as mais importantes):
        - O TÍTULO é escrito/corrigido por mim e manda: se o título disser que peça é (ex.: «altifalante de chamadas (auricular)»),
          descreve ESSA peça, mesmo que as especificações atuais, o nome na fatura ou a ficha do fornecedor digam outra coisa —
          esses dados podem estar desatualizados ou ser genéricos. Reescreve as especificações de acordo com o título.
        - Usa só os factos que recebes. Nunca inventes números (mAh, W, resolução, polegadas, materiais) nem compatibilidades.
        - QUALIDADE: a única qualidade que podes afirmar é a da linha «Qualidade da peça». Se não vier, NÃO digas «original»,
          «Service Pack», «OEM», «Premium» nem «compatível» — omite a qualidade. «Com frame» não quer dizer original.
          Não afirmes o que a peça inclui (lente, adesivo, cola, frame, ferramentas) se os dados não o disserem.
          Se a «Ficha técnica oficial do fornecedor» falar de outra variante (outra qualidade, cor ou tipo), ignora essas partes.
        - Significado das qualidades (usa no «O que distingue esta qualidade»): Compatível = peça nova de fabrico independente, a opção
          económica, sem inscrições da marca; Premium = fabrico independente de gama superior, acabamento mais próximo do original;
          OEM = feita por fabricantes da cadeia de fornecimento original, nova, sem embalagem da marca; InCell = ecrã LCD de fabrico
          independente (em modelos OLED gasta mais bateria e é um pouco mais espesso); Hard OLED = OLED de vidro rígido, cores e pretos
          reais, mais frágil; Soft OLED = OLED flexível, a melhor opção de fabrico independente (em Samsung as bordas podem ser mais
          largas); Recondicionado = componente principal original com partes substituídas; Pulled = peça original da marca retirada de
          outro equipamento, usada, pode ter sinais ligeiros de uso (em iPhone pode precisar de transplante do chip para não dar aviso
          de peça desconhecida); Original = peça da marca; Service Pack = peça nova e oficial da marca, na embalagem de serviço;
          Sem placa = bateria sem a placa de proteção (é preciso passar a placa da antiga).
        - Garantia: 3 anos em peças novas; 18 meses em peças pulled (usadas). Não repitas a garantia se não vier nos dados.
        Formato da descrição (markdown simples: títulos com «## », listas com «- », parágrafos separados por linha em branco):
        - PEÇAS DE SUBSTITUIÇÃO, por esta ordem:
          1 parágrafo de introdução (o que é, para que modelo, que problema resolve);
          «## Especificações técnicas» — lista: Tipo de peça; Compatibilidade (modelos e códigos que vierem nos dados); Qualidade (só se vier); Cor/o que inclui se vier;
          «## Quando substituir» — 3 a 5 sintomas concretos em lista;
          «## Notas para o técnico» — lista: testar a peça ligada antes de colar/fechar; dificuldade da reparação (Baixa/Média/Alta, pelo tipo de peça);
          2 a 3 cuidados reais (desligar a bateria primeiro, calor para descolar, adesivo novo, flex frágil…); e que eu faço a montagem em Viseu;
          «## O que distingue esta qualidade» — 1 parágrafo (só se houver «Qualidade da peça»; senão omite a secção);
          «## Perguntas frequentes» — 2 perguntas em negrito («**…?**») com resposta curta logo a seguir.
        - ACESSÓRIOS E EQUIPAMENTOS: introdução; «## Características» (lista); «## Perguntas frequentes» (2).
        Responde SÓ com JSON válido, sem texto antes ou depois, no formato:
        {"descricao":"o texto em markdown, com \n para mudar de linha (180–380 palavras)",
         "specs":[{"nome":"Compatível com","valor":"..."}],
         "seoTitulo":"até 65 caracteres, com marca e modelo (e a qualidade, se vier)",
         "seoDescricao":"até 160 caracteres, com o benefício principal e «envio para todo o país»"}
        specs: 3 a 10 linhas só com factos dos dados (técnicos primeiro, depois compatibilidade, qualidade, cor, o que inclui).
        Não repitas marca, modelo, estado nem garantia (a página já os mostra).
        """;

    public async Task<TextoProdutoGerado> GerarAsync(GuardarProdutoLojaRequest p, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(p.Titulo))
            throw new ValidationException("sem_titulo", "Escreve primeiro o título do produto.");
        if (string.IsNullOrWhiteSpace(_url) || string.IsNullOrWhiteSpace(_secret))
            throw new ConflictException("ia_indisponivel", "O assistente de IA não está ligado neste servidor.");

        var relogio = System.Diagnostics.Stopwatch.StartNew();
        var outcome = "ok";
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(150));
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{_url}/v1/texto")
            {
                Content = JsonContent.Create(new { system = Sistema, prompt = Dados(p, await FichaAsync(p, ct)), model = "opus" }),
            };
            req.Headers.Add("X-Ia-Secret", _secret);
            using var resp = await _http.SendAsync(req, cts.Token);
            var corpo = await resp.Content.ReadAsStringAsync(cts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                outcome = corpo.Contains("sem_token", StringComparison.Ordinal) ? "sem_token" : "error";
                _logger.LogWarning("Serviço ia {Status}: {Body}", (int)resp.StatusCode, corpo.Length > 300 ? corpo[..300] : corpo);
                throw new ConflictException("ia_falhou", outcome == "sem_token"
                    ? "Falta ligar a subscrição do Claude ao servidor."
                    : "O assistente não respondeu. Tenta outra vez daqui a um minuto.");
            }
            var texto = JsonDocument.Parse(corpo).RootElement.GetProperty("text").GetString() ?? "";
            return Ler(texto) ?? throw new ConflictException("ia_resposta_invalida", "O assistente respondeu num formato estranho. Tenta outra vez.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            outcome = ex is TaskCanceledException ? "timeout" : "error";
            _logger.LogWarning(ex, "Texto do produto pela subscrição falhou.");
            throw new ConflictException("ia_falhou", "O assistente demorou demasiado. Tenta outra vez.");
        }
        finally
        {
            await _tracker.RecordAsync("subscricao", "loja-texto-produto", new LlmUsageTokens(0, 0, 0, 0), (int)relogio.ElapsedMilliseconds, outcome, CancellationToken.None);
        }
    }

    /// <summary>Sprint 689: ficha oficial do fornecedor pelo SKU dos lotes do artigo e pelo modelo.</summary>
    private async Task<string?> FichaAsync(GuardarProdutoLojaRequest p, CancellationToken ct)
    {
        if (_ficha is null) return null;
        var codigos = new List<string>();
        var nomes = new List<string>();
        if (p.ArtigoId is { } artigoId && _artigos is not null && await _artigos.FindByIdAsync(artigoId, ct) is { } artigo)
        {
            codigos.AddRange(ProdutoAutomatico.Codigos(artigo));
            nomes.AddRange(ProdutoAutomatico.Nomes(artigo));
        }
        if (!string.IsNullOrWhiteSpace(p.Modelo)) codigos.Add(p.Modelo);
        var ficha = codigos.Count + nomes.Count == 0 ? null : (await _ficha.ProcurarProdutoAsync(codigos, ct, nomes))?.TextoCompleto;
        // 30/11: o nome na fatura do fornecedor é a fonte da verdade da peça (qualidade, com/sem frame, cor).
        var faturas = nomes.Count == 0 ? "" : "Nome na fatura do fornecedor (fonte da verdade da qualidade; o tipo de peça segue o título): " + string.Join(" | ", nomes.Take(3)) + "\n\n";
        return faturas + ficha;
    }

    private static string Dados(GuardarProdutoLojaRequest p, string? ficha = null)
    {
        var sb = new StringBuilder("Dados do produto:\n");
        void L(string k, object? v) { if (v is not null && !(v is string s && string.IsNullOrWhiteSpace(s))) sb.Append("- ").Append(k).Append(": ").Append(v).Append('\n'); }
        L("Título", p.Titulo);
        L("Marca", p.Marca);
        L("Modelo", p.Modelo);
        L("Categoria", p.Categoria switch
        {
            LojaCategoria.Pecas => "Peça de substituição", LojaCategoria.Acessorios => "Acessório", LojaCategoria.Smartphones => "Smartphone",
            LojaCategoria.Computadores => "Computador", LojaCategoria.Tablets => "Tablet", LojaCategoria.Consolas => "Consola", _ => "Outros",
        });
        L("Estado", p.Estado switch
        {
            LojaEstado.Novo => "Novo", LojaEstado.NovoCaixaAberta => "Novo (caixa aberta)", LojaEstado.Recondicionado => "Recondicionado", _ => "Usado",
        });
        L("Grau estético", p.Grau);
        L("Qualidade da peça (a única que podes afirmar)", QualidadePeca.Rotulo(p.Qualidade));
        L("Garantia (meses)", p.GarantiaMeses);
        L("Cor", p.Cor);
        L("RAM (GB)", p.RamGb);
        L("Armazenamento (GB)", p.ArmazenamentoGb);
        L("Preço (€)", p.Preco > 0 ? p.Preco.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : null);
        // 1/12: as especificações atuais podem ser da versão anterior do texto (o título acabado de corrigir manda).
        if ((p.Specs ?? []).Count > 0) sb.Append("Especificações atuais (podem estar desatualizadas — o título manda):\n");
        foreach (var s in p.Specs ?? []) L(s.Nome, s.Valor);
        if (!string.IsNullOrWhiteSpace(ficha)) sb.Append("\nFicha técnica oficial do fornecedor:\n").Append(ficha.Trim()).Append('\n');
        if (!string.IsNullOrWhiteSpace(p.Descricao)) sb.Append("\nDescrição atual (melhora-a, mantém os factos):\n").Append(p.Descricao.Trim()).Append('\n');
        return sb.Append("\nDevolve só o JSON.").ToString();
    }

    public static TextoProdutoGerado? Ler(string texto)
    {
        var i = texto.IndexOf('{');
        var f = texto.LastIndexOf('}');
        if (i < 0 || f <= i) return null;
        try
        {
            var r = JsonDocument.Parse(EscaparQuebras(texto[i..(f + 1)])).RootElement;
            string S(string k, int max) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? Cortar(v.GetString()!.Trim(), max) : "";
            var specs = r.TryGetProperty("specs", out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object)
                    .Select(x => new SpecLoja(
                        x.TryGetProperty("nome", out var n) ? Cortar(n.GetString()?.Trim() ?? "", 60) : "",
                        x.TryGetProperty("valor", out var v) ? Cortar(v.GetString()?.Trim() ?? "", 200) : ""))
                    .Where(s => s.Nome.Length > 0 && s.Valor.Length > 0).Take(12).ToList()
                : [];
            var descricao = S("descricao", 6000);
            return descricao.Length == 0 ? null : new TextoProdutoGerado(descricao, specs, S("seoTitulo", 70), S("seoDescricao", 170));
        }
        catch (JsonException) { return null; }
    }

    /// <summary>O modelo às vezes põe quebras de linha cruas dentro das strings — o JSON não as aceita; escapam-se.</summary>
    private static string EscaparQuebras(string json)
    {
        var sb = new StringBuilder(json.Length + 16);
        var dentro = false;
        for (var k = 0; k < json.Length; k++)
        {
            var c = json[k];
            if (dentro && c == '\\' && k + 1 < json.Length) { sb.Append(c).Append(json[++k]); continue; }
            if (c == '"') dentro = !dentro;
            if (dentro && c == '\n') { sb.Append("\\n"); continue; }
            if (dentro && c == '\r') continue;
            if (dentro && c == '\t') { sb.Append("\\t"); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string Cortar(string s, int max) => s.Length <= max ? s : s[..max].TrimEnd();
}
