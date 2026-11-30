namespace Unimar.Xms.Adapters.Lgw.Ort06.Validation;

/// <summary>RUC peruano: 11 dígitos y dígito verificador (módulo 11 con los pesos 5,4,3,2,7,6,5,4,3,2), regla R-09.</summary>
public static class Ruc
{
    private const int Length = 11;
    private static readonly int[] Weights = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];

    /// <summary>Si el texto es un RUC con el dígito verificador correcto.</summary>
    public static bool IsValid(string? text)
    {
        if (text is not { Length: Length } || !text.All(char.IsAsciiDigit))
        {
            return false;
        }

        var sum = 0;
        for (var i = 0; i < Weights.Length; i++)
        {
            sum += (text[i] - '0') * Weights[i];
        }

        var check = (Length - (sum % Length)) % 10;
        return text[^1] - '0' == check;
    }
}
