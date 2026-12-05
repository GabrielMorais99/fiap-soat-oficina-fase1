using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Logging;
using Oficina.Aplicacao;
using Oficina.Dominio;

namespace Oficina.Infraestrutura;

public sealed record ConfiguracaoSmtp(string Host, int Porta, string Remetente, string? Usuario, string? Senha, bool Ssl);

/// <summary>Envia o aviso de mudança de status por e-mail (SMTP). No desenvolvimento, o Mailpit recebe as mensagens.</summary>
public sealed class NotificadorEmail(ConfiguracaoSmtp config, ILogger<NotificadorEmail> log) : INotificadorStatus
{
    public async Task Notificar(NotificacaoStatus aviso, CancellationToken ct)
    {
        try
        {
            using var smtp = new SmtpClient(config.Host, config.Porta) { EnableSsl = config.Ssl };
            if (!string.IsNullOrEmpty(config.Usuario))
                smtp.Credentials = new NetworkCredential(config.Usuario, config.Senha);

            using var mensagem = new MailMessage(config.Remetente, aviso.Destinatario)
            {
                Subject = $"Sua ordem de serviço agora está: {Descrever(aviso.Status)}",
                Body = $"""
                    Olá, {aviso.NomeCliente}.

                    A ordem de serviço {aviso.OrdemId} mudou para "{Descrever(aviso.Status)}" em {aviso.Em:dd/MM/yyyy HH:mm} (UTC).

                    Use o código de acompanhamento recebido na abertura para consultar os detalhes.
                    """
            };
            await smtp.SendMailAsync(mensagem, ct);
            log.LogInformation("Aviso de status {Status} enviado para a OS {OrdemId}", aviso.Status, aviso.OrdemId);
        }
        catch (Exception e) when (e is SmtpException or InvalidOperationException or IOException)
        {
            log.LogWarning(e, "Falha ao enviar aviso de status da OS {OrdemId}", aviso.OrdemId);
        }
    }

    public static string Descrever(StatusOrdem status) => status switch
    {
        StatusOrdem.Recebida => "Recebida",
        StatusOrdem.EmDiagnostico => "Em diagnóstico",
        StatusOrdem.AguardandoAprovacao => "Aguardando aprovação",
        StatusOrdem.EmExecucao => "Em execução",
        StatusOrdem.Finalizada => "Finalizada",
        StatusOrdem.Entregue => "Entregue",
        _ => status.ToString()
    };
}

/// <summary>Usado quando nenhum SMTP foi configurado: só registra o aviso no log.</summary>
public sealed class NotificadorSomenteLog(ILogger<NotificadorSomenteLog> log) : INotificadorStatus
{
    public Task Notificar(NotificacaoStatus aviso, CancellationToken ct)
    {
        log.LogInformation("SMTP não configurado. OS {OrdemId} mudou para {Status}", aviso.OrdemId, aviso.Status);
        return Task.CompletedTask;
    }
}
