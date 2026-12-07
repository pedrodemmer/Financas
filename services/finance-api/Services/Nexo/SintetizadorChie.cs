using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Financas.Services.Nexo;

public sealed class ElevenLabsOptions
{
    public string? ApiKey { get; set; }
    public string? VoiceId { get; set; }
}

public sealed class SintetizadorChie(
    IHttpClientFactory clientes, IOptions<ElevenLabsOptions> options, ILogger<SintetizadorChie> logger)
{
    internal const string Cliente = "ElevenLabs";
    internal const string TipoAudio = "audio/mpeg";
    private const int LimiteCache = 32 * 1024 * 1024;
    private const string Indisponivel = "A síntese de voz da Chie está temporariamente indisponível.";

    private readonly ConcurrentDictionary<string, byte[]> _cache = new();
    private readonly SemaphoreSlim[] _travas = Enumerable.Range(0, 16).Select(_ => new SemaphoreSlim(1)).ToArray();
    private readonly Lock _limiteCache = new();
    private int _bytesCache;

    internal async Task<byte[]> SintetizarAsync(Guid usuarioId, string spokenText, CancellationToken ct)
    {
        var config = options.Value;
        if (string.IsNullOrWhiteSpace(config.ApiKey) || string.IsNullOrWhiteSpace(config.VoiceId))
            throw new NexoIndisponivelException("A voz da Chie precisa de uma chave e uma voz configuradas no ElevenLabs.");

        var voz = config.VoiceId.Trim();
        var texto = ApresentacaoChie.LimparFala(spokenText);
        if (texto.Length == 0)
            throw new NexoIndisponivelException("Esta resposta não tem texto para ler em voz alta.");

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{usuarioId:N}\n{voz}\n{texto}"));
        var chave = Convert.ToHexString(hash);
        if (_cache.TryGetValue(chave, out var audio))
            return audio;

        var trava = _travas[hash[0] % _travas.Length];
        await trava.WaitAsync(ct);
        try
        {
            if (_cache.TryGetValue(chave, out audio))
                return audio;

            audio = await GerarAsync(voz, texto, config.ApiKey.Trim(), ct);
            lock (_limiteCache)
            {
                if (_bytesCache + audio.Length > LimiteCache)
                {
                    _cache.Clear();
                    _bytesCache = 0;
                }
                _cache[chave] = audio;
                _bytesCache += audio.Length;
            }
            return audio;
        }
        finally
        {
            trava.Release();
        }
    }

    private async Task<byte[]> GerarAsync(string voz, string texto, string chaveApi, CancellationToken ct)
    {
        using var http = clientes.CreateClient(Cliente);
        var url = $"https://api.elevenlabs.io/v1/text-to-speech/{Uri.EscapeDataString(voz)}?output_format=mp3_44100_128";
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new
            {
                text = texto,
                model_id = "eleven_flash_v2_5",
                language_code = "pt",
                voice_settings = new { stability = 0.50, similarity_boost = 0.75, style = 0.25 }
            })
        };

        try
        {
            request.Headers.Add("xi-api-key", chaveApi);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(TipoAudio));
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("O ElevenLabs retornou HTTP {StatusCode} na síntese da Chie.", (int)response.StatusCode);
                throw new NexoIndisponivelException(Indisponivel);
            }

            var audio = await response.Content.ReadAsByteArrayAsync(ct);
            if (audio.Length == 0 || response.Content.Headers.ContentType?.MediaType != TipoAudio)
                throw new NexoIndisponivelException(Indisponivel);

            return audio;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new NexoIndisponivelException("A síntese de voz da Chie demorou mais que o esperado.");
        }
        catch (Exception erro) when (erro is HttpRequestException or IOException or FormatException)
        {
            logger.LogWarning("Falha na síntese de voz da Chie ({Tipo}).", erro.GetType().Name);
            throw new NexoIndisponivelException(Indisponivel);
        }
    }
}
