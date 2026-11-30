using System.Text.Json;
using System.Text.RegularExpressions;

namespace Unimar.Xms.Simulators.Logaware;

/// <summary>
/// Lo obligatorio, los largos y los formatos de ORT-06 según la tabla «Solicitud (request)» del PDF v3 en su versión actualizada
/// (v0.2 de la interfaz: presupuesto como objeto, temperatura, transportista y paquetes). Sirve de
/// <b>contrato ejecutable</b> contra el que las pruebas comprueban lo que envía el adaptador. Lo que el PDF no dice (valores
/// permitidos más allá de los listados, códigos de error) no se inventa (B-02).
/// </summary>
public static partial class OrtContract
{
    private static readonly Dictionary<string, int> Lengths = new(StringComparer.Ordinal)
    {
        ["clienteDctoIdentidadNumero"] = 20, ["dctoReferenciaA"] = 100, ["dctoReferenciaB"] = 100, ["erpCodigo"] = 20,
        ["categoriaCargaCodigoERP"] = 20, ["categoriaCargaNombre"] = 20, ["tipoCargaCodigoERP"] = 20, ["tipoCargaNombre"] = 20,
        ["tipoServicioNombre"] = 20, ["prioridadNombre"] = 20, ["centroCostoCodigo"] = 30, ["contactoNombre"] = 20,
        ["contactoMail"] = 60, ["contactoCelular"] = 20, ["notas"] = 500, ["nombre"] = 60, ["undCantidadNombre"] = 20,
        ["localRecojoNombre"] = 60, ["localRecojoCodigo"] = 20, ["localRecojoDireccion"] = 200, ["localRecojoUbigeo"] = 20,
        ["localRecojoLatitud"] = 25, ["ortRECLocalLongitud"] = 25, ["localEntregaNombre"] = 60, ["localEntregaCodigo"] = 20,
        ["localEntregaDireccion"] = 200, ["localEntregaUbigeo"] = 20, ["localEntregaLatitud"] = 25, ["localEntregaLongitud"] = 25,
        ["transportistaDctoIdentidadNumero"] = 20, ["dctoRef"] = 20, ["presupuestoMonedaAbreviatura"] = 3, ["presupuestoNotas"] = 500,
    };

    private const decimal MaxTemperature = 999_999.99m;

    private static readonly string[] RequiredHeader =
        ["clienteDctoIdentidadNumero", "ftlltl", "valor", "categoriaCargaCodigoERP", "categoriaCargaNombre", "tipoCargaCodigoERP",
         "tipoCargaNombre", "prioridadNombre", "centroCostoCodigo", "puntoaPunto", "entregaTotalUnViaje"];

    [GeneratedRegex(@"^\d{4}-\d\d-\d\dT\d\d:\d\d$", RegexOptions.NonBacktracking, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Minutes();

    [GeneratedRegex(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d$", RegexOptions.NonBacktracking, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Seconds();

    /// <summary>Errores de la cabecera: la anulación exige solo la clave y el cliente; el alta, todo lo obligatorio.</summary>
    public static List<string> Check(JsonElement header)
    {
        var errors = new List<string>();
        if (!header.TryGetProperty("erpCodigo", out var erp) || string.IsNullOrWhiteSpace(erp.GetString()))
        {
            errors.Add("erpCodigo: obligatorio para identificar la orden.");
        }

        if (IsCancel(header))
        {
            Require(errors, header, "clienteDctoIdentidadNumero");
            return errors;
        }

        foreach (var name in RequiredHeader)
        {
            Require(errors, header, name);
        }

        CheckValues(errors, header);
        CheckTemperature(errors, header);
        CheckBudget(errors, header);
        CheckArrays(errors, header);
        return errors;
    }

    private static void CheckTemperature(List<string> errors, JsonElement header)
    {
        if (header.TryGetProperty("temperatura", out var value)
            && (value.ValueKind != JsonValueKind.Number || Math.Abs(value.GetDecimal()) > MaxTemperature))
        {
            errors.Add("temperatura: debe ser numérico y caber en NUMERIC(8,2).");
        }
    }

    /// <summary>El objeto <c>presupuesto</c> (v0.2): si viaja, es un objeto con la moneda de 3 letras y los indicadores booleanos.</summary>
    private static void CheckBudget(List<string> errors, JsonElement header)
    {
        if (!header.TryGetProperty("presupuesto", out var budget))
        {
            return;
        }

        if (budget.ValueKind != JsonValueKind.Object)
        {
            errors.Add("presupuesto: debe ser un objeto.");
            return;
        }

        CheckLengths(errors, budget);
        errors.AddRange(budget.EnumerateObject()
            .Where(p => p.Name.EndsWith("Automatica", StringComparison.Ordinal) && p.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            .Select(p => $"{p.Name}: debe ser booleano."));
    }

    private static void CheckArrays(List<string> errors, JsonElement header)
    {
        foreach (var array in new[] { "carga", "recojo", "entrega", "plan" })
        {
            CheckArray(errors, header, array);
        }
    }

    /// <summary>Si la cabecera es una anulación («C»).</summary>
    public static bool IsCancel(JsonElement header) =>
        header.TryGetProperty("evento", out var value) && value.ValueKind == JsonValueKind.String && value.GetString() == "C";

    private static void CheckValues(List<string> errors, JsonElement header)
    {
        if (header.TryGetProperty("ftlltl", out var modality) && modality.GetString() is not ("F" or "L"))
        {
            errors.Add("ftlltl: debe ser F o L.");
        }

        if (header.TryGetProperty("prioridadNombre", out var priority) && priority.GetString() is not ("ALTA" or "MEDIA" or "BAJA"))
        {
            errors.Add("prioridadNombre: debe ser ALTA, MEDIA o BAJA.");
        }

        CheckDates(errors, header);
    }

    private static void CheckDates(List<string> errors, JsonElement header)
    {
        if (header.TryGetProperty("valor", out var value) && (value.ValueKind != JsonValueKind.Number || value.GetDecimal() < 1))
        {
            errors.Add("valor: debe ser numérico y mayor o igual a 1 PEN.");
        }

        CheckFormat(errors, header, new FormatRule("fechaInicioReq", Seconds()));
        CheckFormat(errors, header, new FormatRule("fechaFinReq", Seconds()));
        CheckLengths(errors, header);
    }

    private static void CheckArray(List<string> errors, JsonElement header, string name)
    {
        if (!header.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array || array.GetArrayLength() == 0)
        {
            errors.Add($"{name}: debe traer al menos un elemento.");
            return;
        }

        foreach (var item in array.EnumerateArray())
        {
            CheckItem(errors, item, name);
        }
    }

    private static void CheckItem(List<string> errors, JsonElement item, string array)
    {
        CheckLengths(errors, item);
        switch (array)
        {
            case "carga":
                RequirePositive(errors, item, ["cantidad", "peso", "volumen"]);
                Require(errors, item, "nombre", "undCantidadNombre");
                break;
            case "recojo":
                Require(errors, item, "localRecojoNombre", "localRecojoDireccion", "localRecojoUbigeo", "localRecojoLatitud", "ortRECLocalLongitud");
                CheckFormat(errors, item, new FormatRule("ventanaHorariaInicio", Minutes()));
                CheckFormat(errors, item, new FormatRule("ventanaHorariaFin", Minutes()));
                break;
            case "entrega":
                Require(errors, item, "localEntregaNombre", "localEntregaDireccion", "localEntregaUbigeo", "localEntregaLatitud", "localEntregaLongitud");
                CheckFormat(errors, item, new FormatRule("ventanaHorariaInicio", Minutes()));
                CheckFormat(errors, item, new FormatRule("ventanaHorariaFin", Minutes()));
                break;
            default:
                CheckLeg(errors, item);
                break;
        }
    }

    private static void CheckLeg(List<string> errors, JsonElement leg)
    {
        Require(errors, leg, "localRecojoNombre", "localEntregaNombre");
        CheckFormat(errors, leg, new FormatRule("localRecojoVentanaHorariaInicio", Minutes()));
        CheckFormat(errors, leg, new FormatRule("localRecojoVentanaHorariaFin", Minutes()));
        CheckFormat(errors, leg, new FormatRule("localEntregaVentanaHorariaInicio", Seconds()));
        CheckFormat(errors, leg, new FormatRule("localEntregaVentanaHorariaFin", Seconds()));
        if (!leg.TryGetProperty("cargas", out var cargas) || cargas.ValueKind != JsonValueKind.Array || cargas.GetArrayLength() == 0)
        {
            errors.Add("plan.cargas: debe traer al menos una carga.");
            return;
        }

        foreach (var cargo in cargas.EnumerateArray())
        {
            Require(errors, cargo, "nombre");
            RequirePositive(errors, cargo, ["cantidad", "peso", "volumen"]);
        }
    }

    private static void Require(List<string> errors, JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            var present = element.TryGetProperty(name, out var value)
                && value.ValueKind != JsonValueKind.Null
                && !(value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()));
            if (!present)
            {
                errors.Add($"{name}: obligatorio.");
            }
        }
    }

    private static void RequirePositive(List<string> errors, JsonElement element, string[] names)
    {
        foreach (var name in names)
        {
            if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || value.GetDecimal() <= 0)
            {
                errors.Add($"{name}: obligatorio y mayor que cero.");
            }
        }
    }

    private static void CheckFormat(List<string> errors, JsonElement element, FormatRule rule)
    {
        if (element.TryGetProperty(rule.Name, out var value) && value.ValueKind == JsonValueKind.String && !rule.Format.IsMatch(value.GetString()!))
        {
            errors.Add($"{rule.Name}: formato de fecha inválido.");
        }
    }

    private sealed record FormatRule(string Name, Regex Format);

    private static void CheckLengths(List<string> errors, JsonElement element)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String && Lengths.TryGetValue(property.Name, out var max) && property.Value.GetString()!.Length > max)
            {
                errors.Add($"{property.Name}: excede {max} caracteres.");
            }
        }
    }
}
