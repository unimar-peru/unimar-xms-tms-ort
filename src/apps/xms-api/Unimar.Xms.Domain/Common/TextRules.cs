namespace Unimar.Xms.Domain.Common;

/// <summary>Reglas de texto compartidas por los identificadores del dominio.</summary>
internal static class TextRules
{
    /// <summary>Texto no vacío, sin espacios en los extremos, sin caracteres de control y de a lo sumo <paramref name="maxLength"/>.</summary>
    internal static bool IsIdentifier(string? value, int maxLength) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length <= maxLength
        && value.Trim().Length == value.Length
        && !value.Any(char.IsControl);
}
