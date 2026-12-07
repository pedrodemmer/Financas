namespace Financas.Models;

public sealed class ConversaNexo
{
    public Guid UsuarioId { get; set; }
    public Guid Revisao { get; set; }
    public string Historico { get; set; } = "[]";
}
