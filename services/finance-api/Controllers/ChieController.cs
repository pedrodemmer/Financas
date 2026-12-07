using Financas.Contracts;
using Financas.Services.Nexo;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Financas.Controllers;

[ApiController]
[Authorize(Policy = "UsuarioAutenticado")]
[Route("api/chie")]
[Route("api/nexo")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Produces("application/json")]
public sealed class ChieController(ConversaNexoService conversa, SintetizadorChie sintetizador) : ControllerBase
{
    [HttpGet("conversa")]
    public async Task<ActionResult<ConversaNexoResponse>> Obter(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirst("sub")?.Value, out var usuarioId) || usuarioId == Guid.Empty)
            return Forbid();
        return Ok(await conversa.ObterAsync(usuarioId, ct));
    }

    [HttpPost("mensagens")]
    [RequestSizeLimit(12_000)]
    public async Task<ActionResult<ConversaNexoResponse>> Enviar(EnviarMensagemNexoRequest request, CancellationToken ct)
    {
        var texto = request.Texto?.Trim();
        if (string.IsNullOrEmpty(texto) || texto.Length > ConversaNexoService.LimiteTexto)
            return Problem(statusCode: 400, title: $"Escreva uma pergunta com até {ConversaNexoService.LimiteTexto} caracteres.");
        return await AtualizarAsync(request.Revisao, new EntradaChie(texto), ct);
    }

    [HttpPost("mensagens/audio")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(AudioChie.LimiteRequisicao)]
    [RequestFormLimits(MultipartBodyLengthLimit = AudioChie.LimiteRequisicao)]
    public async Task<ActionResult<ConversaNexoResponse>> EnviarAudio(
        [FromForm] Guid? revisao, IFormFile? audio, CancellationToken ct)
    {
        try
        {
            var arquivo = await AudioChie.LerAsync(audio, whatsapp: false, ct);
            return await AtualizarAsync(revisao, new EntradaChie(arquivo), ct);
        }
        catch (ChieAudioInvalidoException erro)
        {
            return Problem(statusCode: erro.StatusCode, title: erro.Message);
        }
    }

    [HttpPost("conversa/audio")]
    [RequestSizeLimit(1024)]
    [Produces(SintetizadorChie.TipoAudio, "application/json")]
    public async Task<IActionResult> Ouvir(OuvirRespostaChieRequest request, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirst("sub")?.Value, out var usuarioId) || usuarioId == Guid.Empty)
            return Forbid();
        if (request.Revisao is null || request.Indice is null)
            return Problem(statusCode: 400, title: "Selecione uma resposta da conversa para ouvir.");

        var atual = await conversa.ObterAsync(usuarioId, ct);
        if (atual.Revisao != request.Revisao)
            return Problem(statusCode: 409, title: "A conversa mudou. Atualize o histórico e tente novamente.");

        var indice = request.Indice.Value;
        if (indice < 0 || indice >= atual.Mensagens.Count || atual.Mensagens[indice].Autor != "nexo")
            return Problem(statusCode: 404, title: "Resposta da Chie não encontrada.");

        try
        {
            var mensagem = atual.Mensagens[indice];
            var spokenText = ApresentacaoChie.ParaFala(mensagem);
            var audio = await sintetizador.SintetizarAsync(usuarioId, spokenText, ct);
            if (request.IncluirTextos)
                return new JsonResult(new AudioRespostaChie(ApresentacaoChie.ParaTela(mensagem), spokenText, Convert.ToBase64String(audio)));

            return File(audio, SintetizadorChie.TipoAudio);
        }
        catch (NexoIndisponivelException erro)
        {
            return Problem(statusCode: 503, title: erro.Message);
        }
    }

    [HttpPost("conversa/nova")]
    [RequestSizeLimit(1024)]
    public Task<ActionResult<ConversaNexoResponse>> NovaConversa(NovaConversaNexoRequest request, CancellationToken ct) =>
        AtualizarAsync(request.Revisao, null, ct);

    private async Task<ActionResult<ConversaNexoResponse>> AtualizarAsync(Guid? revisao, EntradaChie? entrada, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirst("sub")?.Value, out var usuarioId) || usuarioId == Guid.Empty)
            return Forbid();
        if (revisao is null)
            return Problem(statusCode: 400, title: "Carregue a conversa antes de continuar.");

        try
        {
            var resultado = await conversa.AtualizarAsync(usuarioId, revisao.Value, entrada, ct);
            if (resultado is null)
                return Problem(statusCode: 409, title: "A conversa mudou. Atualize o histórico e tente novamente.");
            return Ok(resultado);
        }
        catch (ChieLimiteDeMensagensException erro)
        {
            return Problem(statusCode: 429, title: erro.Message);
        }
        catch (NexoIndisponivelException erro)
        {
            return Problem(statusCode: 503, title: erro.Message);
        }
    }
}
