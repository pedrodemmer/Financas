using Financas.Gateway;
using Microsoft.Extensions.Configuration;

namespace Financas.Tests.Infra;

public class GatewayHttpsTests
{
    [Theory]
    [InlineData("auth", "http://servico.test/")]
    [InlineData("auth", null)]
    [InlineData("ia-whatsapp", "http://servico.test/")]
    [InlineData("ia-whatsapp", null)]
    [InlineData("open-finance", "http://servico.test/")]
    [InlineData("open-finance", null)]
    public void Production_rejeita_url_http_ou_ausente(string cluster, string? endereco)
    {
        var chave = ChaveDestino(cluster);
        var valores = CriarDestinos("https://servico.test/");
        valores[chave] = endereco;
        var configuracao = new ConfigurationBuilder().AddInMemoryCollection(valores).Build();

        var validar = () => DestinosExternos.Validar(configuracao, isDevelopment: false);

        validar.Should().Throw<InvalidOperationException>().WithMessage($"*{chave}*");
    }

    [Theory]
    [InlineData(false, "https://servico.test/")]
    [InlineData(true, "http://servico.local/")]
    public void Aceita_urls_validas_para_o_ambiente(bool isDevelopment, string endereco)
    {
        var configuracao = new ConfigurationBuilder().AddInMemoryCollection(CriarDestinos(endereco)).Build();

        var validar = () => DestinosExternos.Validar(configuracao, isDevelopment);

        validar.Should().NotThrow();
    }

    private static string ChaveDestino(string cluster) =>
        $"ReverseProxy:Clusters:{cluster}:Destinations:principal:Address";

    private static Dictionary<string, string?> CriarDestinos(string endereco) => new()
    {
        [ChaveDestino("auth")] = endereco,
        [ChaveDestino("ia-whatsapp")] = endereco,
        [ChaveDestino("open-finance")] = endereco
    };
}
