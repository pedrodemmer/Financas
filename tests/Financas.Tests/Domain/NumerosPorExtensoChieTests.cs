using Financas.Services.Nexo;

namespace Financas.Tests.Domain;

public class NumerosPorExtensoChieTests
{
    [Theory]
    [InlineData("0", "zero")]
    [InlineData("1", "um")]
    [InlineData("100", "cem")]
    [InlineData("101", "cento e um")]
    [InlineData("105", "cento e cinco")]
    [InlineData("1.000", "mil")]
    [InlineData("1.100", "mil e cem")]
    [InlineData("1.000.001", "um milhão e um")]
    [InlineData("2.000.000", "dois milhões")]
    [InlineData("2.930,30", "dois mil novecentos e trinta vírgula trinta")]
    [InlineData("17.044,50", "dezessete mil e quarenta e quatro vírgula cinquenta")]
    [InlineData("R$ 2.930,30", "dois mil novecentos e trinta reais e trinta centavos")]
    [InlineData("R$ 17.044,50", "dezessete mil e quarenta e quatro reais e cinquenta centavos")]
    [InlineData("R$ 1,00", "um real")]
    [InlineData("R$ 100,00", "cem reais")]
    [InlineData("R$ 0,50", "cinquenta centavos")]
    [InlineData("R$ 0,00", "zero reais")]
    [InlineData("R$ 1.000.000,00", "um milhão de reais")]
    [InlineData("15,5%", "quinze vírgula cinco por cento")]
    [InlineData("12%", "doze por cento")]
    [InlineData("−0,05 %", "menos zero vírgula zero cinco por cento")]
    [InlineData("3 contas e 10 lançamentos", "três contas e dez lançamentos")]
    [InlineData("٣ contas", "três contas")]
    [InlineData("03/12/2026", "três de dezembro de dois mil e vinte e seis")]
    [InlineData("2026-12-03", "três de dezembro de dois mil e vinte e seis")]
    [InlineData("1 de janeiro de 2027", "primeiro de janeiro de dois mil e vinte e sete")]
    [InlineData("Gastei **R$ 1,01**, ou 15,5% da meta (3 lançamentos)",
        "Gastei um real e um centavo, ou quinze vírgula cinco por cento da meta (três lançamentos)")]
    public void Fala_converte_numeros_por_extenso(string texto, string esperado)
    {
        var fala = ApresentacaoChie.LimparFala(texto);

        fala.Should().Be($"{esperado}.").And.NotMatchRegex(@"\p{Nd}|R\$|%");
        ApresentacaoChie.LimparFala(fala).Should().Be(fala);
    }
}
