using Financas.Contracts;
using Financas.MicroServices.IaWhatsApp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Financas.Controllers;

[ApiController]
[Authorize(AuthenticationSchemes = DadosWhatsAppAuthenticationHandler.Esquema)]
[Route("api/integracoes/whatsapp/users/{telefone}/financial-snapshot")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class WhatsAppSnapshotController(
    IOptions<DadosWhatsAppOptions> options, ConsultaSnapshotWhatsApp consulta) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<WhatsAppFinancialSnapshot>> Obter(string telefone, CancellationToken ct)
    {
        if (options.Value.ResolverUsuario(telefone) is not { } usuarioId)
            return NotFound();

        return Ok(await consulta.ObterAsync(telefone, usuarioId, ct));
    }
}
