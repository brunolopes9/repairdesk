using System.Globalization;
using System.Net;
using System.Text;
using RepairDesk.Core.Entities;
using RepairDesk.Core.Enums;

namespace RepairDesk.Services.Loja;

/// <summary>Email pronto a enviar (HTML + texto simples para os clientes de email que não mostram HTML).</summary>
public sealed record EmailEncomenda(string Assunto, string Html, string Texto);

/// <summary>
/// 14/12/2026: emails que o cliente da loja recebe — mesma cara em todos (logótipo, linha temporal da encomenda,
/// resumo com desconto e portes, botão para seguir a encomenda). HTML em tabelas e estilos inline: é o que o Gmail,
/// o Outlook e o Mail do iPhone mostram igual. Voz: «LopesTech» / impessoal, o cliente tratado por «tu».
/// </summary>
public static class EmailsEncomendaLoja
{
    public const string Site = "https://lopestech.pt";
    public const string Logo = Site + "/assets/sobre-mim/logo-full-480.png";

    /// <summary>Ícones do rodapé (PNG em lopestech.pt/assets/email — gerados por _gerador/icones_email.py).</summary>
    private static readonly (string Icone, string Url, string Nome)[] Redes =
    [
        ("whatsapp", "https://wa.me/351920182332", "WhatsApp"),
        ("facebook", "https://www.facebook.com/lopestech.pt", "Facebook"),
        ("instagram", "https://www.instagram.com/lopestech.pt", "Instagram"),
        ("google", "https://g.page/r/CVQOnaGU_EpUEBM/review", "Google"),
        ("loja", Site + "/loja", "Loja online"),
        ("site", Site, "lopestech.pt"),
    ];
    public const string Avaliacao = "https://g.page/r/CVQOnaGU_EpUEBM/review";
    /// <summary>O cliente vê «LopesTech» (nunca «Mender») e as respostas vão para o email de contacto da loja.</summary>
    public const string Remetente = "LopesTech";
    public const string ResponderPara = "contacto@lopestech.pt";
    private const string Azul = "#2563EB";
    private const string Texto = "#18181B";
    private const string Cinza = "#71717A";
    private const string Linha = "#E4E4E7";
    private static readonly CultureInfo Pt = CultureInfo.GetCultureInfo("pt-PT");

    public static string LinkCtt(string seguimento)
        => "https://www.ctt.pt/feapl_2/app/open/objectSearch/objectSearch.jspx?objects=" + Uri.EscapeDataString(seguimento);

    // ---- Os emails -------------------------------------------------------------------------------------

    public static EmailEncomenda ReferenciaMultibanco(EncomendaLoja e, string entidade, string referencia, decimal valor, DateTime? validade, string link)
    {
        var corpo = Paragrafo($"Olá {Nome(e)}, a encomenda <b>{e.Referencia}</b> está registada e fica reservada até ao pagamento.")
            + Caixa(
                $"<tr><td style=\"padding:4px 0;color:{Cinza}\">Entidade</td><td align=\"right\" style=\"padding:4px 0;font-weight:700;font-size:17px\">{H(entidade)}</td></tr>"
                + $"<tr><td style=\"padding:4px 0;color:{Cinza}\">Referência</td><td align=\"right\" style=\"padding:4px 0;font-weight:700;font-size:17px;letter-spacing:1px\">{H(referencia)}</td></tr>"
                + $"<tr><td style=\"padding:4px 0;color:{Cinza}\">Valor</td><td align=\"right\" style=\"padding:4px 0;font-weight:700;font-size:17px\">{Eur(valor)}</td></tr>"
                + (validade is { } v ? $"<tr><td style=\"padding:4px 0;color:{Cinza}\">Pagar até</td><td align=\"right\" style=\"padding:4px 0\">{v:dd/MM/yyyy}</td></tr>" : ""))
            + Paragrafo("Paga no multibanco ou na app do banco (Pagamentos de serviços). Assim que o pagamento entrar, recebes a confirmação e a encomenda é preparada.");
        var texto = $"Olá {Nome(e)}, a encomenda {e.Referencia} está registada.\nEntidade: {entidade}\nReferência: {referencia}\nValor: {Eur(valor)}"
            + (validade is { } v2 ? $"\nPagar até: {v2:dd/MM/yyyy}" : "") + $"\n\nSeguir a encomenda: {link}";
        return Montar(e, $"Referência Multibanco da encomenda {e.Referencia}", "Falta só o pagamento", corpo, 0, link, texto);
    }

    /// <summary>18/12: lembrete único (~20 h depois) de uma referência Multibanco ainda por pagar — recupera vendas esquecidas.</summary>
    public static EmailEncomenda LembretePagamento(EncomendaLoja e, string entidade, string referencia, decimal valor, DateTime? validade, string link)
    {
        var m = ReferenciaMultibanco(e, entidade, referencia, valor, validade, link);
        var aviso = Paragrafo($"Olá {Nome(e)}, a encomenda <b>{e.Referencia}</b> ainda está à espera do pagamento — os artigos continuam reservados"
            + (validade is { } v ? $" até <b>{v:dd/MM}</b>." : ".") + " Se já pagaste, ignora este email: a confirmação chega sozinha.")
            + Paragrafo("Alguma dúvida ou preferes pagar por MB WAY? Responde a este email ou fala pelo WhatsApp 920 182 332.", Cinza);
        var html = m.Html.Replace(Paragrafo($"Olá {Nome(e)}, a encomenda <b>{e.Referencia}</b> está registada e fica reservada até ao pagamento."), aviso);
        return m with { Assunto = $"Ainda vais a tempo: a encomenda {e.Referencia} está reservada", Html = html,
            Texto = $"Olá {Nome(e)}, a encomenda {e.Referencia} ainda aguarda pagamento.\n" + m.Texto };
    }

    public static EmailEncomenda Confirmada(EncomendaLoja e, string link)
    {
        var corpo = Paragrafo($"Olá {Nome(e)}, obrigado pela confiança! O pagamento da encomenda <b>{e.Referencia}</b> foi confirmado.")
            + Paragrafo($"A encomenda vai agora ser preparada e segue pelos {H(e.Transportadora)}. Quando sair, recebes outro email com o código de seguimento — a entrega costuma ser no dia útil seguinte ao envio.")
            + Paragrafo("A fatura segue num email à parte.", Cinza)
            + Resumo(e) + Entrega(e);
        var texto = $"Olá {Nome(e)}, obrigado pela confiança! O pagamento da encomenda {e.Referencia} ({Eur(e.TotalCents / 100m)}) foi confirmado.\n"
            + $"A encomenda vai ser preparada e segue pelos {e.Transportadora}; quando sair recebes o código de seguimento.\nA fatura segue num email à parte.\n\n"
            + ResumoTexto(e) + $"\nSeguir a encomenda: {link}";
        return Montar(e, $"Encomenda {e.Referencia} confirmada — obrigado!", "Encomenda confirmada", corpo, 1, link, texto);
    }

    public static EmailEncomenda Fatura(EncomendaLoja e, string numeroFatura, string link)
    {
        var corpo = Paragrafo($"Olá {Nome(e)}, segue em anexo a fatura <b>{H(numeroFatura)}</b> da encomenda <b>{e.Referencia}</b>"
                              + (e.Nif is null ? "." : $", com o NIF {H(e.Nif)}."))
            + (e.DescontoCents > 0 ? Paragrafo($"O desconto de {Eur(e.DescontoCents / 100m)} já está na fatura.", Cinza) : "")
            + Paragrafo("Guarda-a: é também o comprovativo da garantia.", Cinza)
            + Resumo(e) + Entrega(e);
        var texto = $"Olá {Nome(e)}, segue em anexo a fatura {numeroFatura} da encomenda {e.Referencia}.\nGuarda-a: é também o comprovativo da garantia.\n\nSeguir a encomenda: {link}";
        return Montar(e, $"Fatura {numeroFatura} — encomenda {e.Referencia}", "A tua fatura", corpo, EstadoPasso(e.Estado), link, texto);
    }

    /// <summary>17/12: a preparação começou (etapa 3 da linha temporal).</summary>
    public static EmailEncomenda EmPreparacao(EncomendaLoja e, string link)
    {
        var corpo = Paragrafo($"Olá {Nome(e)}, a encomenda <b>{e.Referencia}</b> está a ser preparada: cada artigo é conferido e testado antes de ser embalado.")
            + Paragrafo($"Segue em breve pelos {H(e.Transportadora)} — quando sair, recebes outro email com o código de seguimento.")
            + Entrega(e);
        var texto = $"Olá {Nome(e)}, a encomenda {e.Referencia} está a ser preparada e segue em breve pelos {e.Transportadora}. "
            + $"Quando sair, recebes o código de seguimento.\n\nSeguir a encomenda: {link}";
        return Montar(e, $"A tua encomenda {e.Referencia} está a ser preparada", "Em preparação", corpo, 2, link, texto);
    }

    public static EmailEncomenda Enviada(EncomendaLoja e, string link)
    {
        var ctt = e.NumeroSeguimento is { } n ? LinkCtt(n) : null;
        var corpo = Paragrafo($"Olá {Nome(e)}, a encomenda <b>{e.Referencia}</b> já seguiu pelos {H(e.Transportadora)}. A entrega costuma ser no dia útil seguinte.")
            + (e.NumeroSeguimento is { } nr
                ? Caixa($"<tr><td style=\"padding:4px 0;color:{Cinza}\">Código de seguimento {H(e.Transportadora)}</td></tr>"
                        + $"<tr><td style=\"padding:2px 0 10px;font-weight:700;font-size:19px;letter-spacing:1px\">{H(nr)}</td></tr>"
                        + $"<tr><td>{Botao("Seguir nos CTT", ctt!, secundario: true)}</td></tr>")
                : "")
            + Entrega(e);
        var texto = $"Olá {Nome(e)}, a encomenda {e.Referencia} seguiu pelos {e.Transportadora}."
            + (e.NumeroSeguimento is { } n2 ? $"\nCódigo de seguimento: {n2}\n{LinkCtt(n2)}" : "") + $"\n\nSeguir a encomenda: {link}";
        return Montar(e, $"A tua encomenda {e.Referencia} foi enviada", "A caminho", corpo, 3, link, texto);
    }

    public static EmailEncomenda Entregue(EncomendaLoja e, string link)
    {
        var corpo = Paragrafo($"Olá {Nome(e)}, a encomenda <b>{e.Referencia}</b> foi entregue. Que aproveites!")
            + Paragrafo("Se alguma coisa não estiver bem, responde a este email ou manda mensagem pelo WhatsApp 920 182 332 — fica resolvido.")
            + Paragrafo("Se gostaste, uma avaliação no Google ajuda muito uma loja pequena:")
            + $"<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:4px 0 8px\"><tr><td>{Botao("Avaliar a LopesTech", Avaliacao, secundario: true)}</td></tr></table>";
        var texto = $"Olá {Nome(e)}, a encomenda {e.Referencia} foi entregue. Se alguma coisa não estiver bem, responde a este email ou WhatsApp 920 182 332.\n"
            + $"Avaliar a LopesTech no Google: {Avaliacao}";
        return Montar(e, $"Encomenda {e.Referencia} entregue", "Entregue", corpo, 4, link, texto, mostrarBotao: false);
    }

    /// <summary>Encomenda de exemplo para os emails de teste (nunca é gravada).</summary>
    public static EncomendaLoja Exemplo()
    {
        var e = new EncomendaLoja
        {
            Referencia = "LT-170", TokenHash = "", Estado = EncomendaLojaEstado.Paga, MetodoPagamento = "mbway",
            Nome = "Maria Exemplo", Email = "exemplo@lopestech.pt", Telefone = "912345678", Nif = "123456789",
            Morada = "Rua de Exemplo, 12", CodigoPostal = "3500-000", Localidade = "Viseu",
            Transportadora = EncomendaLojaService.Transportadora, PortesCents = EncomendaLojaService.PortesCents,
            NumeroSeguimento = "RR123456785PT", CodigoDesconto = "EXEMPLO8",
        };
        e.Linhas.Add(new EncomendaLojaLinha { Slug = "iphone-13-128gb-luz-das-estrelas-recondicionado", Titulo = "iPhone 13 128 GB Luz das Estrelas — recondicionado", Quantidade = 1, PrecoUnitarioCents = 25000, DescontoCents = 704 });
        e.Linhas.Add(new EncomendaLojaLinha { Slug = "pelicula-de-vidro-full-arc-iphone-13-13-pro-14-16e", Titulo = "Película de vidro full arc – iPhone 13 / 13 Pro / 14", Quantidade = 1, PrecoUnitarioCents = 1490, DescontoCents = 42 });
        e.Linhas.Add(new EncomendaLojaLinha { Slug = "capa-com-fio-de-pescoco-iphone-13-preta-rixus", Titulo = "Capa com fio de pescoço iPhone 13 preta", Quantidade = 1, PrecoUnitarioCents = 990, DescontoCents = 28 });
        e.Linhas.Add(new EncomendaLojaLinha { Slug = "cabo-usb-c-para-lightning-27w-rixus", Titulo = "Cabo USB-C para Lightning 27W", Quantidade = 1, PrecoUnitarioCents = 990, DescontoCents = 26 });
        e.SubtotalCents = e.Linhas.Sum(l => l.PrecoUnitarioCents * l.Quantidade);
        e.DescontoCents = e.Linhas.Sum(l => l.DescontoCents);
        e.TotalCents = e.SubtotalCents - e.DescontoCents + e.PortesCents;
        return e;
    }

    // ---- Peças -----------------------------------------------------------------------------------------

    private static readonly string[] Passos = ["Encomenda feita", "Pagamento confirmado", "Em preparação", "Enviada", "Entregue"];

    private static int EstadoPasso(EncomendaLojaEstado s) => s switch
    {
        EncomendaLojaEstado.AguardaPagamento => 0,
        EncomendaLojaEstado.Paga => 1,
        EncomendaLojaEstado.EmPreparacao => 2,
        EncomendaLojaEstado.Enviada => 3,
        EncomendaLojaEstado.Entregue => 4,
        _ => 0,
    };

    private static EmailEncomenda Montar(EncomendaLoja e, string assunto, string titulo, string corpo, int passo, string link, string texto, bool mostrarBotao = true)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"pt\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
          .Append($"<title>{H(assunto)}</title>")
          // Telemóvel (Gmail/Apple Mail aceitam media queries): margens menores, colunas umas por baixo das outras, botão largo.
          .Append("<style>@media (max-width:520px){.lt-pad{padding-left:18px!important;padding-right:18px!important}"
              + ".lt-col{display:block!important;width:auto!important;border-left:0!important}.lt-col2{border-top:1px solid #E4E4E7!important}"
              + ".lt-btn{display:block!important;text-align:center!important}}</style></head>")
          .Append($"<body style=\"margin:0;padding:0;background:#F4F4F5;font-family:-apple-system,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:{Texto}\">")
          // Pré-visualização na lista de emails (escondida no corpo).
          .Append($"<div style=\"display:none;max-height:0;overflow:hidden\">{H(titulo)} · encomenda {e.Referencia}{string.Concat(Enumerable.Repeat("&#8199;&#847;", 90))}</div>")
          .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:#F4F4F5\"><tr><td align=\"center\" style=\"padding:24px 12px\">")
          .Append($"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:560px;background:#FFFFFF;border-radius:14px;border:1px solid {Linha}\">")
          // Cabeçalho
          .Append($"<tr><td class=\"lt-pad\" style=\"padding:22px 28px 14px;border-bottom:1px solid {Linha}\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr>")
          .Append($"<td><a href=\"https://lopestech.pt\"><img src=\"{Logo}\" width=\"150\" alt=\"LopesTech\" style=\"display:block;border:0;width:150px;height:auto\"></a></td>")
          .Append($"<td align=\"right\" style=\"font-size:12px;color:{Cinza}\">Encomenda<br><b style=\"color:{Texto};font-size:14px\">{e.Referencia}</b></td>")
          .Append("</tr></table></td></tr>")
          // Título + linha temporal
          .Append($"<tr><td class=\"lt-pad\" style=\"padding:24px 28px 4px\"><h1 style=\"margin:0 0 18px;font-size:22px;line-height:1.3;color:{Texto}\">{H(titulo)}</h1>")
          .Append(LinhaTemporal(passo))
          .Append("</td></tr>")
          // Corpo
          .Append($"<tr><td class=\"lt-pad\" style=\"padding:8px 28px 8px;font-size:15px;line-height:1.55\">{corpo}</td></tr>");
        if (mostrarBotao)
            sb.Append($"<tr><td class=\"lt-pad\" style=\"padding:8px 28px 24px\">{Botao("Ver a minha encomenda", link)}</td></tr>");
        // Rodapé
        sb.Append($"<tr><td class=\"lt-pad\" style=\"padding:22px 28px 8px;border-top:1px solid {Linha};background:#FAFAFA\">")
          .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr>")
          .Append($"<td valign=\"top\" style=\"font-size:13px;line-height:1.55;color:#3F3F46\"><b style=\"font-size:14px;color:{Texto}\">LopesTech</b><br>")
          .Append("Reparação de telemóveis, computadores e consolas<br>")
          .Append($"<span style=\"color:{Cinza}\">Viseu · loja online com envio para todo o país</span><br>")
          .Append($"<a href=\"https://wa.me/351920182332\" style=\"color:{Texto};text-decoration:none;font-weight:600\">920 182 332</a>")
          .Append($" <span style=\"color:{Cinza}\">(WhatsApp)</span><br>")
          .Append($"<a href=\"mailto:{ResponderPara}\" style=\"color:{Azul};text-decoration:none\">{ResponderPara}</a></td></tr>")
          .Append("<tr><td style=\"padding-top:14px\">");
        foreach (var (icone, url, nome) in Redes)
            sb.Append($"<a href=\"{url}\" title=\"{nome}\" style=\"display:inline-block;margin:0 8px 0 0;text-decoration:none\">")
              .Append($"<img src=\"{Site}/assets/email/{icone}.png\" width=\"32\" height=\"32\" alt=\"{nome}\" style=\"display:block;width:32px;height:32px;border:0\"></a>");
        sb.Append("</td></tr></table></td></tr>")
          .Append($"<tr><td class=\"lt-pad\" style=\"padding:10px 28px 20px;background:#FAFAFA;border-radius:0 0 14px 14px;font-size:11.5px;line-height:1.5;color:#A1A1AA\">")
          .Append($"Recebeste este email por causa da encomenda {e.Referencia} em lopestech.pt. Dúvidas? Responde a este email.")
          .Append("</td></tr></table></td></tr></table></body></html>");
        var txt = texto + "\n\n—\nLopesTech · Viseu · WhatsApp 920 182 332 · lopestech.pt/loja";
        return new EmailEncomenda(assunto, sb.ToString(), txt);
    }

    /// <summary>Cinco passos: feitos a azul com visto, o atual em destaque, os seguintes a cinzento.</summary>
    private static string LinhaTemporal(int atual)
    {
        var sb = new StringBuilder("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 14px;table-layout:fixed\"><tr>");
        for (var i = 0; i < Passos.Length; i++)
        {
            var feito = i <= atual;
            var cor = feito ? Azul : "#D4D4D8";
            var marca = i < atual ? "&#10003;" : (i + 1).ToString(CultureInfo.InvariantCulture);
            var fundo = i == atual ? Azul : feito ? "#DBEAFE" : "#FFFFFF";
            var corMarca = i == atual ? "#FFFFFF" : feito ? Azul : "#A1A1AA";
            sb.Append("<td align=\"center\" valign=\"top\" style=\"padding:0 2px\">")
              .Append($"<div style=\"height:4px;background:{cor};border-radius:2px;margin:0 0 8px\"></div>")
              .Append($"<div style=\"width:26px;height:26px;line-height:26px;margin:0 auto;border-radius:13px;border:2px solid {cor};background:{fundo};color:{corMarca};font-size:12px;font-weight:700\">{marca}</div>")
              .Append($"<div style=\"margin-top:6px;font-size:11px;line-height:1.3;color:{(i == atual ? Texto : Cinza)};{(i == atual ? "font-weight:700" : "")}\">{Passos[i]}</div>")
              .Append("</td>");
        }
        return sb.Append("</tr></table>").ToString();
    }

    private static string Resumo(EncomendaLoja e)
    {
        var sb = new StringBuilder($"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:14px 0 6px;font-size:14px;border-top:1px solid {Linha}\">");
        foreach (var l in e.Linhas)
            sb.Append($"<tr><td style=\"padding:10px 8px 10px 0;border-bottom:1px solid {Linha}\">")
              .Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\"><tr>")
              .Append($"<td valign=\"middle\" style=\"padding-right:12px\"><img src=\"{Miniatura(l.Slug)}\" width=\"56\" height=\"56\" alt=\"\" style=\"display:block;width:56px;height:56px;border:1px solid {Linha};border-radius:8px\"></td>")
              .Append($"<td valign=\"middle\" style=\"font-size:14px;line-height:1.4\">{H(l.Titulo)}<br><span style=\"color:{Cinza};font-size:12.5px\">Quantidade: {l.Quantidade}</span></td>")
              .Append("</tr></table></td>")
              .Append($"<td align=\"right\" valign=\"middle\" style=\"padding:10px 0;border-bottom:1px solid {Linha};white-space:nowrap\">{Eur(l.PrecoUnitarioCents * l.Quantidade / 100m)}</td></tr>");
        void Fila(string a, string b, string estilo = "") =>
            sb.Append($"<tr><td style=\"padding:5px 8px 5px 0;color:{Cinza};{estilo}\">{a}</td><td align=\"right\" style=\"padding:5px 0;white-space:nowrap;{estilo}\">{b}</td></tr>");
        Fila("Subtotal", Eur(e.SubtotalCents / 100m));
        if (e.DescontoCents > 0)
            Fila($"Desconto{(e.CodigoDesconto is null ? "" : $" ({H(e.CodigoDesconto)})")}", $"<span style=\"color:#15803D\">−{Eur(e.DescontoCents / 100m)}</span>");
        Fila($"Envio {H(e.Transportadora)}", Eur(e.PortesCents / 100m));
        sb.Append($"<tr><td style=\"padding:10px 8px 4px 0;font-weight:700;font-size:16px;color:{Texto}\">Total pago</td>")
          .Append($"<td align=\"right\" style=\"padding:10px 0 4px;font-weight:700;font-size:16px;white-space:nowrap\">{Eur(e.TotalCents / 100m)}</td></tr>");
        sb.Append($"<tr><td colspan=\"2\" style=\"padding:0 0 4px;font-size:12px;color:{Cinza}\">IVA incluído</td></tr>");
        return sb.Append("</table>").ToString();
    }

    /// <summary>Duas colunas: morada de entrega | faturação e pagamento (no telemóvel ficam uma por baixo da outra).</summary>
    private static string Entrega(EncomendaLoja e)
    {
        var metodo = e.MetodoPagamento switch { "mbway" => "MB WAY", "mb" => "Multibanco", null => null, _ => "Cartão / Apple Pay / Google Pay" };
        string Titulo(string t) => $"<p style=\"margin:0 0 4px;font-size:12px;letter-spacing:.4px;text-transform:uppercase;color:{Cinza}\">{t}</p>";
        var entrega = Titulo("Entrega")
            + $"<p style=\"margin:0;font-size:14px;line-height:1.5\">{H(e.Nome)}<br>{H(e.Morada)}<br>{H(e.CodigoPostal)} {H(e.Localidade)}<br>"
            + $"<span style=\"color:{Cinza}\">{H(e.Transportadora)} · dia útil seguinte ao envio</span></p>";
        var fatura = Titulo("Faturação")
            + $"<p style=\"margin:0;font-size:14px;line-height:1.5\">{H(e.FaturacaoNome ?? e.Nome)}<br>"
            + (e.FaturacaoMorada is null ? "" : $"{H(e.FaturacaoMorada)}<br>{H(e.FaturacaoCodigoPostal)} {H(e.FaturacaoLocalidade)}<br>")
            + $"{(e.Nif is null ? "Consumidor final" : $"NIF {H(e.Nif)}")}"
            + (metodo is null ? "" : $"<br><span style=\"color:{Cinza}\">Pagamento: {metodo}</span>") + "</p>";
        return $"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:16px 0 6px;background:#F8FAFC;border:1px solid {Linha};border-radius:10px\"><tr>"
            + $"<td class=\"lt-col\" valign=\"top\" width=\"50%\" style=\"padding:14px 16px\">{entrega}</td>"
            + $"<td class=\"lt-col lt-col2\" valign=\"top\" width=\"50%\" style=\"padding:14px 16px;border-left:1px solid {Linha}\">{fatura}</td></tr></table>";
    }

    private static string Miniatura(string slug) => $"{Site}/assets/loja/{Uri.EscapeDataString(slug)}/1-email.jpg";

    private static string Caixa(string linhas)
        => $"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:12px 0;background:#F8FAFC;border:1px solid {Linha};border-radius:10px\">"
           + $"<tr><td style=\"padding:14px 18px\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"font-size:14px\">{linhas}</table></td></tr></table>";

    private static string Botao(string texto, string url, bool secundario = false)
        => secundario
            ? $"<a href=\"{H(url)}\" style=\"display:inline-block;padding:10px 18px;border-radius:9px;border:1px solid {Azul};color:{Azul};font-weight:600;font-size:14px;text-decoration:none\">{H(texto)}</a>"
            : $"<a class=\"lt-btn\" href=\"{H(url)}\" style=\"display:inline-block;padding:13px 22px;border-radius:10px;background:{Azul};color:#FFFFFF;font-weight:600;font-size:15px;text-decoration:none\">{H(texto)}</a>";

    private static string Paragrafo(string html, string? cor = null) => $"<p style=\"margin:0 0 12px;{(cor is null ? "" : $"color:{cor};font-size:14px")}\">{html}</p>";

    private static string ResumoTexto(EncomendaLoja e)
    {
        var sb = new StringBuilder();
        foreach (var l in e.Linhas) sb.Append($"  {l.Quantidade}× {l.Titulo} — {Eur(l.PrecoUnitarioCents * l.Quantidade / 100m)}\n");
        if (e.DescontoCents > 0) sb.Append($"  Desconto{(e.CodigoDesconto is null ? "" : $" ({e.CodigoDesconto})")} — −{Eur(e.DescontoCents / 100m)}\n");
        sb.Append($"  Envio {e.Transportadora} — {Eur(e.PortesCents / 100m)}\n  Total pago — {Eur(e.TotalCents / 100m)} (IVA incluído)\n");
        return sb.ToString();
    }

    private static string Nome(EncomendaLoja e) => H(e.Nome.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? e.Nome);
    private static string Eur(decimal v) => v.ToString("#,##0.00", Pt) + " €";
    private static string H(string s) => WebUtility.HtmlEncode(s);
}
