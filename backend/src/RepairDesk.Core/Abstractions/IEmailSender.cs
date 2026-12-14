namespace RepairDesk.Core.Abstractions;

/// <summary>
/// Envio de emails transacionais (reset de palavra-passe, etc.).
/// Implementação em produção: Resend. Sem configuração, cai num sender que só regista em log.
/// </summary>
public interface IEmailSender
{
    /// <summary>False quando não há provider configurado — o email não sai do servidor.</summary>
    bool IsConfigured { get; }

    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

/// <param name="Anexos">14/12: ficheiros anexados (ex.: PDF da fatura). Null = sem anexos.</param>
/// <param name="ResponderPara">14/12: «Reply-To» (ex.: o email da empresa) — o cliente responde ao dono, não ao no-reply.</param>
/// <param name="NomeRemetente">14/12: nome que o destinatário vê (ex.: «LopesTech») em vez do nome configurado
/// («Mender») — o endereço continua o configurado (domínio verificado).</param>
public sealed record EmailMessage(string To, string Subject, string Html, string Text,
    IReadOnlyList<EmailAnexo>? Anexos = null, string? ResponderPara = null, string? NomeRemetente = null);

public sealed record EmailAnexo(string Nome, byte[] Conteudo);
