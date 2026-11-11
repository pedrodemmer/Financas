using Financas.Clients;
using Financas.Clients.Auth;
using Financas.Clients.IaWhatsApp;
using Financas.Clients.OpenFinance;
using Microsoft.AspNetCore.Mvc;

namespace Financas.Controllers;

[ApiController]
[Route("api/servicos")]
[Produces("application/json")]
public class ServicosController(
    IAuthClient auth,
    IIaWhatsAppClient iaWhatsApp,
    IOpenFinanceClient openFinance) : ControllerBase
{
    /// <summary>Verifica se os microserviços dos outros devs estão no ar.</summary>
    /// <remarks>Sempre responde 200; cada serviço indica se está disponível ou não.</remarks>
    [HttpGet("status")]
    [ProducesResponseType<IEnumerable<StatusServico>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<StatusServico>>> Status(CancellationToken ct)
    {
        var status = await Task.WhenAll(
            auth.VerificarDisponibilidadeAsync(ct),
            iaWhatsApp.VerificarDisponibilidadeAsync(ct),
            openFinance.VerificarDisponibilidadeAsync(ct));
        return Ok(status);
    }
}
