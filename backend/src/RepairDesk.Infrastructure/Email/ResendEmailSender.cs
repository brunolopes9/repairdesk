using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using RepairDesk.Core.Abstractions;

namespace RepairDesk.Infrastructure.Email;

/// <summary>
/// Envia emails pela API HTTP do Resend (https://resend.com/docs/api-reference/emails/send-email).
/// Sem API key configurada não envia nada e regista um aviso — nunca rebenta o pedido do utilizador.
/// </summary>
public sealed class ResendEmailSender : IEmailSender
{
    private const string Endpoint = "https://api.resend.com/emails";

    private readonly HttpClient _http;
    private readonly EmailOptions _options;
    private readonly ILogger<ResendEmailSender> _log;

    public ResendEmailSender(HttpClient http, EmailOptions options, ILogger<ResendEmailSender> log)
    {
        _http = http;
        _options = options;
        _log = log;
    }

    public bool IsConfigured => _options.IsConfigured;

    /// <summary>«Mender &lt;no-reply@x&gt;» + «LopesTech» → «LopesTech &lt;no-reply@x&gt;».</summary>
    public static string Remetente(string configurado, string? nome)
    {
        if (string.IsNullOrWhiteSpace(nome)) return configurado;
        var i = configurado.IndexOf('<');
        var endereco = i >= 0 ? configurado[(i + 1)..].TrimEnd('>', ' ') : configurado.Trim();
        var limpo = new string(nome.Where(c => c is not ('<' or '>' or '"' or '\r' or '\n')).ToArray()).Trim();
        return $"{limpo} <{endereco}>";
    }

    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            _log.LogWarning("Email não configurado (Email:From / Email:ResendApiKey) — email '{Subject}' não enviado.", message.Subject);
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = JsonContent.Create(new Dictionary<string, object?>
            {
                ["from"] = Remetente(_options.From, message.NomeRemetente),
                ["to"] = new[] { message.To },
                ["subject"] = message.Subject,
                ["html"] = message.Html,
                ["text"] = message.Text,
                ["reply_to"] = string.IsNullOrWhiteSpace(message.ResponderPara) ? null : message.ResponderPara,
                ["attachments"] = message.Anexos is { Count: > 0 } a
                    ? a.Select(x => new { filename = x.Nome, content = Convert.ToBase64String(x.Conteudo) }).ToArray()
                    : null,
            }.Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value)),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ResendApiKey);

        using var response = await _http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            _log.LogError("Resend rejeitou o email '{Subject}': {Status} {Body}", message.Subject, (int)response.StatusCode, body);
            throw new InvalidOperationException($"Envio de email falhou ({(int)response.StatusCode}).");
        }
    }
}
