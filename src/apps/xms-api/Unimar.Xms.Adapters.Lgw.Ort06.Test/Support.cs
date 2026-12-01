using System.Text.Json;
using System.Text.Json.Nodes;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>Datos de ejemplo de la exportación FCL: los mismos casos que las semillas de <c>scripts/dev-infra</c>.</summary>
internal static class Samples
{
    public static readonly AdapterCode Adapter = AdapterCode.Parse("LGW-ORT-06");
    public static readonly TransactionId Tx = TransactionId.Create("TX-2026-ABCDEFGH").Value;

    public static Ort06Options Options(Action<Ort06Options>? change = null)
    {
        var options = new Ort06Options();
        options.ContainerSpecs["40RH"] = new ContainerSpec { NominalVolumeM3 = 67.3m, EstimatedWeightKg = 20000m };
        options.ContainerSpecs["20GP"] = new ContainerSpec { NominalVolumeM3 = 33.2m, EstimatedWeightKg = 18000m };
        options.ContainerSpecs["40HC"] = new ContainerSpec { NominalVolumeM3 = 76.3m };
        change?.Invoke(options);
        return options;
    }

    public static JsonObject Data() => JsonNode.Parse("""
        {
          "tipoOperacion": "EXPO",
          "expediente": " exp-2026-0001 ",
          "booking": "bkg 123456",
          "cliente": { "ruc": "20100412447", "contacto": { "nombre": " Juan Perez ", "correo": "jperez@cliente.pe", "celular": "999-123-456" } },
          "transportista": { "documento": " 20512345671 " },
          "tipoCarga": "REFRIGERADA", "categoriaCarga": "AGRO", "tipoServicio": "EXPO", "centroCosto": "CALLAO",
          "prioridad": "media", "valorReferencial": 150000.505, "refrigerada": true,
          "contenedores": [ { "tipoIso": "40rh", "cantidad": 2, "pesoKg": 52000.5 }, { "tipoIso": "20GP", "cantidad": 1 } ],
          "ubicaciones": { "depositoTemporal": "DEP-CALLAO-01", "planta": "PLA-AGRO-01", "terminal": "TER-APM-01" },
          "citas": {
            "retiroVacio": { "inicio": "2026-12-01T13:00:00Z" },
            "llenado": { "inicio": "2026-12-01T18:00:00Z", "fin": "2026-12-01T20:30:00Z" },
            "ingresoPuerto": { "inicio": "2026-12-02T14:00:00Z" },
            "cutOff": "2026-12-02T22:00:00Z"
          },
          "notas": " Carga delicada ",
          "maritimo": { "naviera": "msc", "nave": "msc anna", "viaje": "fx123a", "etd": "2026-12-04T05:00:00Z", "pol": "pecll", "pod": "nlrtm", "citaDeposito": "CD-77", "citaPuerto": "CP-88" },
          "reefer": { "temperatura": "-0.5", "ventilacion": "15", "coldTreatment": true, "senasa": false, "fumigacion": false, "gasificacion": true, "cartaTemperatura": true }
        }
        """)!.AsObject();

    public static JsonObject Mutate(Action<JsonObject> change)
    {
        var data = Data();
        change(data);
        return data;
    }

    public static OrderRequest Request(JsonObject? data = null, OrderAction action = OrderAction.Upsert, string? erp = "SIM-ACC-001")
    {
        var receipt = new OrderReceipt(
            Adapter, OrderId.Create("ORD-1").Value, OrderVersion.Create(1).Value, Tx, erp is null ? null : ErpCodigo.Create(erp).Value);
        return new OrderRequest(receipt, action, data is null ? null : JsonDocument.Parse(data.ToJsonString()).RootElement) { MessageId = Guid.NewGuid() };
    }

    /// <summary>
    /// La solicitud como llega de SIL: el modelo interno <paramref name="data"/> volcado a la foto de <c>ServiceOrderSent</c> (lo que la foto
    /// no lleva se pierde y lo completan los valores por omisión, D-056).
    /// </summary>
    public static OrderRequest Sent(JsonObject? data = null, OrderAction action = OrderAction.Upsert, string? erp = "SIM-ACC-001")
    {
        var photo = Unimar.Xms.TestSupport.SilPhoto.Build(new Unimar.Xms.TestSupport.SilPhotoSpec { OrderId = "ORD-1", Erp = erp, Order = data ?? Data() });
        return Request(photo, action, erp);
    }

    public static InMemoryCatalog Catalog() => new(
        new Dictionary<(EquivalenceKind, string), Equivalence>
        {
            [(EquivalenceKind.CargoType, "REFRIGERADA")] = new("REFRIGERADA", "TC-REEFER", "Refrigerada"),
            [(EquivalenceKind.CargoType, "SECA")] = new("SECA", "TC-SECA", "Carga seca"),
            [(EquivalenceKind.CargoCategory, "AGRO")] = new("AGRO", "CAT-AGRO", "Agroindustrial"),
            [(EquivalenceKind.ServiceType, "EXPO")] = new("EXPO", "TS-EXPO", "Exportación FCL"),
            [(EquivalenceKind.Unit, "CONTENEDOR")] = new("CONTENEDOR", "UND-CNT", "Contenedor"),
            [(EquivalenceKind.CostCenter, "CALLAO")] = new("CALLAO", "CC-CALLAO", "CC Callao"),
        },
        new Dictionary<string, LocationDetail>
        {
            ["DEP-CALLAO-01"] = new("DEP-CALLAO-01", "DEPOSITO TEMPORAL CALLAO", "Av. Prueba 100, Callao", "070101", "-12.0501", "-77.1402", "DEP01"),
            ["PLA-AGRO-01"] = new("PLA-AGRO-01", "PLANTA AGRO SUR", "Km 12 Panamericana Sur, Lurín", "150119", "-12.2801", "-76.8801", null),
            ["TER-APM-01"] = new("TER-APM-01", "TERMINAL APM CALLAO", "Av. Contralmirante Mora 1000, Callao", "070101", "-12.0401", "-77.1501", "TER01"),
        });
}

internal sealed class InMemoryCatalog(IReadOnlyDictionary<(EquivalenceKind, string), Equivalence> equivalences, IReadOnlyDictionary<string, LocationDetail> places)
    : IEquivalenceCatalog, ILocationDirectory
{
    public int EquivalenceQueries { get; private set; }

    public int LocationQueries { get; private set; }

    public Dictionary<(EquivalenceKind, string), Equivalence> Overrides { get; } = [];

    public Dictionary<string, LocationDetail> PlaceOverrides { get; } = [];

    public InMemoryCatalog Without(EquivalenceKind kind, string code)
    {
        Overrides.Remove((kind, code));
        return new InMemoryCatalog(equivalences.Where(pair => pair.Key != (kind, code)).ToDictionary(pair => pair.Key, pair => pair.Value), places);
    }

    public InMemoryCatalog WithEquivalence(EquivalenceKind kind, Equivalence value) =>
        new(equivalences.Append(new(((kind, value.SilCode)), value)).GroupBy(pair => pair.Key).ToDictionary(g => g.Key, g => g.Last().Value), places);

    public InMemoryCatalog WithPlace(LocationDetail place) =>
        new(equivalences, places.Append(new(place.Code, place)).GroupBy(pair => pair.Key).ToDictionary(g => g.Key, g => g.Last().Value));

    public InMemoryCatalog WithoutPlace(string code) =>
        new(equivalences, places.Where(pair => pair.Key != code).ToDictionary(pair => pair.Key, pair => pair.Value));

    public Task<EquivalenceSet> ResolveAsync(AdapterCode adapter, IReadOnlyCollection<EquivalenceRequest> requests, CancellationToken cancellationToken)
    {
        EquivalenceQueries++;
        var found = requests
            .Where(r => equivalences.ContainsKey((r.Kind, r.SilCode)))
            .ToDictionary(r => r, r => equivalences[(r.Kind, r.SilCode)]);
        return Task.FromResult(new EquivalenceSet(found));
    }

    public Task<IReadOnlyDictionary<string, LocationDetail>> ResolveAsync(IReadOnlyCollection<string> placeCodes, CancellationToken cancellationToken)
    {
        LocationQueries++;
        IReadOnlyDictionary<string, LocationDetail> found = placeCodes.Where(places.ContainsKey).Distinct().ToDictionary(code => code, code => places[code]);
        return Task.FromResult(found);
    }
}

internal static class Outcomes
{
    public static Error ErrorOf(Result<OrderRequest> result) => result.Error;
}
