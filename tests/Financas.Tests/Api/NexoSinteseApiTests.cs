using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Financas.Contracts;
using Financas.Models;

namespace Financas.Tests.Api;

public partial class NexoApiTests
{
    private const string RotaSintese = "/api/chie/conversa/audio";
    private const string ChaveElevenLabs = "elevenlabs-chave-ficticia";
    private const string VozElevenLabs = "voz-br-de-teste";

    [Fact]
    public async Task Sintese_web_limpa_o_texto_valida_a_revisao_e_reaproveita_o_mp3_por_conta()
    {
        var revisao = Guid.NewGuid();
        var revisaoOutro = Guid.NewGuid();
        var historico = JsonSerializer.Serialize(new[]
        {
            new
            {
                pergunta = "Quanto gastei?",
                resposta = new MensagemNexo("nexo", "## **Resumo**",
                    [new BlocoNexo("dados", "Compras", ["• **Mercado** · R$ 29,90"])]),
                contexto = "consulta de gastos"
            }
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var elevenLabs = new ElevenLabsSimulado();
        using var factory = CriarFactory(elevenLabs: elevenLabs);
        using var anonimo = factory.CreateClient();
        using var web = CriarCliente(factory, Usuario.ToString());
        using var outro = CriarCliente(factory, OutroUsuario.ToString());
        Semear(factory,
            new ConversaNexo { UsuarioId = Usuario, Revisao = revisao, Historico = historico },
            new ConversaNexo { UsuarioId = OutroUsuario, Revisao = revisaoOutro, Historico = historico });

        var selecao = new { revisao, indice = 1 };
        using var semToken = await anonimo.PostAsJsonAsync(RotaSintese, selecao);
        using var deOutraConta = await outro.PostAsJsonAsync(RotaSintese, selecao);
        using var pergunta = await web.PostAsJsonAsync(RotaSintese, new { revisao, indice = 0 });
        semToken.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        deOutraConta.StatusCode.Should().Be(HttpStatusCode.Conflict);
        pergunta.StatusCode.Should().Be(HttpStatusCode.NotFound);
        elevenLabs.Textos.Should().BeEmpty();

        var audios = await Task.WhenAll(web.PostAsJsonAsync(RotaSintese, selecao), web.PostAsJsonAsync(RotaSintese, selecao));
        using var primeira = audios[0];
        using var repetida = audios[1];
        using var outroAudio = await outro.PostAsJsonAsync(RotaSintese, new { revisao = revisaoOutro, indice = 1 });

        foreach (var audio in audios.Append(outroAudio))
        {
            audio.StatusCode.Should().Be(HttpStatusCode.OK);
            audio.Content.Headers.ContentType!.MediaType.Should().Be("audio/mpeg");
            audio.Headers.CacheControl!.NoStore.Should().BeTrue();
            (await audio.Content.ReadAsByteArrayAsync()).Should().Equal(ElevenLabsSimulado.Mp3);
        }
        elevenLabs.Textos.Should().Equal("Resumo. Compras. Mercado, R$ 29,90.", "Resumo. Compras. Mercado, R$ 29,90.");
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.TooManyRequests, false)]
    public async Task Sintese_do_WhatsApp_entrega_mp3_quando_disponivel_e_preserva_o_texto(
        HttpStatusCode status, bool audioDisponivel)
    {
        var bytes = "OggS voz"u8.ToArray();
        using var whisper = new WhisperSimulado("audio/ogg", bytes);
        using var modelo = new ModeloSimulado(Concluir("saudacao"));
        using var elevenLabs = new ElevenLabsSimulado(status);
        using var factory = CriarFactory(modelo, whisper: whisper, elevenLabs: elevenLabs);
        using var whatsapp = factory.CreateClient();
        using var web = CriarCliente(factory, Usuario.ToString());
        whatsapp.DefaultRequestHeaders.Authorization = new("Bearer", ChaveWhatsApp);

        using var primeira = await EnviarOgg();
        using var segunda = await EnviarOgg();
        foreach (var resultado in new[] { primeira, segunda })
        {
            resultado.StatusCode.Should().Be(HttpStatusCode.OK);
            using var json = JsonDocument.Parse(await resultado.Content.ReadAsStringAsync());
            json.RootElement.GetProperty("reply").GetString().Should().Contain("Sou a Chie");
            json.RootElement.TryGetProperty("audioBase64", out var audio).Should().Be(audioDisponivel);
            if (audioDisponivel)
                Convert.FromBase64String(audio.GetString()!).Should().Equal(ElevenLabsSimulado.Mp3);
        }

        var conversa = (await web.GetFromJsonAsync<ConversaNexoResponse>("/api/chie/conversa"))!;
        conversa.Mensagens.Should().HaveCount(2);
        if (audioDisponivel)
        {
            using var audioWeb = await web.PostAsJsonAsync(RotaSintese, new { conversa.Revisao, indice = 1 });
            audioWeb.StatusCode.Should().Be(HttpStatusCode.OK);
            (await audioWeb.Content.ReadAsByteArrayAsync()).Should().Equal(ElevenLabsSimulado.Mp3);
        }

        whisper.Chamadas.Should().Be(1);
        modelo.Requisicoes.Should().ContainSingle();
        elevenLabs.Textos.Should().HaveCount(audioDisponivel ? 1 : 2);

        async Task<HttpResponseMessage> EnviarOgg()
        {
            using var audio = CriarAudio("audio/ogg", bytes, ("userId", Telefone), ("messageId", "sintese-1"));
            return await whatsapp.PostAsync(RotaAudioWhatsApp, audio);
        }
    }

    private sealed class ElevenLabsSimulado(HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public static readonly byte[] Mp3 = "ID3 áudio simulado"u8.ToArray();
        public ConcurrentQueue<string> Textos { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            request.Method.Should().Be(HttpMethod.Post);
            request.RequestUri!.AbsoluteUri.Should().Be(
                $"https://api.elevenlabs.io/v1/text-to-speech/{VozElevenLabs}?output_format=mp3_44100_128");
            request.Headers.GetValues("xi-api-key").Should().Equal(ChaveElevenLabs);
            request.Headers.Accept.Should().ContainSingle(header => header.MediaType == "audio/mpeg");
            using var json = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(ct));
            json.RootElement.GetProperty("model_id").GetString().Should().Be("eleven_flash_v2_5");
            json.RootElement.GetProperty("language_code").GetString().Should().Be("pt");
            Textos.Enqueue(json.RootElement.GetProperty("text").GetString()!);

            var resposta = new HttpResponseMessage(status) { Content = new ByteArrayContent(Mp3) };
            resposta.Content.Headers.ContentType = new MediaTypeHeaderValue("audio/mpeg");
            return resposta;
        }
    }
}
