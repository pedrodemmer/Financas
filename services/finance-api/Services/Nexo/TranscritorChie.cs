using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Financas.Services.Nexo;

public sealed class TranscritorChie(HttpClient http, IOptions<GroqOptions> groq, ILogger<TranscritorChie> logger)
{
    private static readonly Uri Endpoint = new("https://api.groq.com/openai/v1/audio/transcriptions");
    private const string Indisponivel = "A transcrição da Chie está temporariamente indisponível. Tente novamente.";

    internal async Task<string> TranscreverAsync(AudioChie audio, int limiteTexto, CancellationToken ct)
    {
        var chave = groq.Value.ApiKey;
        if (string.IsNullOrWhiteSpace(chave))
            throw new NexoIndisponivelException("A transcrição da Chie precisa da configuração do Groq.");

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", chave.Trim());
        var form = new MultipartFormDataContent();
        request.Content = form;
        var arquivo = new StreamContent(audio.Arquivo.OpenReadStream());
        arquivo.Headers.ContentType = new MediaTypeHeaderValue(audio.Tipo);
        form.Add(arquivo, "file", "audio" + audio.Extensao);
        form.Add(new StringContent("whisper-large-v3-turbo"), "model");
        form.Add(new StringContent("pt"), "language");
        form.Add(new StringContent("json"), "response_format");

        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("O Groq retornou HTTP {StatusCode} na transcrição da Chie.", (int)response.StatusCode);
                if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge)
                    throw new ChieAudioInvalidoException("O áudio deve ter até 25 MB.", StatusCodes.Status413PayloadTooLarge);
                if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
                    throw new ChieAudioInvalidoException("A Chie não conseguiu ler o áudio. Tente gravar novamente.",
                        StatusCodes.Status422UnprocessableEntity);
                throw new NexoIndisponivelException(Indisponivel);
            }

            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (!json.RootElement.TryGetProperty("text", out var campo) || campo.ValueKind != JsonValueKind.String)
                throw new JsonException();
            var texto = campo.GetString()?.Trim();
            if (string.IsNullOrEmpty(texto))
                throw new ChieAudioInvalidoException("A Chie não encontrou fala no áudio. Tente gravar novamente.",
                    StatusCodes.Status422UnprocessableEntity);
            if (texto.Length > limiteTexto)
                throw new ChieAudioInvalidoException($"Grave uma pergunta mais curta. O limite é de {limiteTexto} caracteres.",
                    StatusCodes.Status422UnprocessableEntity);
            return texto;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new NexoIndisponivelException("A transcrição da Chie levou mais tempo que o esperado. Tente novamente.");
        }
        catch (Exception erro) when (erro is HttpRequestException or IOException or JsonException or InvalidOperationException)
        {
            logger.LogWarning("Falha na chamada de transcrição da Chie ({Tipo}).", erro.GetType().Name);
            throw new NexoIndisponivelException(Indisponivel);
        }
    }
}
