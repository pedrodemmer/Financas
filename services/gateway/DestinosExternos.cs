using Microsoft.Extensions.Configuration;

namespace Financas.Gateway;

internal static class DestinosExternos
{
    private static readonly string[] ClustersExternos = ["auth", "ia-whatsapp", "open-finance"];

    public static void Validar(IConfiguration configuracao, bool isDevelopment)
    {
        foreach (var cluster in ClustersExternos)
        {
            var chave = $"ReverseProxy:Clusters:{cluster}:Destinations:principal:Address";
            var endereco = configuracao[chave];
            if (!Uri.TryCreate(endereco, UriKind.Absolute, out var uri) ||
                (!isDevelopment && uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new InvalidOperationException(
                    $"A configuração '{chave}' deve conter uma URL HTTPS válida fora de Development.");
            }
        }
    }
}
