using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Financas.MicroServices.IaWhatsApp;

public sealed class DadosWhatsAppAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<DadosWhatsAppOptions> configuracao) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Esquema = "DadosWhatsApp";
    public const string EsquemaChie = "ChieWhatsApp";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var chave = configuracao.Value.ApiKey;
        var recebida = LerChave();
        if (string.IsNullOrWhiteSpace(chave) || string.IsNullOrWhiteSpace(recebida))
            return Task.FromResult(AuthenticateResult.NoResult());

        var configurada = SHA256.HashData(Encoding.UTF8.GetBytes(chave));
        var hashRecebido = SHA256.HashData(Encoding.UTF8.GetBytes(recebida));
        if (!CryptographicOperations.FixedTimeEquals(configurada, hashRecebido))
            return Task.FromResult(AuthenticateResult.Fail("Chave de integração inválida."));

        var identidade = new ClaimsIdentity(Scheme.Name);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identidade), Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    private string? LerChave()
    {
        var apiKey = Request.Headers["X-Api-Key"];
        if (apiKey.Count != 0)
            return apiKey.Count == 1 ? apiKey[0] : null;

        var authorization = Request.Headers.Authorization;
        return Scheme.Name == EsquemaChie && authorization.Count == 1 &&
            AuthenticationHeaderValue.TryParse(authorization[0], out var header) &&
            string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
            ? header.Parameter : null;
    }
}
