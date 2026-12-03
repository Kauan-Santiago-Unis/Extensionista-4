namespace Aplicativo.Core.Common.Validation;

public static class ValidacaoAbastecimento
{
    public static bool QuantidadeValida(decimal quantidade) =>
        quantidade > 0 && quantidade <= 999999999.999m && decimal.Round(quantidade, 3) == quantidade;
}
