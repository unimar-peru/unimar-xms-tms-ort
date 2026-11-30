namespace Unimar.Xms.Domain.Common;

/// <summary>Error como valor (ADR-0041 §B): un código estable para máquinas y un mensaje para personas.</summary>
/// <param name="Code">Código estable del motivo.</param>
/// <param name="Message">Mensaje legible, sin datos personales ni secretos (S-34).</param>
/// <param name="Field">Dato de la orden al que se refiere el error, si es uno solo.</param>
public readonly record struct Error(string Code, string Message, string? Field = null)
{
    /// <summary>
    /// Todos los hallazgos cuando este error resume varios (validación y homologación no paran en el primero); vacío si es un
    /// error simple.
    /// </summary>
    public IReadOnlyList<Error> Findings
    {
        get => field ?? [];
        init;
    }

    /// <summary>Los hallazgos individuales: <see cref="Findings"/> si resume varios, o solo este error.</summary>
    public IReadOnlyList<Error> Flatten() => Findings.Count > 0 ? Findings : [this];
}
