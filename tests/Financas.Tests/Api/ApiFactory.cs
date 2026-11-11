using Financas.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Financas.Tests.Api;

/// <summary>
/// Sobe a API em memória trocando o MySQL por um banco InMemory isolado por instância.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _nomeBanco = $"financas-testes-{Guid.NewGuid()}";

    public Action<IServiceCollection>? ConfigurarServicos { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll(typeof(DbContextOptions<FinancasDbContext>));
            services.RemoveAll(typeof(IDbContextOptionsConfiguration<FinancasDbContext>));
            services.AddDbContext<FinancasDbContext>(o => o.UseInMemoryDatabase(_nomeBanco));

            ConfigurarServicos?.Invoke(services);
        });
    }
}

internal static class ServiceCollectionTestExtensions
{
    public static void RemoveAll(this IServiceCollection services, Type tipo)
    {
        foreach (var descritor in services.Where(d => d.ServiceType == tipo).ToList())
            services.Remove(descritor);
    }
}
