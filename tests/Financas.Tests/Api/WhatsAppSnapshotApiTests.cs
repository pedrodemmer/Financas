using System.Net;
using System.Net.Http.Json;
using Financas.Contracts;
using Financas.Data;
using Financas.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Financas.Tests.Api;

public class WhatsAppSnapshotApiTests
{
    private const string Telefone = "12025550142";
    private const string Chave = "chave-ficticia-do-servico-whatsapp";
    private static readonly Guid Usuario = UsuarioTesteHandler.IdUsuario;

    [Theory]
    [InlineData(null)]
    [InlineData("chave-incorreta")]
    public async Task Snapshot_exige_a_chave_da_integracao(string? chave)
    {
        using var factory = new SnapshotFactory();
        using var cliente = factory.CreateClient();
        if (chave is not null)
            cliente.DefaultRequestHeaders.Add("X-Api-Key", chave);

        var resposta = await cliente.GetAsync(Url(Telefone));
        resposta.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("12025550143")]
    [InlineData("12025550142@lid")]
    public async Task Snapshot_rejeita_remetentes_sem_vinculo(string telefone)
    {
        using var factory = new SnapshotFactory();
        using var cliente = factory.CreateClient();
        cliente.DefaultRequestHeaders.Add("X-Api-Key", Chave);

        var resposta = await cliente.GetAsync(Url(telefone));
        resposta.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Snapshot_usa_os_dados_do_vinculo_e_o_mes_no_fuso_do_Brasil()
    {
        using var factory = new SnapshotFactory
        {
            ConfigurarServicos = services => services.AddSingleton<TimeProvider>(new RelogioTeste())
        };
        using var cliente = factory.CreateClient();
        cliente.DefaultRequestHeaders.Add("X-Api-Key", Chave);
        using (var escopo = factory.Services.CreateScope())
        {
            var db = escopo.ServiceProvider.GetRequiredService<FinancasDbContext>();
            db.Transacoes.AddRange(
                Movimento(Usuario, "Receita anterior", TipoTransacao.Receita, 1000, new DateTime(2026, 10, 1)),
                Movimento(Usuario, "Salário", TipoTransacao.Receita, 1500, new DateTime(2026, 11, 1)),
                Movimento(Usuario, "Mercado", TipoTransacao.Despesa, 250, new DateTime(2026, 11, 30), "Alimentação"),
                Movimento(Usuario, "Sem categoria", TipoTransacao.Despesa, 50, new DateTime(2026, 11, 2)),
                Movimento(Usuario, "Receita futura", TipoTransacao.Receita, 9000, new DateTime(2026, 12, 1)),
                Movimento(Guid.NewGuid(), "Outra conta", TipoTransacao.Receita, 6000, new DateTime(2026, 11, 30)));
            db.Orcamentos.Add(new Orcamento
            {
                Id = Guid.NewGuid(), UsuarioId = Usuario, Categoria = "Alimentação", LimiteMensal = 500
            });
            db.MetasEconomia.Add(new MetaEconomia
            {
                Id = Guid.NewGuid(), UsuarioId = Usuario, Nome = "Reserva", ValorAlvo = 3000,
                ValorGuardado = 100, Prazo = new DateTime(2027, 5, 1)
            });
            await db.SaveChangesAsync();
        }

        using var resposta = await cliente.GetAsync(Url(Telefone));
        resposta.StatusCode.Should().Be(HttpStatusCode.OK);
        resposta.Headers.CacheControl!.NoStore.Should().BeTrue();
        var snapshot = (await resposta.Content.ReadFromJsonAsync<WhatsAppFinancialSnapshot>())!;
        snapshot.UserId.Should().Be(Telefone);
        snapshot.Currency.Should().Be("BRL");
        snapshot.Accounts.Should().ContainSingle().Which.Balance.Should().Be(2200);
        snapshot.CurrentMonth.Month.Should().Be(new DateOnly(2026, 11, 1));
        snapshot.CurrentMonth.Income.Should().Be(1500);
        snapshot.CurrentMonth.Expenses.Should().Be(300);
        snapshot.CurrentMonth.ExpensesByCategory.Should().Contain("Alimentação", 250);
        snapshot.CurrentMonth.ExpensesByCategory.Should().Contain("Sem categoria", 50);
        snapshot.Budgets.Should().ContainSingle().Which.Should().Be(new SnapshotBudget("Alimentação", 500, 250));
        snapshot.Goals.Should().ContainSingle().Which.Should().Be(new SnapshotGoal("Reserva", 3000, 100, new DateOnly(2027, 5, 1)));
        snapshot.RecentTransactions.Select(item => item.Amount).Should().Equal(-250, -50, 1500, 1000);
    }

    private static string Url(string telefone) => $"/api/integracoes/whatsapp/users/{telefone}/financial-snapshot";

    private static Transacao Movimento(
        Guid usuarioId, string descricao, TipoTransacao tipo, decimal valor, DateTime data, string? categoria = null) => new()
    {
        Id = Guid.NewGuid(), UsuarioId = usuarioId, Descricao = descricao, Tipo = tipo,
        Valor = valor, Data = data, Categoria = categoria, CriadoEm = data
    };

    private sealed class SnapshotFactory : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("DadosWhatsApp:ApiKey", Chave);
            builder.UseSetting("DadosWhatsApp:Vinculos:0:Telefone", Telefone);
            builder.UseSetting("DadosWhatsApp:Vinculos:0:UsuarioId", Usuario.ToString());
        }
    }

    private sealed class RelogioTeste : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 1, 2, 30, 0, TimeSpan.Zero);
    }
}
