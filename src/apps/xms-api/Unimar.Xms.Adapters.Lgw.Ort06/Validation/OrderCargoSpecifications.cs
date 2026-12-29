using Unimar.Xms.Adapters.Common.Validation;
using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Validation;

/// <summary>Reglas de las líneas de carga (R-04, R-05): tipo, cantidad, y peso y volumen mayores que cero, declarados o estimables.</summary>
public static class OrderCargoSpecifications
{
    /// <summary>Al menos una línea y cada línea completa.</summary>
    public static Specification<Ort06Candidate> Lines { get; } = Specification<Ort06Candidate>.From(candidate =>
    {
        var lines = candidate.Data.Containers;
        if (lines is null || lines.Count == 0)
        {
            return [new Error("ort06.cargo.missing", "La orden no trae contenedores: falta al menos una línea de carga.")];
        }

        return [.. lines.SelectMany((line, index) => CheckLine(line, index + 1, candidate.Options))];
    });

    private static IEnumerable<Error> CheckLine(Ort06ContainerLine line, int number, Ort06Options options)
    {
        var where = $"contenedores[{number}]";
        if (string.IsNullOrWhiteSpace(line.IsoType))
        {
            yield return new Error("ort06.cargo.type.missing", $"{where}: falta el tipo ISO del contenedor.");
        }

        if (line.Quantity is not (> 0 and <= Ort06Limits.Quantity))
        {
            yield return new Error("ort06.cargo.quantity.invalid", $"{where}: la cantidad debe ser un entero mayor que cero de hasta 8 dígitos.");
        }

        var spec = line.IsoType is null ? null : options.SpecOf(line.IsoType.Trim());
        foreach (var error in CheckWeight(line, where, spec).Concat(CheckEmptyWeight(line, where, spec)).Concat(CheckVolume(line, where, spec)))
        {
            yield return error;
        }
    }

    private static IEnumerable<Error> CheckWeight(Ort06ContainerLine line, string where, ContainerSpec? spec)
    {
        if (line.WeightKg is { } declared)
        {
            if (declared <= 0 || declared > Ort06Limits.Weight)
            {
                yield return new Error("ort06.cargo.weight.invalid", $"{where}: el peso debe ser mayor que cero y caber en NUMERIC(12,2).");
            }
        }
        else if (spec?.EstimatedWeightKg is not > 0)
        {
            yield return new Error("ort06.cargo.weight.missing", $"{where}: falta el peso y no hay peso estimado para el tipo de contenedor.");
        }
        else if (Exceeds(spec.EstimatedWeightKg.Value, line.Quantity, Ort06Limits.Weight))
        {
            yield return new Error("ort06.cargo.weight.invalid", $"{where}: el peso estimado (peso por contenedor × cantidad) debe caber en NUMERIC(12,2); declare el peso.", where);
        }
    }

    private static IEnumerable<Error> CheckEmptyWeight(Ort06ContainerLine line, string where, ContainerSpec? spec)
    {
        if (spec?.EmptyWeightKg is { } empty && Exceeds(empty, line.Quantity, Ort06Limits.Weight))
        {
            yield return new Error("ort06.cargo.weight.invalid", $"{where}: el peso de los contenedores vacíos (peso por contenedor × cantidad) debe caber en NUMERIC(12,2).", where);
        }
    }

    private static IEnumerable<Error> CheckVolume(Ort06ContainerLine line, string where, ContainerSpec? spec)
    {
        if (line.VolumeM3 is { } declared)
        {
            if (declared <= 0 || declared > Ort06Limits.Volume)
            {
                yield return new Error("ort06.cargo.volume.invalid", $"{where}: el volumen debe ser mayor que cero y caber en NUMERIC(8,2).");
            }
        }
        else if (spec?.NominalVolumeM3 is not > 0)
        {
            yield return new Error("ort06.cargo.volume.missing", $"{where}: falta el volumen y no hay capacidad nominal para el tipo de contenedor.");
        }
        else if (Exceeds(spec.NominalVolumeM3, line.Quantity, Ort06Limits.Volume))
        {
            yield return new Error("ort06.cargo.volume.invalid", $"{where}: el volumen estimado (capacidad nominal × cantidad) debe caber en NUMERIC(8,2); declare el volumen.", where);
        }
    }

    // Una cantidad ausente o fuera de rango ya tiene su propio error: no se multiplica por ella.
    private static bool Exceeds(decimal perUnit, int? quantity, decimal limit) =>
        quantity is > 0 and <= Ort06Limits.Quantity && Math.Round(perUnit * quantity.Value, 2, MidpointRounding.AwayFromZero) > limit;
}
