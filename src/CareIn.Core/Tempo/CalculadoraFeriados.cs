namespace CareIn.Core.Tempo;

/// <summary>Os feriados nacionais brasileiros de um ano. Função PURA, adaptada da do Nexora (cópia,
/// não referência). Os móveis derivam da Páscoa (algoritmo anônimo gregoriano de Meeus/Butcher).
/// Carnaval é ponto facultativo, e vem marcado assim: a clínica importa e apaga o que não fecha.</summary>
public static class CalculadoraFeriados
{
    public static DateOnly Pascoa(int ano)
    {
        int a = ano % 19, b = ano / 100, c = ano % 100, d = b / 4, e = b % 4;
        int f = (b + 8) / 25, g = (b - f + 1) / 3, h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int mes = (h + l - 7 * m + 114) / 31;
        int dia = ((h + l - 7 * m + 114) % 31) + 1;
        return new DateOnly(ano, mes, dia);
    }

    public static IReadOnlyList<(DateOnly Data, string Nome)> Nacionais(int ano)
    {
        var pascoa = Pascoa(ano);
        return
        [
            (new DateOnly(ano, 1, 1), "Confraternização Universal"),
            (pascoa.AddDays(-48), "Carnaval (ponto facultativo)"),
            (pascoa.AddDays(-47), "Carnaval (ponto facultativo)"),
            (pascoa.AddDays(-2), "Sexta-feira Santa"),
            (new DateOnly(ano, 4, 21), "Tiradentes"),
            (new DateOnly(ano, 5, 1), "Dia do Trabalho"),
            (pascoa.AddDays(60), "Corpus Christi"),
            (new DateOnly(ano, 9, 7), "Independência do Brasil"),
            (new DateOnly(ano, 10, 12), "Nossa Senhora Aparecida"),
            (new DateOnly(ano, 11, 2), "Finados"),
            (new DateOnly(ano, 11, 15), "Proclamação da República"),
            (new DateOnly(ano, 11, 20), "Dia da Consciência Negra"),
            (new DateOnly(ano, 12, 25), "Natal"),
        ];
    }
}
