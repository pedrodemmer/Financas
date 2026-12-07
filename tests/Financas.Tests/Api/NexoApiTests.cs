using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Financas.Contracts;
using Financas.Data;
using Financas.Models;
using Financas.Services.Nexo;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Financas.Tests.Api;

public partial class NexoApiTests
{
    private static readonly Guid Usuario = Guid.Parse("a9e567ae-4369-45d6-820e-bcf2b73dd993");
    private static readonly Guid OutroUsuario = Guid.Parse("1f125571-8547-47a6-b81c-76bc2f806ef5");
    private const string ChaveJwt = "local_test_secret_value_at_least_32_bytes_long";
    private const string ChaveGroq = "groq-chave-ficticia";
    private const string ChaveGemini = "gemini-chave-ficticia";
    private const string EndpointGroq = "https://api.groq.com/openai/v1/chat/completions";
    private const string EndpointGemini = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions";
    private const string ChaveWhatsApp = "chave-ficticia-do-conector-chie";
    private const string Telefone = "12025550142";
    private const string ChatWhatsApp = "/api/agent/chat";
    private const string RaciocinioSimulado = "raciocinio-simulado";

    [Fact]
    public async Task Chat_exige_Jwt_e_sub_valido()
    {
        using var factory = CriarFactory();
        using var anonimo = factory.CreateClient();
        using var subInvalido = CriarCliente(factory, "id-invalido");

        (await anonimo.GetAsync("/api/nexo/conversa")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonimo.PostAsJsonAsync("/api/nexo/mensagens", new { texto = "Olá", revisao = Guid.Empty }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await subInvalido.GetAsync("/api/nexo/conversa")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task App_e_WhatsApp_compartilham_contexto_e_ignoram_reentrega_da_mesma_mensagem()
    {
        using var modelo = new ModeloSimulado(
            Chamar(Movimentacoes("web", "2026-12-01", "2026-12-11")),
            Selecionar("c1"),
            Chamar(Movimentacoes("whatsapp", "2026-11-01", "2026-11-30")),
            Selecionar("c1"));
        using var factory = CriarFactory(modelo);
        using var app = CriarCliente(factory, Usuario.ToString());
        using var outro = CriarCliente(factory, OutroUsuario.ToString());
        using var whatsapp = factory.CreateClient();
        whatsapp.DefaultRequestHeaders.Authorization = new("Bearer", ChaveWhatsApp);
        Semear(factory,
            Transacao(Usuario, 185.40m, 12, 2),
            Transacao(Usuario, 50.00m, 11, 10),
            Transacao(OutroUsuario, 800.00m, 11, 8));

        using var primeiraResposta = await app.PostAsJsonAsync(
            "/api/chie/mensagens", new { texto = "Quanto gastei este mês?", revisao = Guid.Empty });
        primeiraResposta.StatusCode.Should().Be(HttpStatusCode.OK);
        var primeira = (await primeiraResposta.Content.ReadFromJsonAsync<ConversaNexoResponse>())!;

        var mensagem = new { userId = Telefone, message = "E em novembro?", senderName = "Pessoa", messageId = "B4C2356" };
        using var resposta = await whatsapp.PostAsJsonAsync(ChatWhatsApp, mensagem);
        resposta.StatusCode.Should().Be(HttpStatusCode.OK);
        resposta.Headers.CacheControl!.NoStore.Should().BeTrue();
        using var json = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync());
        json.RootElement.EnumerateObject().Should().ContainSingle().Which.Name.Should().Be("reply");
        var texto = json.RootElement.GetProperty("reply").GetString()!;
        texto.Should().Contain("50,00").And.NotContain("850,00").And.NotContain("Quanto gastei");

        using var repetida = await whatsapp.PostAsJsonAsync(ChatWhatsApp, mensagem);
        (await repetida.Content.ReadFromJsonAsync<RespostaChieWhatsApp>())!.Reply.Should().Be(texto);
        using var conflito = await whatsapp.PostAsJsonAsync(ChatWhatsApp, mensagem with { message = "Outra pergunta" });
        conflito.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var conversa = (await app.GetFromJsonAsync<ConversaNexoResponse>("/api/chie/conversa"))!;
        conversa.Revisao.Should().NotBe(primeira.Revisao);
        conversa.Mensagens.Should().HaveCount(4);
        conversa.Mensagens[2].Texto.Should().Be(mensagem.message);
        (await app.GetFromJsonAsync<ConversaNexoResponse>("/api/nexo/conversa"))!.Revisao.Should().Be(conversa.Revisao);
        (await outro.GetFromJsonAsync<ConversaNexoResponse>("/api/chie/conversa"))!.Mensagens.Should().BeEmpty();
        using var revisaoAntiga = await app.PostAsJsonAsync(
            "/api/chie/mensagens", new { texto = "E hoje?", revisao = primeira.Revisao });
        revisaoAntiga.StatusCode.Should().Be(HttpStatusCode.Conflict);

        modelo.Requisicoes.Should().HaveCount(4);
        var contexto = modelo.Requisicoes[2].GetProperty("messages");
        var prompt = contexto[0].GetProperty("content").GetString();
        prompt.Should().StartWith("# IDENTITY & ROLE").And.Contain("You are **Chie**")
            .And.Contain("Do not give regulated investment advice (CVM).").And.Contain("isVoiceMode = false");
        prompt.Should().Be(modelo.Requisicoes[0].GetProperty("messages")[0].GetProperty("content").GetString());
        contexto[1].GetProperty("content").GetString().Should().Be("Quanto gastei este mês?");
        contexto[2].GetProperty("content").GetString().Should().Contain("consultar_movimentacoes");
    }

    [Fact]
    public async Task WhatsApp_exige_chave_do_conector_e_vinculo_antes_de_consultar_a_Chie()
    {
        using var modelo = new ModeloSimulado();
        using var factory = CriarFactory(modelo);
        using var anonimo = factory.CreateClient();
        using var web = CriarCliente(factory, Usuario.ToString());
        using var whatsapp = factory.CreateClient();
        whatsapp.DefaultRequestHeaders.Authorization = new("Bearer", "chave-incorreta");
        var mensagem = new { userId = Telefone, message = "Qual é meu saldo?" };

        foreach (var cliente in new[] { anonimo, web, whatsapp })
        {
            using var resposta = await cliente.PostAsJsonAsync(ChatWhatsApp, mensagem);
            resposta.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        whatsapp.DefaultRequestHeaders.Authorization = new("Bearer", ChaveWhatsApp);
        using var naoVinculada = await whatsapp.PostAsJsonAsync(ChatWhatsApp, mensagem with { userId = "12345@lid" });
        naoVinculada.StatusCode.Should().Be(HttpStatusCode.OK);
        (await naoVinculada.Content.ReadFromJsonAsync<RespostaChieWhatsApp>())!.Reply.Should().Contain("vincule");
        modelo.Requisicoes.Should().BeEmpty();
        (await web.GetFromJsonAsync<ConversaNexoResponse>("/api/chie/conversa"))!.Mensagens.Should().BeEmpty();
    }

    [Fact]
    public async Task Chie_orienta_lancamento_via_app_quando_WhatsApp_pede_para_registrar()
    {
        using var modelo = new ModeloSimulado(Concluir("alterar_lancamento"));
        using var factory = CriarFactory(modelo);
        using var whatsapp = factory.CreateClient();
        whatsapp.DefaultRequestHeaders.Add("X-Api-Key", ChaveWhatsApp);

        using var resposta = await whatsapp.PostAsJsonAsync(
            ChatWhatsApp, new { userId = Telefone, message = "Anota 45 reais de mercado" });
        resposta.StatusCode.Should().Be(HttpStatusCode.OK);
        (await resposta.Content.ReadFromJsonAsync<RespostaChieWhatsApp>())!.Reply.Should().Contain("Transações");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinancasDbContext>();
        db.Transacoes.Should().BeEmpty();
    }

    [Fact]
    public async Task Consulta_respeita_usuario_e_data_e_reaproveita_contexto_sem_enviar_valores_ao_modelo()
    {
        using var modelo = new ModeloSimulado(
            Chamar(Movimentacoes("call_1", "2026-12-01", "2026-12-31")),
            Selecionar("c1"),
            Chamar(Movimentacoes("call_2", "2026-11-01", "2026-11-30")),
            Selecionar("c1"));
        using var factory = CriarFactory(modelo);
        using var cliente = CriarCliente(factory, Usuario.ToString());
        using var outro = CriarCliente(factory, OutroUsuario.ToString());
        Semear(factory,
            Transacao(Usuario, 150.10m, 12, 2, descricao: "Descrição privada"),
            Transacao(Usuario, 35.30m, 12, 11),
            Transacao(Usuario, 999.99m, 12, 12),
            Transacao(OutroUsuario, 800.00m, 12, 8),
            Transacao(Usuario, 50.00m, 11, 10));

        var primeira = await Enviar(cliente, "Quanto gastei este mês?", Guid.Empty);
        primeira.Mensagens.Should().HaveCount(2);
        primeira.Mensagens[1].Blocos[0].Titulo.Should().Contain("11/12/2026");
        primeira.Mensagens[1].Blocos[0].Linhas.Should().ContainSingle().Which.Should().Contain("185,40");

        var persistida = await cliente.GetAsync("/api/nexo/conversa");
        persistida.Headers.CacheControl!.NoStore.Should().BeTrue();
        (await persistida.Content.ReadFromJsonAsync<ConversaNexoResponse>())!.Revisao.Should().Be(primeira.Revisao);
        (await outraConversa()).Mensagens.Should().BeEmpty();
        (await outro.PostAsJsonAsync("/api/nexo/mensagens", new { texto = "E este mês?", revisao = primeira.Revisao }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        var segunda = await Enviar(cliente, "E em novembro?", primeira.Revisao);
        segunda.Mensagens.Should().HaveCount(4);
        segunda.Mensagens[3].Blocos[0].Linhas.Should().ContainSingle().Which.Should().Contain("50,00");
        modelo.Requisicoes.Should().HaveCount(4);
        var requisicaoInicial = modelo.Requisicoes[0];
        requisicaoInicial.TryGetProperty("store", out _).Should().BeFalse();
        requisicaoInicial.GetProperty("parallel_tool_calls").GetBoolean().Should().BeFalse();
        requisicaoInicial.TryGetProperty("response_format", out _).Should().BeFalse();
        requisicaoInicial.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString()
            .Should().Be("consultar_movimentacoes");
        var mensagemSistema = requisicaoInicial.GetProperty("messages")[0];
        mensagemSistema.GetProperty("role").GetString().Should().Be("system");
        mensagemSistema.GetProperty("content").GetString().Should().Contain("2026-12-11");

        var mensagensDaConsulta = modelo.Requisicoes[1].GetProperty("messages");
        mensagensDaConsulta[2].GetProperty("role").GetString().Should().Be("assistant");
        mensagensDaConsulta[2].GetProperty("tool_calls")[0].GetProperty("id").GetString().Should().Be("call_1");
        mensagensDaConsulta[2].GetProperty("reasoning_content").GetString().Should().Be(RaciocinioSimulado);
        mensagensDaConsulta[3].GetProperty("role").GetString().Should().Be("tool");
        mensagensDaConsulta[3].GetProperty("tool_call_id").GetString().Should().Be("call_1");
        mensagensDaConsulta[3].GetProperty("content").GetString().Should().Contain("c1");

        modelo.Requisicoes[2].GetProperty("messages")[2].GetProperty("content").GetString()
            .Should().Contain("consultar_movimentacoes").And.Contain("2026-12-01");
        modelo.Requisicoes[2].GetRawText().Should().NotContain(RaciocinioSimulado);
        string.Join(' ', modelo.Requisicoes.Select(r => r.GetRawText())).Should()
            .NotContain("185,40").And.NotContain("185.4").And.NotContain("999.99").And.NotContain(Usuario.ToString());

        async Task<ConversaNexoResponse> outraConversa() =>
            (await outro.GetFromJsonAsync<ConversaNexoResponse>("/api/nexo/conversa"))!;
    }

    [Fact]
    public async Task Calcula_comparacao_projecao_e_economia_e_consulta_planejamento()
    {
        using var modelo = new ModeloSimulado(
            Chamar(Chamada("cmp", "comparar_periodos", new
            {
                inicioA = "2026-11-01", fimA = "2026-11-11", inicioB = "2026-12-01", fimB = "2026-12-11",
                categoria = (string?)null
            })),
            Chamar(Chamada("orc", "consultar_planejamento", new { area = "orcamentos", mes = (string?)null })),
            Chamar(Chamada("pro", "projetar_mes", new { })),
            Chamar(Chamada("sim", "simular_economia", new
            {
                inicio = (string?)null, fim = (string?)null, categoria = (string?)null, percentual = 20
            })),
            Selecionar("c1", "c2", "c3", "c4"));
        using var factory = CriarFactory(modelo);
        using var cliente = CriarCliente(factory, Usuario.ToString());
        Semear(factory,
            Transacao(Usuario, 150m, 11, 4, "Alimentação"),
            Transacao(Usuario, 110.50m, 12, 3, "Alimentação"),
            Transacao(Usuario, 110m, 12, 7, "Transporte"),
            Transacao(Usuario, 1000m, 12, 6, tipo: TipoTransacao.Receita),
            Transacao(Usuario, 900m, 12, 31, "Alimentação"),
            new Orcamento { Id = Guid.NewGuid(), UsuarioId = Usuario, Categoria = "Alimentação", LimiteMensal = 300m },
            new Orcamento { Id = Guid.NewGuid(), UsuarioId = OutroUsuario, Categoria = "Privado", LimiteMensal = 763m });

        var conversa = await Enviar(cliente, "Compare os gastos, reveja meu orçamento e estime o fechamento e a economia.", Guid.Empty);
        var blocos = conversa.Mensagens.Last().Blocos;

        blocos.Select(b => b.Tipo).Should().Equal("dados", "dados", "dados", "estimativa", "dados", "estimativa", "recomendacao");
        blocos[0].Linhas[1].Should().Contain("70,50").And.Contain("47%");
        blocos[1].Linhas.Should().ContainSingle().Which.Should().Contain("110,50").And.Contain("300,00");
        blocos[3].Linhas[0].Should().Contain("621,41");
        blocos[3].Linhas[1].Should().Contain("378,59");
        blocos[5].Linhas.Should().ContainSingle().Which.Should().Contain("22,10").And.Contain("hipotética");
        blocos[6].Linhas.Should().ContainSingle().Which.Should().Contain("Alimentação");
        modelo.Requisicoes[4].GetProperty("messages").GetRawText().Should().NotContain("Alimentação").And.NotContain("621,41");
    }

    [Fact]
    public async Task Rejeita_argumentos_que_tentam_escolher_o_usuario_e_trata_ausencia_de_dados()
    {
        using var modelo = new ModeloSimulado(
            Chamar(Chamada("extra", "consultar_movimentacoes", new
            {
                inicio = (string?)null, fim = (string?)null, detalhe = "saldo", categoria = (string?)null,
                busca = (string?)null, usuarioId = OutroUsuario
            })),
            Chamar(Movimentacoes("corrigida", null, null)),
            Finalizar(JsonSerializer.Serialize(new
            {
                tipo = "resultado", consultas = new[] { "c1" }, displayText = new[] { "Texto em formato inválido" },
                spokenText = "O gasto foi de R$ 9.133,00."
            })));
        using var factory = CriarFactory(modelo);
        using var cliente = CriarCliente(factory, Usuario.ToString());
        Semear(factory, Transacao(OutroUsuario, 9133m, 12, 3));

        var conversa = await Enviar(cliente, "Quanto gastei?", Guid.Empty);

        var resultadoRejeitado = modelo.Requisicoes[1].GetProperty("messages").EnumerateArray().Last();
        resultadoRejeitado.GetProperty("content").GetString().Should().Contain("erro");
        conversa.Mensagens.Last().Blocos[0].Linhas.Should().ContainSingle().Which.Should().Contain("Não encontrei");
        conversa.Mensagens.Last().DisplayText.Should().Contain("Não encontrei").And.NotContain("formato inválido");
        conversa.Mensagens.Last().SpokenText.Should().Be("Não encontrei movimentações nesse período.");
    }

    [Fact]
    public async Task Nova_conversa_apaga_historico_e_bloqueia_envio_com_revisao_antiga()
    {
        using var modelo = new ModeloSimulado(Chamar(Movimentacoes("consulta", null, null)), Selecionar("c1"));
        using var factory = CriarFactory(modelo);
        using var cliente = CriarCliente(factory, Usuario.ToString());
        var primeira = await Enviar(cliente, "E meus gastos?", Guid.Empty);

        var resultado = await cliente.PostAsJsonAsync("/api/nexo/conversa/nova", new { revisao = primeira.Revisao });
        resultado.EnsureSuccessStatusCode();
        var nova = (await resultado.Content.ReadFromJsonAsync<ConversaNexoResponse>())!;

        nova.Revisao.Should().NotBe(primeira.Revisao);
        nova.Mensagens.Should().BeEmpty();
        (await cliente.GetFromJsonAsync<ConversaNexoResponse>("/api/nexo/conversa"))!.Mensagens.Should().BeEmpty();
        (await cliente.PostAsJsonAsync("/api/nexo/mensagens", new { texto = "Repetir", revisao = primeira.Revisao }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        modelo.Requisicoes.Should().HaveCount(2);
    }

    [Fact]
    public async Task Falha_do_modelo_preserva_historico_e_informa_configuracao_necessaria()
    {
        using var factory = CriarFactory();
        using var cliente = CriarCliente(factory, Usuario.ToString());

        var resultado = await cliente.PostAsJsonAsync("/api/nexo/mensagens", new { texto = "Meu saldo", revisao = Guid.Empty });

        resultado.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await resultado.Content.ReadAsStringAsync()).Should().Contain("configurado");
        (await cliente.GetFromJsonAsync<ConversaNexoResponse>("/api/nexo/conversa"))!.Mensagens.Should().BeEmpty();
    }

    [Theory]
    [InlineData("https://ia.exemplo.test/compat/v1")]
    [InlineData("https://ia.exemplo.test/compat/v1/")]
    [InlineData("https://ia.exemplo.test/compat/v1/chat/completions")]
    public async Task Usa_url_e_modelo_configurados_para_o_Groq(string baseUrl)
    {
        const string nomeModelo = "modelo-personalizado";
        using var modelo = new ModeloSimulado(Concluir("saudacao"))
        {
            EndpointEsperado = "https://ia.exemplo.test/compat/v1/chat/completions",
            ModeloEsperado = nomeModelo
        };
        using var factory = CriarFactory(modelo, baseUrl, nomeModelo);
        using var cliente = CriarCliente(factory, Usuario.ToString());

        var conversa = await Enviar(cliente, "Olá!", Guid.Empty);

        conversa.Mensagens.Last().Texto.Should().StartWith("Olá!");
        modelo.Requisicoes.Should().ContainSingle();
    }

    [Theory]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(503)]
    [InlineData(599)]
    public async Task Gemini_refaz_o_turno_apos_falha_transitoria_do_Groq(int codigo)
    {
        using var modelo = new ModeloSimulado(
            Chamar(Movimentacoes("consulta_groq", null, null)),
            (HttpStatusCode)codigo,
            Chamar(Movimentacoes("consulta_gemini", null, null)),
            Selecionar("c1"),
            Concluir("saudacao"));
        using var factory = CriarFactory(modelo);
        using var cliente = CriarCliente(factory, Usuario.ToString());
        Semear(factory, Transacao(Usuario, 42.50m, 12, 2));

        var primeira = await Enviar(cliente, "Quanto gastei?", Guid.Empty);
        primeira.Mensagens.Should().HaveCount(2);
        primeira.Mensagens.Last().Blocos[0].Linhas.Should().ContainSingle().Which.Should().Contain("42,50");
        var segunda = await Enviar(cliente, "Olá!", primeira.Revisao);
        segunda.Mensagens.Should().HaveCount(4);

        modelo.Endpoints.Should().Equal(EndpointGroq, EndpointGroq, EndpointGemini, EndpointGemini, EndpointGroq);
        var inicioGroq = modelo.Requisicoes[0];
        var inicioGemini = modelo.Requisicoes[2];
        inicioGemini.GetProperty("response_format").GetProperty("type").GetString().Should().Be("json_object");
        inicioGemini.GetProperty("messages").GetRawText().Should().Be(inicioGroq.GetProperty("messages").GetRawText());
        inicioGemini.GetProperty("tools").GetRawText().Should().Be(inicioGroq.GetProperty("tools").GetRawText());
        var mensagensGemini = modelo.Requisicoes[3].GetProperty("messages");
        mensagensGemini[3].GetProperty("tool_call_id").GetString().Should().Be("consulta_gemini");
        mensagensGemini.GetRawText().Should().NotContain("consulta_groq").And.NotContain("42,50").And.NotContain("42.5");
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    public async Task Erros_nao_transitorios_do_Groq_nao_acionam_o_Gemini(int codigo)
    {
        using var modelo = new ModeloSimulado((HttpStatusCode)codigo);
        using var factory = CriarFactory(modelo);
        using var cliente = CriarCliente(factory, Usuario.ToString());

        using var resposta = await cliente.PostAsJsonAsync(
            "/api/chie/mensagens", new { texto = "Meu saldo", revisao = Guid.Empty });

        resposta.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        modelo.Endpoints.Should().Equal(EndpointGroq);
        (await cliente.GetFromJsonAsync<ConversaNexoResponse>("/api/chie/conversa"))!.Mensagens.Should().BeEmpty();
    }

    [Fact]
    public async Task Url_http_e_rejeitada_antes_de_enviar_a_chave()
    {
        using var modelo = new ModeloSimulado();
        using var factory = CriarFactory(modelo, "http://ia.exemplo.test/v1");
        using var cliente = CriarCliente(factory, Usuario.ToString());

        using var resposta = await cliente.PostAsJsonAsync("/api/nexo/mensagens", new { texto = "Olá!", revisao = Guid.Empty });

        resposta.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await resposta.Content.ReadAsStringAsync()).Should().Contain("URL HTTPS");
        modelo.Requisicoes.Should().BeEmpty();
    }

    private static ApiFactory CriarFactory(ModeloSimulado? modelo = null, string? baseUrl = null, string? nomeModelo = null,
        WhisperSimulado? whisper = null, ElevenLabsSimulado? elevenLabs = null) =>
        new NexoFactory(modelo is null && whisper is null ? "" : ChaveGroq, baseUrl, nomeModelo, elevenLabs is not null)
        {
            UsarJwtReal = true,
            ConfigurarServicos = services =>
            {
                services.AddSingleton<TimeProvider>(new RelogioFixo());
                if (modelo is not null)
                    services.AddHttpClient<ModeloNexo>().ConfigurePrimaryHttpMessageHandler(() => modelo);
                if (whisper is not null)
                    services.AddHttpClient<TranscritorChie>().ConfigurePrimaryHttpMessageHandler(() => whisper);
                if (elevenLabs is not null)
                    services.AddHttpClient("ElevenLabs").ConfigurePrimaryHttpMessageHandler(() => elevenLabs);
            }
        };

    private sealed class NexoFactory(string chave, string? baseUrl, string? nomeModelo, bool vozConfigurada) : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Groq:ApiKey", chave);
            if (baseUrl is not null)
                builder.UseSetting("Groq:BaseUrl", baseUrl);
            if (nomeModelo is not null)
                builder.UseSetting("Groq:Model", nomeModelo);
            builder.UseSetting("Gemini:ApiKey", ChaveGemini);
            builder.UseSetting("ElevenLabs:ApiKey", vozConfigurada ? ChaveElevenLabs : "");
            builder.UseSetting("ElevenLabs:VoiceId", vozConfigurada ? VozElevenLabs : "");
            builder.UseSetting("DadosWhatsApp:ApiKey", ChaveWhatsApp);
            builder.UseSetting("DadosWhatsApp:Vinculos:0:Telefone", Telefone);
            builder.UseSetting("DadosWhatsApp:Vinculos:0:UsuarioId", Usuario.ToString());
        }
    }

    private static HttpClient CriarCliente(ApiFactory factory, string sub)
    {
        var agora = DateTime.UtcNow;
        var credencial = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ChaveJwt)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken("TccProway", "TccProway.Client", [new Claim("sub", sub)],
            agora.AddSeconds(-5), agora.AddMinutes(5), credencial);
        var cliente = factory.CreateClient();
        cliente.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return cliente;
    }

    private static void Semear(ApiFactory factory, params object[] entidades)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinancasDbContext>();
        db.AddRange(entidades);
        db.SaveChanges();
    }

    private static Transacao Transacao(Guid usuarioId, decimal valor, int mes, int dia, string? categoria = null,
        string descricao = "Lançamento", TipoTransacao tipo = TipoTransacao.Despesa) =>
        new() { Id = Guid.NewGuid(), UsuarioId = usuarioId, Valor = valor, Tipo = tipo,
            Data = new DateTime(2026, mes, dia, 12, 0, 0), Categoria = categoria, Descricao = descricao };

    private static async Task<ConversaNexoResponse> Enviar(HttpClient cliente, string texto, Guid revisao)
    {
        var resultado = await cliente.PostAsJsonAsync("/api/nexo/mensagens", new { texto, revisao });
        resultado.StatusCode.Should().Be(HttpStatusCode.OK, await resultado.Content.ReadAsStringAsync());
        return (await resultado.Content.ReadFromJsonAsync<ConversaNexoResponse>())!;
    }

    private static object Movimentacoes(string id, string? inicio, string? fim) =>
        Chamada(id, "consultar_movimentacoes", new { inicio, fim, detalhe = "despesas", categoria = (string?)null, busca = (string?)null });

    private static object Chamada(string id, string nome, object argumentos) =>
        new { type = "function", id, function = new { name = nome, arguments = JsonSerializer.Serialize(argumentos) } };

    private static object Chamar(params object[] chamadas) => new
    {
        choices = new[]
        {
            new
            {
                finish_reason = "tool_calls",
                message = new { role = "assistant", content = (string?)null, tool_calls = chamadas, reasoning_content = RaciocinioSimulado }
            }
        }
    };

    private static object Selecionar(params string[] ids) => Concluir("resultado", ids);

    private static object Concluir(string tipo, params string[] consultas) =>
        Finalizar(JsonSerializer.Serialize(new { tipo, consultas }));

    private static object Finalizar(string conteudo) => new
    {
        choices = new[]
        {
            new
            {
                finish_reason = "stop",
                message = new { role = "assistant", content = conteudo }
            }
        }
    };

    private sealed class RelogioFixo : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 12, 2, 30, 0, TimeSpan.Zero);
    }

    private sealed class ModeloSimulado(params object[] respostas) : HttpMessageHandler
    {
        private readonly Queue<object> _respostas = new(respostas);
        public List<JsonElement> Requisicoes { get; } = [];
        public List<string> Endpoints { get; } = [];
        public string EndpointEsperado { get; init; } = EndpointGroq;
        public string ModeloEsperado { get; init; } = "openai/gpt-oss-120b";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            request.Method.Should().Be(HttpMethod.Post);
            var endpoint = request.RequestUri!.AbsoluteUri;
            var ehGemini = endpoint == EndpointGemini;
            endpoint.Should().Be(ehGemini ? EndpointGemini : EndpointEsperado);
            request.Headers.Authorization.Should().Be(new AuthenticationHeaderValue("Bearer", ehGemini ? ChaveGemini : ChaveGroq));
            using var documento = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(ct));
            documento.RootElement.GetProperty("model").GetString().Should().Be(ehGemini ? "gemini-3.8-flash" : ModeloEsperado);
            Endpoints.Add(endpoint);
            Requisicoes.Add(documento.RootElement.Clone());
            var resposta = _respostas.Dequeue();
            return resposta is HttpStatusCode status
                ? new HttpResponseMessage(status)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(resposta) };
        }
    }
}
