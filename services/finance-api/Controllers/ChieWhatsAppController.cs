using Financas.Contracts;
using Financas.MicroServices.IaWhatsApp;
using Financas.Services.Nexo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Financas.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = DadosWhatsAppAuthenticationHandler.EsquemaChie)]
[Route("api/agent/chat")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ChieWhatsAppController(
    IOptions<DadosWhatsAppOptions> options, ConversaNexoService conversa, SintetizadorChie sintetizador) : ControllerBase
{
    // O Baileys encaminha mensagens de até 4096 caracteres nesse contrato.
    private const int LimiteMensagem = 4096;

    [HttpPost]
    [RequestSizeLimit(64_000)]
    public async Task<ActionResult<RespostaChieWhatsApp>> Enviar(PerguntaChieWhatsApp request, CancellationToken ct)
    {
        var texto = request.Message?.Trim();
        if (string.IsNullOrWhiteSpace(request.UserId) || string.IsNullOrEmpty(texto) || texto.Length > LimiteMensagem ||
            request.MessageId?.Length > 128)
            return Problem(statusCode: 400, title: "Informe o remetente e uma mensagem com até 4096 caracteres.");

        return await ResponderAsync(request.UserId, request.MessageId, new EntradaChie(texto), ct);
    }

    [HttpPost("audio")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(AudioChie.LimiteRequisicao)]
    [RequestFormLimits(MultipartBodyLengthLimit = AudioChie.LimiteRequisicao)]
    public async Task<ActionResult<RespostaChieWhatsApp>> EnviarAudio(
        [FromForm] string? userId, [FromForm] string? messageId, IFormFile? audio, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId) || messageId?.Length > 128)
            return Problem(statusCode: 400, title: "Informe o remetente e o áudio da mensagem.");

        try
        {
            var arquivo = await AudioChie.LerAsync(audio, whatsapp: true, ct);
            return await ResponderAsync(userId, messageId, new EntradaChie(arquivo), ct);
        }
        catch (ChieAudioInvalidoException erro)
        {
            return Problem(statusCode: erro.StatusCode, title: erro.Message);
        }
    }

    private async Task<ActionResult<RespostaChieWhatsApp>> ResponderAsync(
        string userId, string? messageId, EntradaChie entrada, CancellationToken ct)
    {
        if (options.Value.ResolverUsuario(userId) is not { } usuarioId)
            return Ok(new RespostaChieWhatsApp(
                "Para consultar suas finanças com a Chie, vincule este número à sua conta do Finanças."));

        var chaveMensagem = string.IsNullOrWhiteSpace(messageId) ? null : $"{userId}:{messageId}";
        try
        {
            var resposta = await conversa.ResponderWhatsAppAsync(usuarioId, entrada, chaveMensagem, LimiteMensagem, ct);
            if (resposta is null)
                return Problem(statusCode: 409, title: "A conversa mudou. Envie a pergunta novamente.");

            var audio = entrada.Audio is null ? null : await TentarAudioAsync(usuarioId, resposta, ct);
            return Ok(new RespostaChieWhatsApp(ApresentacaoChie.ParaWhatsApp(resposta), audio));
        }
        catch (ChieLimiteDeMensagensException erro)
        {
            return Problem(statusCode: 429, title: erro.Message);
        }
        catch (NexoIndisponivelException)
        {
            return Problem(statusCode: 503, title: "A Chie está temporariamente indisponível. Tente novamente em instantes.");
        }
    }

    private async Task<string?> TentarAudioAsync(Guid usuarioId, MensagemNexo resposta, CancellationToken ct)
    {
        try
        {
            var audio = await sintetizador.SintetizarAsync(usuarioId, ApresentacaoChie.ParaFala(resposta), ct);
            return Convert.ToBase64String(audio);
        }
        catch (NexoIndisponivelException)
        {
            return null;
        }
    }
}
