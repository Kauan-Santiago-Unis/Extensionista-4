using System.Text.RegularExpressions;

namespace Aplicativo.Core.Common.Validation;

public static class ValidacaoVeiculo
{
    public static string FormatarPlacaParcial(string? texto)
    {
        var caracteres = (texto ?? string.Empty).ToUpperInvariant()
            .Where(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9')
            .Take(7).ToArray();
        var placa = new string(caracteres);
        return placa.Length > 3 ? placa.Insert(3, "-") : placa;
    }

    public static string? NormalizarPlaca(string placa)
    {
        var valor = placa.Trim().ToUpperInvariant().Replace(" ", "");
        return Regex.IsMatch(valor, @"\A[A-Z]{3}-?[0-9][A-Z0-9][0-9]{2}\z")
            ? valor.Replace("-", "").Insert(3, "-")
            : null;
    }

    public static bool CapacidadeValida(decimal capacidade) =>
        capacidade > 0 && capacidade <= 999999999.999m && decimal.Round(capacidade, 3) == capacidade;
}
