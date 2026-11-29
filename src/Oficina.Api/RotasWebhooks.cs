using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Oficina.Aplicacao;
using Oficina.Dominio;

namespace Oficina.Api;

/// <summary>
/// Recebe notificações de sistemas externos (aplicativo do cliente, WhatsApp, provedor de e-mail).
/// O remetente assina o corpo com HMAC-SHA256 usando o segredo compartilhado e envia
/// o resultado em hexadecimal no cabeçalho <c>X-Assinatura</c>.
/// </summary>
public static class RotasWebhooks
{
    public const string CabecalhoAssinatura = "X-Assinatura";
    private const int TamanhoMaximoCorpo = 16 * 1024;

    public static void MapWebhooks(this WebApplication app)
    {
        app.MapPost("/api/webhooks/orcamentos", async (HttpRequest request, SegredoWebhook segredo, Ordens ordens,
            IOptions<JsonOptions> json, CancellationToken ct) =>
        {
            if (request.ContentLength is > TamanhoMaximoCorpo)
                throw new EntradaInvalida("Corpo da notificação muito grande.");

            using var memoria = new MemoryStream();
            await request.Body.CopyToAsync(memoria, ct);
            var corpo = memoria.ToArray();
            if (corpo.Length > TamanhoMaximoCorpo) throw new EntradaInvalida("Corpo da notificação muito grande.");

            if (!segredo.Valida(corpo, request.Headers[CabecalhoAssinatura]))
                return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, detail: "Assinatura inválida.");

            NotificacaoOrcamento? entrada;
            try
            {
                entrada = JsonSerializer.Deserialize<NotificacaoOrcamento>(corpo, json.Value.SerializerOptions);
            }
            catch (JsonException)
            {
                throw new EntradaInvalida("Verifique o corpo da notificação.");
            }
            if (entrada is null) throw new EntradaInvalida("Verifique o corpo da notificação.");

            return Results.Ok(await ordens.ReceberNotificacaoOrcamento(entrada, ct));
        })
        .WithTags("Integrações")
        .WithSummary("Receber aprovação ou recusa de orçamento de um sistema externo")
        .WithDescription("Corpo: {\"ordemId\":\"<uuid>\",\"revisao\":1,\"aprovado\":true,\"origem\":\"app\"}. " +
            "Assine o corpo exato com HMAC-SHA256 e envie em X-Assinatura (hexadecimal). Reenvios da mesma decisão são aceitos.")
        .Accepts<NotificacaoOrcamento>("application/json")
        .Produces<StatusDaOrdem>()
        .ProducesProblem(StatusCodes.Status401Unauthorized);
    }
}

public sealed class SegredoWebhook
{
    private readonly byte[] chave;

    public SegredoWebhook(IConfiguration config)
    {
        chave = Encoding.UTF8.GetBytes(config["Webhook:Segredo"] ?? "");
        if (chave.Length < 32) throw new InvalidOperationException("Configure Webhook__Segredo (32 bytes).");
    }

    public string Assinar(byte[] corpo) => Convert.ToHexString(HMACSHA256.HashData(chave, corpo));

    public bool Valida(byte[] corpo, string? assinatura)
    {
        if (string.IsNullOrWhiteSpace(assinatura) || assinatura.Length != 64) return false;
        byte[] recebida;
        try { recebida = Convert.FromHexString(assinatura); }
        catch (FormatException) { return false; }
        return CryptographicOperations.FixedTimeEquals(recebida, HMACSHA256.HashData(chave, corpo));
    }
}
