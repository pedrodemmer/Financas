namespace Financas.Services.Nexo;

internal sealed class AudioChie
{
    public const int LimiteBytes = 25_000_000;
    public const int LimiteRequisicao = LimiteBytes + 65_536;

    private static readonly byte[] CabecalhoWebm = [0x1a, 0x45, 0xdf, 0xa3];

    private AudioChie(IFormFile arquivo, string extensao, string tipo)
    {
        Arquivo = arquivo;
        Extensao = extensao;
        Tipo = tipo;
    }

    public IFormFile Arquivo { get; }
    public string Extensao { get; }
    public string Tipo { get; }

    public static async Task<AudioChie> LerAsync(IFormFile? arquivo, bool whatsapp, CancellationToken ct)
    {
        if (arquivo is null || arquivo.Length == 0)
            throw new ChieAudioInvalidoException("Envie um arquivo de áudio.");
        if (arquivo.Length > LimiteBytes)
            throw new ChieAudioInvalidoException("O áudio deve ter até 25 MB.", StatusCodes.Status413PayloadTooLarge);

        var extensao = Path.GetExtension(arquivo.FileName).ToLowerInvariant();
        await using var stream = arquivo.OpenReadStream();
        var cabecalho = new byte[12];
        var lidos = await stream.ReadAtLeastAsync(cabecalho, cabecalho.Length, false, ct);
        var prefixo = cabecalho.AsSpan(0, lidos);
        var tipo = extensao switch
        {
            ".webm" when !whatsapp && prefixo.StartsWith(CabecalhoWebm) => "audio/webm",
            ".wav" when !whatsapp && lidos == 12 && prefixo.StartsWith("RIFF"u8) &&
                prefixo[8..].SequenceEqual("WAVE"u8) => "audio/wav",
            ".ogg" when whatsapp && prefixo.StartsWith("OggS"u8) => "audio/ogg",
            _ => throw new ChieAudioInvalidoException(whatsapp
                ? "Envie um áudio OGG válido."
                : "Envie um áudio WebM ou WAV válido.")
        };
        return new AudioChie(arquivo, extensao, tipo);
    }
}

internal sealed class EntradaChie
{
    public EntradaChie(string texto) => Texto = texto;
    public EntradaChie(AudioChie audio) => Audio = audio;

    public string? Texto { get; }
    public AudioChie? Audio { get; }
}

internal sealed class ChieAudioInvalidoException(
    string mensagem, int statusCode = StatusCodes.Status400BadRequest) : Exception(mensagem)
{
    public int StatusCode { get; } = statusCode;
}
