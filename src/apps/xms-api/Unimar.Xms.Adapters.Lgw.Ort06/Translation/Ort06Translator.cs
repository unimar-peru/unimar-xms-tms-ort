using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Unimar.Shells.Net.Factory.Impl;
using Unimar.Shells.Net.Factory.Interfaces;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Translation;

/// <summary>Una forma de traducir una acción de la orden al cuerpo de ORT-06 (patrón Strategy: alta y reenvío, o anulación).</summary>
public interface IActionTranslation
{
    /// <summary>Traduce la solicitud, o devuelve el error de contrato.</summary>
    Result<Ort06Order> Translate(OrderRequest request);
}

/// <summary>
/// Alta y reenvío completo (R-02, RF-XMS-005): la orden homologada completa con el <c>erpCodigo</c> de la solicitud. Reenviar el
/// mismo código actualiza la orden en LOGAWARE; un código nuevo crea otra. Sin N.° de contenedor ni precintos (RN-ORT-03). La
/// plantilla de tramos la elige la Factory por el modelo homologado (D-052); sin plantilla, rechazo previo.
/// </summary>
public sealed class UpsertTranslation(RouteTemplateSelector selector) : IActionTranslation
{
    /// <summary>Error de una orden homologada que no se puede leer: un defecto del adaptador, no de SIL.</summary>
    public static readonly Error Unreadable = new("ort06.homologated.unreadable", "La orden homologada no se pudo leer para traducirla.");

    /// <inheritdoc />
    public Result<Ort06Order> Translate(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var order = HomologatedOrderReader.Read(request);
        if (order is null)
        {
            return Result<Ort06Order>.Failure(Unreadable);
        }

        var template = selector.Select(order);
        return template.IsFailure
            ? Result<Ort06Order>.Failure(template.Error)
            : Result<Ort06Order>.Success(Ort06OrderMapper.Map(order, template.Value.Build(order)));
    }
}

/// <summary>
/// Anulación «C» (R-02, RF-XMS-006): la misma orden por su <c>erpCodigo</c> con el evento <c>C</c> y el documento del cliente ya mapeado por
/// la homologación (<c>clienteDctoIdentidadNumero</c> es obligatorio y es el de LOGAWARE, no el RUC de SIL, D-061). El motivo viaja en
/// <c>notas</c> del mismo mensaje (propuesta: ORT-06 no documenta un campo de motivo, B-12). <b>Pregunta abierta a LOGAWARE:</b> el
/// esquema del Swagger declara obligatorios 11 campos de cabecera (<c>ftlltl</c>, <c>valor</c>, catálogos, prioridad, centro de costo,
/// <c>puntoaPunto</c>, <c>entregaTotalUnViaje</c>) también para la anulación; si LOGAWARE la rechaza por eso, habrá que enviar la
/// cabecera completa. Hasta que lo confirme, la anulación lleva solo estos cuatro campos.
/// </summary>
public sealed class CancelTranslation : IActionTranslation
{
    /// <summary>Evento de anulación de ORT-06.</summary>
    public const string CancelEvent = "C";

    /// <summary>Error de una anulación homologada que no se puede leer: un defecto del adaptador, no de SIL.</summary>
    public static readonly Error Unreadable = new("ort06.homologated.unreadable", "La anulación homologada no se pudo leer para traducirla.");

    /// <inheritdoc />
    public Result<Ort06Order> Translate(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var cancellation = Read(request);
        return cancellation is null
            ? Result<Ort06Order>.Failure(Unreadable)
            : Result<Ort06Order>.Success(new Ort06Order
            {
                CustomerDocument = cancellation.CustomerDocument,
                ErpCodigo = request.Receipt.ErpCodigo?.Value,
                Event = CancelEvent,
                Notes = TextNormalizer.Clean(cancellation.CancelReason),
            });
    }

    // Sin el documento mapeado no hay anulación que traducir: una solicitud sin homologar no lleva el cliente de LOGAWARE.
    private static HomologatedCancellation? Read(OrderRequest request)
    {
        try
        {
            var cancellation = request.Data is { ValueKind: JsonValueKind.Object } data ? data.Deserialize<HomologatedCancellation>(Ort06OrderDataReader.Options) : null;
            return string.IsNullOrEmpty(cancellation?.CustomerDocument) ? null : cancellation;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Puerto «traducir» de ORT-06 (ACL / Translator, RF-XMS-005 y 006): del modelo resuelto de la orden al cuerpo JSON de ORT-06. El
/// formato de ORT-06 no sale de este adaptador. Elige la traducción por acción, sin <c>switch</c> por sistema.
/// </summary>
public sealed class Ort06Translator(IReadOnlyDictionary<OrderAction, IActionTranslation> translations) : IOrderTranslator
{
    /// <summary>Nombre de la operación en la traza.</summary>
    public const string Operation = "TransportOrder-06";

    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = null,
    };

    /// <summary>El traductor con la Factory que le da el módulo: alta y reenvío con la plantilla que elija, y anulación.</summary>
    public static Ort06Translator Create(IFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        return new Ort06Translator(new Dictionary<OrderAction, IActionTranslation>
        {
            [OrderAction.Upsert] = new UpsertTranslation(new RouteTemplateSelector(factory)),
            [OrderAction.Cancel] = new CancelTranslation(),
        });
    }

    /// <summary>
    /// El traductor sin contenedor de inyección: la misma fuente de reglas que el módulo, con las plantillas creadas por
    /// <see cref="Activator"/>. Lo usan las pruebas y quien arma el adaptador a mano; el host usa <see cref="Create"/> con la
    /// Factory registrada.
    /// </summary>
    public static Ort06Translator Default { get; } = Create(StandaloneFactory());

    private static Factory StandaloneFactory() => new(
        new FactorySetupProvider([new Ort06RouteRules()]),
        new FactoryCreator(type => Activator.CreateInstance(type)!));

    /// <inheritdoc />
    public Result<ProviderCall> Translate(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var order = translations[request.Action].Translate(request);
        return order.IsFailure
            ? Result<ProviderCall>.Failure(order.Error)
            : Result<ProviderCall>.Success(new ProviderCall(Operation, JsonSerializer.Serialize(order.Value, WriteOptions)));
    }
}
