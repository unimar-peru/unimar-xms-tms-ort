using Unimar.Xms.Adapters.Common.Validation;
using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Validation;

/// <summary>Reglas de las citas (R-06): las tres presentes y en orden retiro &lt; llenado &lt; ingreso a puerto ≤ cut-off.</summary>
public static class OrderScheduleSpecifications
{
    /// <summary>Error de citas fuera de orden.</summary>
    public static readonly Error Incoherent = new("ort06.schedule.incoherent", "Las citas son incoherentes: se exige retiro del vacío < llenado < ingreso a puerto ≤ cut-off.");

    /// <summary>Las citas presentes y coherentes; solo evalúa el orden si las tres están.</summary>
    public static Specification<Ort06Candidate> Schedule { get; } = Specification<Ort06Candidate>.From(candidate =>
    {
        var citas = candidate.Data.Appointments;
        var errors = new List<Error>();
        Require(errors, citas?.DepotPickup, "citas.retiroVacio");
        Require(errors, citas?.Filling, "citas.llenado");
        Require(errors, citas?.PortEntry, "citas.ingresoPuerto");
        if (errors.Count == 0 && !IsOrdered(citas!))
        {
            errors.Add(Incoherent);
        }

        return errors;
    });

    private static void Require(List<Error> errors, Ort06Window? window, string field)
    {
        if (window?.Start is null)
        {
            errors.Add(new Error("ort06.field.required", $"Falta el dato obligatorio «{field}».", field));
        }
    }

    private static bool IsOrdered(Ort06Appointments citas)
    {
        var retiro = citas.DepotPickup!.Start!.Value;
        var llenado = citas.Filling!.Start!.Value;
        var ingreso = citas.PortEntry!.Start!.Value;
        return retiro < llenado && llenado < ingreso && (citas.CutOff is not { } cutOff || ingreso <= cutOff);
    }
}
