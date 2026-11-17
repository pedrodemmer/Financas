using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.Swagger;

namespace Financas.Tests.Api;

public class SwaggerTests
{
    [Fact]
    public void Documento_DeclaraEsquemaBearerParaOBotaoAuthorize()
    {
        using var factory = new ApiFactory();
        var swagger = factory.Services.GetRequiredService<ISwaggerProvider>();

        var documento = swagger.GetSwagger("v1");

        documento.Components!.SecuritySchemes.Should().ContainKey("Bearer");
        var esquema = documento.Components.SecuritySchemes!["Bearer"];
        esquema.Type.Should().Be(SecuritySchemeType.Http);
        esquema.Scheme.Should().Be("bearer");
        documento.Security.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Transacoes_SemToken_Retorna401()
    {
        using var factory = new ApiFactory { UsarJwtReal = true };
        using var client = factory.CreateClient();

        var resposta = await client.GetAsync($"/api/transacoes/{Guid.NewGuid()}");

        resposta.StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
    }
}
