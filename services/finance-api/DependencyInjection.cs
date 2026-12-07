using Financas.Repositories;
using Financas.Services;
using System.Threading.RateLimiting;
using Financas.Services.Nexo;
using Financas.MicroServices;
using Financas.MicroServices.Auth;
using Financas.MicroServices.IaWhatsApp;
using Financas.MicroServices.OpenFinance;
using Financas.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Financas;

public static class DependencyInjection
{
    public static IServiceCollection AddInfra(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Financas") ?? string.Empty;
        var versaoMySql = Version.Parse(configuration["Database:VersaoMySql"] ?? "8.4.0");

        services.AddDbContext<FinancasDbContext>(options =>
            options.UseMySql(connectionString, new MySqlServerVersion(versaoMySql),
                mysql => mysql.EnableRetryOnFailure()));

        services.AddScoped<ITransacaoRepository, TransacaoRepository>();
        services.AddScoped<TransacaoService>();
        services.AddScoped<ConsultasPlanejamento>();
        services.Configure<DadosWhatsAppOptions>(configuration.GetSection(DadosWhatsAppOptions.Secao));
        services.AddScoped<ConsultaSnapshotWhatsApp>();
        services.AddSingleton(TimeProvider.System);

        services.Configure<GroqOptions>(configuration.GetSection("Groq"));
        services.Configure<GeminiOptions>(configuration.GetSection("Gemini"));
        services.Configure<ElevenLabsOptions>(configuration.GetSection("ElevenLabs"));
        services.AddScoped<FerramentasNexo>();
        services.AddScoped<AssistenteNexo>();
        services.AddSingleton<PartitionedRateLimiter<Guid>>(_ => PartitionedRateLimiter.Create<Guid, Guid>(
            usuarioId => RateLimitPartition.GetFixedWindowLimiter(usuarioId,
                _ => new() { PermitLimit = 12, Window = TimeSpan.FromMinutes(1) })));
        services.AddScoped<ConversaNexoService>();
        services.AddSingleton<SintetizadorChie>();
        services.AddHttpClient(SintetizadorChie.Cliente, http =>
            {
                http.Timeout = TimeSpan.FromSeconds(20);
                http.MaxResponseContentBufferSize = 8 * 1024 * 1024;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();
        services.AddHttpClient<ModeloNexo>(http => http.MaxResponseContentBufferSize = 256 * 1024)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();
        services.AddHttpClient<TranscritorChie>(http =>
            {
                http.Timeout = TimeSpan.FromSeconds(25);
                http.MaxResponseContentBufferSize = 64 * 1024;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();

        AddClientesServicosExternos(services, configuration);

        return services;
    }

    private static void AddClientesServicosExternos(IServiceCollection services, IConfiguration configuration)
    {
        var secao = configuration.GetSection(ServicosExternosOptions.Secao);
        services.Configure<ServicosExternosOptions>(secao);
        var opcoes = secao.Get<ServicosExternosOptions>() ?? new ServicosExternosOptions();

        services.AddHttpClient<IAuthClient, AuthClient>(http => Configurar(http, opcoes.Auth));
        services.AddHttpClient<IIaWhatsAppClient, IaWhatsAppClient>(http => Configurar(http, opcoes.IaWhatsApp));
        services.AddHttpClient<IOpenFinanceClient, OpenFinanceClient>(http => Configurar(http, opcoes.OpenFinance));
    }

    private static void Configurar(HttpClient http, ServicoExternoOptions opcoes)
    {
        if (Uri.TryCreate(opcoes.BaseUrl, UriKind.Absolute, out var baseUrl))
            http.BaseAddress = baseUrl;
        http.Timeout = TimeSpan.FromSeconds(opcoes.TimeoutSegundos);
    }
}
