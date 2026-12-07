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
    public async Task Resposta_e_audio_trocam_as_referencias_por_dados_e_usam_apenas_o_texto_falado_na_sintese()
    {
        var escolha = JsonSerializer.Serialize(new
        {
            tipo = "resultado",
            consultas = new[] { "c1" },
            displayText = "## Seu saldo\n\nVocê tem **[[c1:1]]** registrados.",
            spokenText = "Seu saldo hoje está em **[[c1:1]]**, considerando _tudo_ que você registrou. 🙂"
        });
        using var modelo = new ModeloSimulado(
            Chamar(Chamada("saldo", "consultar_movimentacoes", new
            {
                inicio = (string?)null, fim = (string?)null, detalhe = "saldo", categoria = (string?)null, busca = (string?)null
            })),
            Finalizar("```json\r\n" + escolha + "\r\n```"));
        using var elevenLabs = new ElevenLabsSimulado();
        using var factory = CriarFactory(modelo, elevenLabs: elevenLabs);
        using var web = CriarCliente(factory, Usuario.ToString());
        Semear(factory, Transacao(Usuario, 17044.50m, 12, 3, tipo: TipoTransacao.Receita));

        var conversa = await Enviar(web, "Qual é meu saldo?", Guid.Empty);
        var resposta = conversa.Mensagens.Last();
        resposta.DisplayText.Should().StartWith("## Seu saldo").And.Contain("R$").And.Contain("17.044,50").And.Contain("11/12/2026")
            .And.Contain("diferença entre receitas e despesas").And.NotContain("[[c1:1]]");
        resposta.SpokenText.Should().Be(
            "Seu saldo hoje está em dezessete mil e quarenta e quatro reais e cinquenta centavos, considerando tudo que você registrou.");
        var historico = await web.GetFromJsonAsync<ConversaNexoResponse>("/api/chie/conversa");
        historico!.Mensagens.Last().SpokenText.Should().Be(resposta.SpokenText);
        historico.Mensagens.Last().DisplayText.Should().Be(resposta.DisplayText);

        var mensagens = modelo.Requisicoes[1].GetProperty("messages");
        mensagens[0].GetProperty("content").GetString().Should().Contain("displayText").And.Contain("spokenText");
        using var dadosEnviados = JsonDocument.Parse(mensagens.EnumerateArray().Last().GetProperty("content").GetString()!);
        dadosEnviados.RootElement.GetProperty("resumoParaRedigir").GetString().Should().Be("Seu saldo hoje está em [[c1:1]].");
        dadosEnviados.RootElement.GetRawText().Should().NotContain("17.044,50");

        using var sintetizada = await web.PostAsJsonAsync(RotaSintese, new { conversa.Revisao, indice = 1, incluirTextos = true });
        sintetizada.StatusCode.Should().Be(HttpStatusCode.OK);
        sintetizada.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var audio = await sintetizada.Content.ReadFromJsonAsync<AudioRespostaChie>();
        audio!.DisplayText.Should().Be(resposta.DisplayText);
        audio.SpokenText.Should().Be(resposta.SpokenText);
        Convert.FromBase64String(audio.AudioBase64).Should().Equal(ElevenLabsSimulado.Mp3);
        elevenLabs.Textos.Should().ContainSingle().Which.Should().Be(resposta.SpokenText);
    }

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
                    [new BlocoNexo("dados", "Compras", ["• **Mercado** · R$ 29,90 · 03/12/2026"])]),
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
        const string fala = "Mercado, vinte e nove reais e noventa centavos, três de dezembro de dois mil e vinte e seis.";
        elevenLabs.Textos.Should().Equal(fala, fala);
    }

    [Theory]
    [InlineData("R$ 2.930,30", "dois mil novecentos e trinta reais e trinta centavos")]
    [InlineData("R$ 100,00", "cem reais")]
    [InlineData("R$ 1,05", "um real e cinco centavos")]
    [InlineData("R$1,01", "um real e um centavo")]
    [InlineData("R$\u00A01.000", "mil reais")]
    [InlineData("-R$ 1.200,01", "menos mil e duzentos reais e um centavo")]
    [InlineData("R$ -2,00", "menos dois reais")]
    [InlineData("15,5% em 03/12/2026", "quinze vírgula cinco por cento em três de dezembro de dois mil e vinte e seis")]
    public async Task Sintese_normaliza_os_numeros_da_fala_e_preserva_os_valores_na_tela(string entrada, string saida)
    {
        var revisao = Guid.NewGuid();
        var paraTela = $"Valor de **{entrada}**.";
        var historico = JsonSerializer.Serialize(new[]
        {
            new
            {
                pergunta = "Qual é meu saldo?",
                resposta = new MensagemNexo("nexo", "", [], paraTela, $"O valor é de {entrada}."),
                contexto = "consulta de saldo"
            }
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var elevenLabs = new ElevenLabsSimulado();
        using var factory = CriarFactory(elevenLabs: elevenLabs);
        using var web = CriarCliente(factory, Usuario.ToString());
        Semear(factory, new ConversaNexo { UsuarioId = Usuario, Revisao = revisao, Historico = historico });

        using var resultado = await web.PostAsJsonAsync(RotaSintese, new { revisao, indice = 1, incluirTextos = true });
        resultado.StatusCode.Should().Be(HttpStatusCode.OK);
        var audio = (await resultado.Content.ReadFromJsonAsync<AudioRespostaChie>())!;
        audio.DisplayText.Should().Be(paraTela);
        audio.SpokenText.Should().Be($"O valor é de {saida}.");
        elevenLabs.Textos.Should().ContainSingle().Which.Should().Be(audio.SpokenText);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, true)]
    [InlineData(HttpStatusCode.TooManyRequests, false)]
    public async Task Sintese_do_WhatsApp_entrega_mp3_quando_disponivel_e_preserva_o_texto(
        HttpStatusCode status, bool audioDisponivel)
    {
        var bytes = "OggS voz"u8.ToArray();
        using var whisper = new WhisperSimulado("audio/ogg", bytes);
        const string fala = "Oi, tudo bem? O que você quer ver nas suas finanças?";
        using var modelo = new ModeloSimulado(Finalizar(JsonSerializer.Serialize(new
        {
            tipo = "saudacao", consultas = Array.Empty<string>(), displayText = "**Olá!** Sou a Chie.", spokenText = fala
        })));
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
        elevenLabs.Textos.Should().OnlyContain(texto => texto == fala);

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
            var voz = json.RootElement.GetProperty("voice_settings");
            voz.GetProperty("stability").GetDecimal().Should().Be(0.50m);
            voz.GetProperty("similarity_boost").GetDecimal().Should().Be(0.75m);
            voz.GetProperty("style").GetDecimal().Should().Be(0.25m);
            Textos.Enqueue(json.RootElement.GetProperty("text").GetString()!);

            var resposta = new HttpResponseMessage(status) { Content = new ByteArrayContent(Mp3) };
            resposta.Content.Headers.ContentType = new MediaTypeHeaderValue("audio/mpeg");
            return resposta;
        }
    }
}
