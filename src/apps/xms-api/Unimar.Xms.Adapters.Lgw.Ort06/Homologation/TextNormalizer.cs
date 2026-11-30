namespace Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

/// <summary>Normalización de textos (R-11): sin caracteres de control, sin espacios en los extremos y en mayúsculas donde corresponde.</summary>
public static class TextNormalizer
{
    /// <summary>El texto sin caracteres de control y recortado; <c>null</c> si queda vacío.</summary>
    public static string? Clean(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var cleaned = new string([.. text.Where(c => !char.IsControl(c))]).Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    /// <summary>Como <see cref="Clean"/> y en mayúsculas (booking, nave y siglas).</summary>
    public static string? Upper(string? text) => Clean(text)?.ToUpperInvariant();

    /// <summary>Solo los dígitos: un celular «sin guiones» (<c>999-123-456</c> pasa a <c>999123456</c>).</summary>
    public static string? Digits(string? text)
    {
        var cleaned = Clean(text);
        return cleaned is null ? null : new string([.. cleaned.Where(char.IsAsciiDigit)]);
    }
}
