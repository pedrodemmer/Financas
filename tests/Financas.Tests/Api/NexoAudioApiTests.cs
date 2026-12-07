using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Financas.Contracts;

namespace Financas.Tests.Api;

public partial class NexoApiTests
{
    private const string RotaAudioWeb = "/api/chie/mensagens/audio";
    private const string RotaAudioWhatsApp = "/api/agent/chat/audio";
    private const string PerguntaTranscrita = "Quanto gastei este mês?";

    [Theory]
    [InlineData("audio/webm")]
    [InlineData("audio/wav")]
    public async Task Audio_web_e_transcrito_e_consulta_a_conta_no_modo_de_voz(string tipo)
    {
        var bytes = tipo == "audio/wav" ? "RIFF0000WAVE"u8.ToArray() : new byte[] { 0x1a, 0x45, 0xdf, 0xa3, 0 };
        using var whisper = new WhisperSimulado(tipo, bytes);
        using var modelo = new ModeloSimulado(Chamar(Movimentacoes("consulta_voz", null, null)), Selecionar("c1"));
        using var factory = CriarFactory(modelo, whisper: whisper);
        using var cliente = CriarCliente(factory, Usuario.ToString());
        Semear(factory, Transacao(Usuario, 29.90m, 12, 2));

        using var audio = CriarAudio(tipo, bytes, ("revisao", Guid.Empty.ToString()));
        using var resposta = await cliente.PostAsync(RotaAudioWeb, audio);

        resposta.StatusCode.Should().Be(HttpStatusCode.OK, await resposta.Content.ReadAsStringAsync());
        var conversa = (await resposta.Content.ReadFromJsonAsync<ConversaNexoResponse>())!;
        conversa.Mensagens[0].Texto.Should().Be(PerguntaTranscrita);
        conversa.Mensagens[1].Blocos[0].Linhas.Should().ContainSingle().Which.Should().Contain("29,90");
        whisper.Chamadas.Should().Be(1);
        VerificarModeloDeVoz(modelo);
    }

    [Fact]
    public async Task Audio_do_WhatsApp_compartilha_o_historico_e_reaproveita_a_resposta_na_reentrega()
    {
        var bytes = "OggS voz"u8.ToArray();
        using var whisper = new WhisperSimulado("audio/ogg", bytes);
        using var modelo = new ModeloSimulado(Chamar(Movimentacoes("consulta_whatsapp", null, null)), Selecionar("c1"));
        using var factory = CriarFactory(modelo, whisper: whisper);
        using var whatsapp = factory.CreateClient();
        using var web = CriarCliente(factory, Usuario.ToString());
        Semear(factory, Transacao(Usuario, 21.50m, 12, 2));

        using var anonima = await EnviarAudio(Telefone, bytes);
        anonima.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        whatsapp.DefaultRequestHeaders.Authorization = new("Bearer", ChaveWhatsApp);
        using var semVinculo = await EnviarAudio("12025550143", bytes);
        (await semVinculo.Content.ReadFromJsonAsync<RespostaChieWhatsApp>())!.Reply.Should().Contain("vincule");
        whisper.Chamadas.Should().Be(0);

        using var primeira = await EnviarAudio(Telefone, bytes);
        primeira.StatusCode.Should().Be(HttpStatusCode.OK);
        var reply = (await primeira.Content.ReadFromJsonAsync<RespostaChieWhatsApp>())!.Reply;
        reply.Should().Contain("21,50");
        using var repetida = await EnviarAudio(Telefone, bytes);
        (await repetida.Content.ReadFromJsonAsync<RespostaChieWhatsApp>())!.Reply.Should().Be(reply);
        using var conflito = await EnviarAudio(Telefone, "OggS outro"u8.ToArray());
        conflito.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var conversa = (await web.GetFromJsonAsync<ConversaNexoResponse>("/api/chie/conversa"))!;
        conversa.Mensagens.Should().HaveCount(2);
        conversa.Mensagens[0].Texto.Should().Be(PerguntaTranscrita);
        whisper.Chamadas.Should().Be(1);
        modelo.Requisicoes.Should().HaveCount(2);
        VerificarModeloDeVoz(modelo);

        async Task<HttpResponseMessage> EnviarAudio(string numero, byte[] conteudo)
        {
            using var formulario = CriarAudio("audio/ogg", conteudo, ("userId", numero), ("messageId", "audio1"));
            return await whatsapp.PostAsync(RotaAudioWhatsApp, formulario);
        }
    }

    [Fact]
    public async Task Audio_invalido_e_revisao_antiga_nao_acionam_o_Whisper()
    {
        var bytes = new byte[] { 0x1a, 0x45, 0xdf, 0xa3, 0 };
        using var whisper = new WhisperSimulado("audio/webm", bytes);
        using var modelo = new ModeloSimulado();
        using var factory = CriarFactory(modelo, whisper: whisper);
        using var cliente = CriarCliente(factory, Usuario.ToString());

        using var invalido = CriarAudio("audio/webm", "texto"u8.ToArray(), ("revisao", Guid.Empty.ToString()));
        using var erro = await cliente.PostAsync(RotaAudioWeb, invalido);
        erro.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var antiga = CriarAudio("audio/webm", bytes, ("revisao", Guid.NewGuid().ToString()));
        using var conflito = await cliente.PostAsync(RotaAudioWeb, antiga);
        conflito.StatusCode.Should().Be(HttpStatusCode.Conflict);
        whisper.Chamadas.Should().Be(0);
        modelo.Requisicoes.Should().BeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, " ", HttpStatusCode.UnprocessableEntity)]
    [InlineData(HttpStatusCode.TooManyRequests, "", HttpStatusCode.ServiceUnavailable)]
    public async Task Audio_sem_fala_ou_provedor_indisponivel_preserva_a_conversa(
        HttpStatusCode codigo, string transcricao, HttpStatusCode esperado)
    {
        var bytes = "RIFF0000WAVE"u8.ToArray();
        using var whisper = new WhisperSimulado("audio/wav", bytes, transcricao, codigo);
        using var modelo = new ModeloSimulado();
        using var factory = CriarFactory(modelo, whisper: whisper);
        using var cliente = CriarCliente(factory, Usuario.ToString());

        using var audio = CriarAudio("audio/wav", bytes, ("revisao", Guid.Empty.ToString()));
        using var resposta = await cliente.PostAsync(RotaAudioWeb, audio);
        resposta.StatusCode.Should().Be(esperado);
        var conversa = (await cliente.GetFromJsonAsync<ConversaNexoResponse>("/api/chie/conversa"))!;
        conversa.Revisao.Should().Be(Guid.Empty);
        conversa.Mensagens.Should().BeEmpty();
        whisper.Chamadas.Should().Be(1);
        modelo.Requisicoes.Should().BeEmpty();
    }

    private static MultipartFormDataContent CriarAudio(string tipo, byte[] bytes, params (string Nome, string Valor)[] campos)
    {
        var form = new MultipartFormDataContent();
        var arquivo = new ByteArrayContent(bytes);
        arquivo.Headers.ContentType = new MediaTypeHeaderValue(tipo);
        form.Add(arquivo, "audio", "pergunta." + tipo[6..]);
        foreach (var (nome, valor) in campos)
            form.Add(new StringContent(valor), nome);
        return form;
    }

    private static void VerificarModeloDeVoz(ModeloSimulado modelo)
    {
        var mensagens = modelo.Requisicoes[0].GetProperty("messages");
        mensagens[0].GetProperty("content").GetString().Should().Contain("isVoiceMode = true");
        mensagens[1].GetProperty("content").GetString().Should().Be(PerguntaTranscrita);
    }

    private sealed class WhisperSimulado(string tipo, byte[] bytes, string transcricao = " " + PerguntaTranscrita + " ",
        HttpStatusCode codigo = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int Chamadas { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Chamadas++;
            request.Method.Should().Be(HttpMethod.Post);
            request.RequestUri!.AbsoluteUri.Should().Be("https://api.groq.com/openai/v1/audio/transcriptions");
            request.Headers.Authorization.Should().Be(new AuthenticationHeaderValue("Bearer", ChaveGroq));
            var form = request.Content.Should().BeOfType<MultipartFormDataContent>().Which;
            var partes = form.ToDictionary(parte => parte.Headers.ContentDisposition!.Name!.Trim('"'));
            (await partes["model"].ReadAsStringAsync(ct)).Should().Be("whisper-large-v3-turbo");
            (await partes["language"].ReadAsStringAsync(ct)).Should().Be("pt");
            (await partes["response_format"].ReadAsStringAsync(ct)).Should().Be("json");
            var arquivo = partes["file"];
            arquivo.Headers.ContentType!.MediaType.Should().Be(tipo);
            arquivo.Headers.ContentDisposition!.FileName!.Trim('"').Should().Be("audio." + tipo[6..]);
            (await arquivo.ReadAsByteArrayAsync(ct)).Should().Equal(bytes);
            return new HttpResponseMessage(codigo) { Content = JsonContent.Create(new { text = transcricao }) };
        }
    }
}
