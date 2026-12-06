namespace Aplicativo.Core.Common.Validation;

public static class ValidacaoFinanceira
{
    private static readonly TimeZoneInfo FusoSaoPaulo = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public static bool ValorMonetarioPositivo(decimal valor) =>
        valor > 0 && valor <= 9999999999999999.99m && decimal.Round(valor, 2) == valor;

    public static DateOnly DataLocal(DateTime instanteUtc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(instanteUtc, FusoSaoPaulo));

    public static DateTime InicioDiaEmUtc(DateOnly dia)
    {
        var inicio = dia.ToDateTime(TimeOnly.MinValue);
        // No início do horário de verão, a primeira hora do dia local não existia.
        if (FusoSaoPaulo.IsInvalidTime(inicio))
            inicio = inicio.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(inicio, FusoSaoPaulo);
    }

    public static bool PrimeiroVencimentoValido(DateOnly vencimento, int parcelas) =>
        parcelas is >= 1 and <= 360 && vencimento != DateOnly.MinValue &&
        vencimento <= DateOnly.MaxValue.AddMonths(1 - parcelas);
}
