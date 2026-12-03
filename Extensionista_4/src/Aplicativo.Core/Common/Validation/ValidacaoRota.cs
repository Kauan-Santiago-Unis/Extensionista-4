using System.Globalization;

namespace Aplicativo.Core.Common.Validation;

public static class ValidacaoRota
{
    private static readonly CompareInfo ComparadorLocal = CultureInfo.GetCultureInfo("pt-BR").CompareInfo;

    public static string NormalizarLocal(string local) =>
        string.Join(' ', local.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Replace(" /", "/").Replace("/ ", "/");

    public static bool MesmoLocal(string origem, string destino) =>
        ComparadorLocal.Compare(origem, destino, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) == 0;

    public static bool DistanciaValida(decimal distancia) =>
        distancia > 0 && distancia <= 999999999.999m && decimal.Round(distancia, 3) == distancia;
}
