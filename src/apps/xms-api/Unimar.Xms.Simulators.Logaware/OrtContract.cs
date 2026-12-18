using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Unimar.Xms.Simulators.Logaware;

/// <summary>
/// El <b>contrato ejecutable</b> de ORT-06, leído del esquema del Swagger de LOGAWARE que el simulador lleva incrustado
/// (<c>Samples/swagger-test-api-ort06.json</c>, extracto literal de <c>/test-api/swagger/v1/swagger.json</c>): el cuerpo es un objeto
/// plano (<c>TransportOrderTransportOperationCriteriaModel</c>) y cada objeto se comprueba contra su esquema: obligatorios
/// (<c>required</c>, sin nulos ni textos vacíos), tipos, <c>nullable</c>, <c>maxLength</c>/<c>minLength</c>,
/// <c>minimum</c>/<c>maximum</c>, fechas <c>date-time</c> (con el lector ISO de .NET, el mismo que usa una API ASP.NET Core) y
/// <b>propiedades desconocidas</b> (<c>additionalProperties: false</c>). LOGAWARE, como API ASP.NET Core, probablemente ignore en silencio
/// un campo desconocido: el simulador lo rechaza a propósito, porque un campo que nadie lee es un dato perdido (como lo fue
/// <c>ortRECLocalLongitud</c>). Lo único que añade al esquema es que la orden traiga <c>erpCodigo</c>, la clave con que el simulador la
/// guarda. Valores permitidos que el Swagger no declara (prioridad, modalidad, indicadores del presupuesto) no se inventan.
/// </summary>
public static class OrtContract
{
    /// <summary>Nombre del recurso incrustado con el extracto del Swagger.</summary>
    public const string SwaggerResource = "swagger-test-api-ort06.json";

    /// <summary>Esquema del cuerpo de ORT-06 en el Swagger.</summary>
    public const string RequestSchema = "TransportOrderTransportOperation.TransportOrderTransportOperationCriteriaModel";

    private const string RefPrefix = "#/components/schemas/";

    private static readonly Lazy<JsonElement> Schemas = new(LoadSchemas);

    /// <summary>El extracto del Swagger tal como se incrustó.</summary>
    public static string Swagger()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(SwaggerResource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// Errores de la orden contra el esquema, con la ruta del campo (<c>localRecojos[0].localRecojoLongitud: obligatorio.</c>). Una
    /// anulación («C») sin <paramref name="cancelRequiresFullOrder"/> exige solo la clave y el cliente (SUPUESTO: el Swagger no
    /// distingue la anulación y declara los mismos 11 obligatorios; es una pregunta abierta a LOGAWARE), pero tampoco admite campos
    /// desconocidos ni valores fuera de tipo o largo.
    /// </summary>
    public static List<string> Check(JsonElement order, bool cancelRequiresFullOrder = false)
    {
        var errors = new List<string>();
        if (order.ValueKind != JsonValueKind.Object)
        {
            errors.Add("La orden debe ser un objeto JSON (ORT-06 recibe una orden plana, sin «cabecera»).");
            return errors;
        }

        if (!order.TryGetProperty("erpCodigo", out var erp) || erp.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(erp.GetString()))
        {
            errors.Add("erpCodigo: obligatorio para identificar la orden.");
        }

        var cancel = IsCancel(order) && !cancelRequiresFullOrder;
        new Walker(errors).Object(new Node(order, Named(RequestSchema), string.Empty), cancel ? ["clienteDctoIdentidadNumero"] : null);
        return errors;
    }

    /// <summary>Si la orden es una anulación («C»).</summary>
    public static bool IsCancel(JsonElement order) =>
        order.ValueKind == JsonValueKind.Object
        && order.TryGetProperty("evento", out var value) && value.ValueKind == JsonValueKind.String && value.GetString() == "C";

    /// <summary>Los nombres de propiedad que el esquema de un objeto admite (para las pruebas).</summary>
    public static IReadOnlyCollection<string> PropertiesOf(string schemaName) =>
        [.. Named(schemaName).GetProperty("properties").EnumerateObject().Select(p => p.Name)];

    /// <summary>Los obligatorios del esquema de un objeto (para las pruebas).</summary>
    public static IReadOnlyCollection<string> RequiredOf(string schemaName) =>
        Named(schemaName).TryGetProperty("required", out var required) ? [.. required.EnumerateArray().Select(r => r.GetString()!)] : [];

    private static JsonElement LoadSchemas()
    {
        using var document = JsonDocument.Parse(Swagger());
        return document.RootElement.GetProperty("components").GetProperty("schemas").Clone();
    }

    private static JsonElement Named(string name) => Schemas.Value.GetProperty(name);

    /// <summary>Un valor con su esquema y la ruta del campo, para los mensajes.</summary>
    private readonly record struct Node(JsonElement Value, JsonElement Schema, string Path);

    /// <summary>Recorre la orden contra el esquema y acumula los errores.</summary>
    private sealed class Walker(List<string> errors)
    {
        public void Object(Node node, string[]? requiredOverride)
        {
            var properties = node.Schema.GetProperty("properties");
            var required = requiredOverride ?? (node.Schema.TryGetProperty("required", out var list) ? [.. list.EnumerateArray().Select(r => r.GetString()!)] : []);
            foreach (var name in required)
            {
                if (!node.Value.TryGetProperty(name, out var present) || IsEmpty(present))
                {
                    errors.Add($"{node.Path}{name}: obligatorio.");
                }
            }

            foreach (var property in node.Value.EnumerateObject())
            {
                if (properties.TryGetProperty(property.Name, out var propertySchema))
                {
                    Value(new Node(property.Value, propertySchema, node.Path + property.Name));
                }
                else
                {
                    errors.Add($"{node.Path}{property.Name}: no existe en el esquema de ORT-06.");
                }
            }
        }

        private void Value(Node node)
        {
            if (node.Value.ValueKind == JsonValueKind.Null)
            {
                if (!(node.Schema.TryGetProperty("nullable", out var nullable) && nullable.ValueKind == JsonValueKind.True))
                {
                    errors.Add($"{node.Path}: no admite null.");
                }

                return;
            }

            if (node.Schema.TryGetProperty("$ref", out var reference))
            {
                Reference(node, reference.GetString()!);
                return;
            }

            switch (node.Schema.GetProperty("type").GetString())
            {
                case "string":
                    Text(node);
                    break;
                case "number":
                case "integer":
                    Number(node);
                    break;
                case "boolean" when node.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False):
                    errors.Add($"{node.Path}: debe ser booleano.");
                    break;
                case "array":
                    List(node);
                    break;
                default:
                    break;
            }
        }

        private void Reference(Node node, string reference)
        {
            if (node.Value.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"{node.Path}: debe ser un objeto.");
                return;
            }

            Object(new Node(node.Value, Named(reference[RefPrefix.Length..]), node.Path + "."), null);
        }

        private void List(Node node)
        {
            if (node.Value.ValueKind != JsonValueKind.Array)
            {
                errors.Add($"{node.Path}: debe ser una lista.");
                return;
            }

            var items = node.Schema.GetProperty("items");
            var index = 0;
            foreach (var item in node.Value.EnumerateArray())
            {
                Value(new Node(item, items, $"{node.Path}[{index++}]"));
            }
        }

        private void Text(Node node)
        {
            if (node.Value.ValueKind != JsonValueKind.String)
            {
                errors.Add($"{node.Path}: debe ser texto.");
                return;
            }

            var text = node.Value.GetString()!;
            if (node.Schema.TryGetProperty("maxLength", out var max) && text.Length > max.GetInt32())
            {
                errors.Add($"{node.Path}: excede {max.GetInt32()} caracteres.");
            }

            if (node.Schema.TryGetProperty("minLength", out var min) && text.Length < min.GetInt32())
            {
                errors.Add($"{node.Path}: debe tener al menos {min.GetInt32()} caracteres.");
            }

            Format(node, text);
        }

        private void Format(Node node, string text)
        {
            var format = node.Schema.TryGetProperty("format", out var declared) ? declared.GetString() : null;
            if (format == "date-time" && !node.Value.TryGetDateTime(out _))
            {
                errors.Add($"{node.Path}: formato de fecha inválido.");
            }

            if (format == "email" && !IsMail(text))
            {
                errors.Add($"{node.Path}: formato de correo inválido.");
            }
        }

        private void Number(Node node)
        {
            if (node.Value.ValueKind != JsonValueKind.Number)
            {
                errors.Add($"{node.Path}: debe ser numérico.");
                return;
            }

            var number = node.Value.GetDouble();
            if (node.Schema.TryGetProperty("minimum", out var min) && number < min.GetDouble())
            {
                errors.Add($"{node.Path}: menor que el mínimo {min.GetDouble().ToString(CultureInfo.InvariantCulture)}.");
            }

            if (node.Schema.TryGetProperty("maximum", out var max) && number > max.GetDouble())
            {
                errors.Add($"{node.Path}: mayor que el máximo {max.GetDouble().ToString(CultureInfo.InvariantCulture)}.");
            }
        }

        private static bool IsMail(string text) =>
            !text.Any(char.IsWhiteSpace) && System.Net.Mail.MailAddress.TryCreate(text, out var address) && address.Address == text;

        private static bool IsEmpty(JsonElement value) =>
            value.ValueKind == JsonValueKind.Null || (value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()));
    }
}
