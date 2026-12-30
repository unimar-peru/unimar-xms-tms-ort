using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Unimar.Shells.Net.Factory.Impl;
using Unimar.Shells.Net.Factory.Interfaces;
using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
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
/// Anulación «C» (R-02, RF-XMS-006): la orden íntegra del alta con el evento <c>C</c>, como la pide LOGAWARE. El motivo viaja en
/// <c>notas</c>, delante de las notas de la orden (propuesta: ORT-06 no documenta un campo de motivo, B-12); si no caben los dos, solo el
/// motivo.
/// </summary>
public sealed class CancelTranslation(UpsertTranslation upsert) : IActionTranslation
{
    /// <summary>Evento de anulación de ORT-06.</summary>
    public const string CancelEvent = "C";

    /// <inheritdoc />
    public Result<Ort06Order> Translate(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var order = upsert.Translate(request);
        return order.IsFailure
            ? order
            : Result<Ort06Order>.Success(order.Value with { Event = CancelEvent, Notes = Notes(HomologatedOrderReader.Read(request)?.CancelReason, order.Value.Notes) });
    }

    private static string? Notes(string? reason, string? notes)
    {
        if (reason is null || notes is null)
        {
            return reason ?? notes;
        }

        var both = reason + ServiceOrderSentReader.NotesSeparator + notes;
        return both.Length <= Ort06Limits.Notes ? both : reason;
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
        var upsert = new UpsertTranslation(new RouteTemplateSelector(factory));
        return new Ort06Translator(new Dictionary<OrderAction, IActionTranslation>
        {
            [OrderAction.Upsert] = upsert,
            [OrderAction.Cancel] = new CancelTranslation(upsert),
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
