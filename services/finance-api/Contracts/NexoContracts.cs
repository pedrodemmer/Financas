using System.Text.Json.Serialization;

namespace Financas.Contracts;

public record EnviarMensagemNexoRequest(string? Texto, Guid? Revisao);
public record NovaConversaNexoRequest(Guid? Revisao);
public record OuvirRespostaChieRequest(Guid? Revisao, int? Indice, bool IncluirTextos = false);
public record AudioRespostaChie(string DisplayText, string SpokenText, string AudioBase64);
public record ConversaNexoResponse(Guid Revisao, IReadOnlyList<MensagemNexo> Mensagens);
public record MensagemNexo(string Autor, string Texto, IReadOnlyList<BlocoNexo> Blocos,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DisplayText = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SpokenText = null);
public record BlocoNexo(string Tipo, string Titulo, IReadOnlyList<string> Linhas);
public record PerguntaChieWhatsApp(string? UserId, string? Message, string? MessageId);
public record RespostaChieWhatsApp(string Reply,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AudioBase64 = null);
