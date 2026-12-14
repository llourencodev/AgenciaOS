using System.Globalization;

namespace AgenciaOS.Services.Financeiro;

/// <summary>
/// Datas do financeiro. Competência, emissão e vencimento são datas "de calendário" (sem hora):
/// ficam gravadas à meia-noite UTC do próprio dia, para não mudarem de dia na conversão de fuso.
/// "Hoje" é o dia corrente em Brasília, não em UTC.
/// </summary>
public static class DataFinanceira
{
    private static readonly TimeZoneInfo Brasilia = CarregarFuso();

    private static TimeZoneInfo CarregarFuso()
    {
        foreach (var id in new[] { "America/Sao_Paulo", "E. South America Standard Time" })
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (TimeZoneNotFoundException) { } catch (InvalidTimeZoneException) { }
        return TimeZoneInfo.CreateCustomTimeZone("BRT", TimeSpan.FromHours(-3), "Brasília", "Brasília");
    }

    public static readonly CultureInfo PtBr = new("pt-BR");

    /// <summary>Dia corrente em Brasília (meia-noite, Kind=Utc).</summary>
    public static DateTime Hoje => Dia(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Brasilia));

    /// <summary>Normaliza para o dia (meia-noite, Kind=Utc), sem conversão de fuso.</summary>
    public static DateTime Dia(DateTime d) => DateTime.SpecifyKind(d.Date, DateTimeKind.Utc);

    public static DateTime InicioMes(int ano, int mes) => new(ano, mes, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Mesmo dia N meses depois (ajusta para o último dia em meses mais curtos).</summary>
    public static DateTime SomarMeses(DateTime d, int meses) => Dia(d.AddMonths(meses));
}

/// <summary>Valores monetários digitados no padrão brasileiro ("1.234,56") ou com ponto decimal ("1234.56").</summary>
public static class Dinheiro
{
    public static bool TryParse(string? texto, out decimal valor)
    {
        valor = 0;
        if (string.IsNullOrWhiteSpace(texto)) return false;
        var t = texto.Trim().Replace("R$", "").Replace(" ", "").Replace(" ", "");
        var virgula = t.LastIndexOf(',');
        var ponto = t.LastIndexOf('.');
        if (virgula >= 0 && ponto >= 0)
            t = virgula > ponto ? t.Replace(".", "").Replace(',', '.') : t.Replace(",", "");
        else if (virgula >= 0)
            t = t.Replace(',', '.');
        else if (ponto >= 0 && (t.Count(c => c == '.') > 1 || t.Length - ponto - 1 == 3))
            t = t.Replace(".", ""); // "1.234.567" ou "1.500" = separador de milhares (padrão brasileiro)
        if (!decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out valor))
            return false;
        valor = Math.Round(valor, 2, MidpointRounding.AwayFromZero);
        return true;
    }

    public static string Formatar(decimal v) => v.ToString("C2", DataFinanceira.PtBr);
    /// <summary>Para preencher campos de formulário: "1234,56".</summary>
    public static string Campo(decimal v) => v.ToString("0.00", DataFinanceira.PtBr);
}
