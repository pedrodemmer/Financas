namespace Financas.MicroServices.IaWhatsApp;

public sealed class DadosWhatsAppOptions
{
    public const string Secao = "DadosWhatsApp";

    public string ApiKey { get; set; } = string.Empty;
    public List<VinculoWhatsApp> Vinculos { get; set; } = [];

    public Guid? ResolverUsuario(string? telefone)
    {
        if (telefone is null || telefone.Length is < 8 or > 15 || telefone[0] == '0' || !telefone.All(char.IsAsciiDigit))
            return null;

        var vinculos = Vinculos.Where(item => item.Telefone == telefone).Take(2).ToArray();
        return vinculos.Length == 1 && Guid.TryParse(vinculos[0].UsuarioId, out var usuarioId) && usuarioId != Guid.Empty
            ? usuarioId : null;
    }
}

public sealed class VinculoWhatsApp
{
    public string Telefone { get; set; } = string.Empty;
    public string UsuarioId { get; set; } = string.Empty;
}
