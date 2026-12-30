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
        options.CustomsOffices["PECLL"] = "118";
        options.CustomsOffices["PEPAI"] = "046";
        options.CustomsRegimes["EXPO"] = "40";
        change?.Invoke(options);
        return options;
    }

    public static JsonObject Data() => JsonNode.Parse("""
        {
          "tipoOperacion": "EXPO",
          "expediente": " exp-2026-0001 ",
          "booking": "bkg 123456",
          "cliente": { "codigo": "CLI-0001", "ruc": "20100412447", "contacto": { "nombre": " Juan Perez ", "correo": "jperez@cliente.pe", "celular": "999-123-456" } },
          "transportista": { "codigo": "TRA-0001", "ruc": "20512345671" },
          "tipoCarga": "PALTA-HASS", "tipoCargaNombre": "Palta Hass", "categoriaCarga": "AGRO", "categoriaCargaNombre": "Agro", "tipoServicio": "EXPO", "centroCosto": "CALLAO",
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
        var json = data?.DeepClone().AsObject();
        string? sender = null;
        if (json?["dispatch"] is JsonObject dispatch && dispatch.Remove("senderEmail", out var email) && action == OrderAction.Upsert)
        {
            // Como OrderRequestFactory: el correo de quien transfiere viaja fuera de los datos de la orden; el envío guardado, que es de donde
            // sale la anulación, no lo tiene.
            sender = email?.GetValue<string>();
        }

        return new OrderRequest(receipt, action, json is null ? null : JsonDocument.Parse(json.ToJsonString()).RootElement)
        {
            MessageId = Guid.NewGuid(),
            SenderEmail = sender,
        };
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

    /// <summary>Un alta como <see cref="Sent"/>, transferida por un usuario con ese correo; nulo, el evento no lo trae.</summary>
    public static OrderRequest SentBy(string? senderEmail, JsonObject? data = null, string erp = "SIM-ACC-001") =>
        Sent(data, erp: erp) with { SenderEmail = senderEmail };

    /// <summary>La anulación como la pide XMS: la foto del envío guardado y, aparte, el correo de quien anula.</summary>
    public static OrderRequest Cancellation(JsonObject? data = null, string erp = "SIM-ACC-001", string? senderEmail = Unimar.Xms.TestSupport.SilPhoto.CancellerEmail) =>
        Sent(data, OrderAction.Cancel, erp) with { SenderEmail = senderEmail };

    /// <summary>
    /// Los datos de una anulación «C» en el modelo interno: la orden completa con ese cliente (código y RUC de SIL, sin contacto) y, si se
    /// indica, el motivo.
    /// </summary>
    public static JsonObject CancelData(string? reason = null, string? code = "CLI-0001", string? ruc = "20100412447")
    {
        var customer = new JsonObject();
        if (code is not null)
        {
            customer["codigo"] = code;
        }

        if (ruc is not null)
        {
            customer["ruc"] = ruc;
        }

        var data = Mutate(d => d["cliente"] = customer);
        if (reason is not null)
        {
            data["motivoAnulacion"] = reason;
        }

        return data;
    }

    /// <summary>El homologador con las tres fuentes en memoria del catálogo dado.</summary>
    public static Ort06Homologator Homologator(InMemoryCatalog catalog, Ort06Options? options = null) =>
        new(new Ort06Sources(catalog, catalog, catalog), options ?? Options());

    /// <summary>
    /// Los mapeos de cliente y transportista: los mismos casos que <c>lgw-ort06-homologacion.sql</c> (código y RUC, solo RUC, RUC de
    /// LOGAWARE inexistente, RUC mapeado inválido, dado de baja y el cliente del ejemplo del AsyncAPI 0.8.0).
    /// </summary>
    public static IReadOnlyList<PartyRow> Parties() =>
    [
        new(PartyKind.Customer, new("CLI-0001", "20100412447", "20100412447", "CLIENTE DE PRUEBA SAC")),
        new(PartyKind.Customer, new("CLI-000245", "20512345678", "20512345671", "AGRICOLA DEL NORTE DE PRUEBA SAC")),
        new(PartyKind.Customer, new(null, "20601234565", "20512345671", "CLIENTE SOLO CON RUC SAC")),
        new(PartyKind.Customer, new("CLI-NOLGW", "20100000009", "20100000009", "CLIENTE SIN ALTA EN LOGAWARE SAC")),
        new(PartyKind.Customer, new("CLI-RUCMALO", "20100412448", "20100412448", "CLIENTE CON RUC MAL MAPEADO SAC")),
        new(PartyKind.Customer, new("CLI-BAJA", null, "20100412447", "CLIENTE DADO DE BAJA SAC"), Active: false),
        new(PartyKind.Carrier, new("TRA-0001", "20512345671", "20512345671", "TRANSPORTES DE PRUEBA SAC")),
        new(PartyKind.Carrier, new("TRA-0002", null, "20601234565", "TRANSPORTES DEL NORTE DE PRUEBA SAC")),
        new(PartyKind.Carrier, new(null, "20601234565", "20601234565", "TRANSPORTES SOLO CON RUC SAC")),
        new(PartyKind.Carrier, new("TRA-NOLGW", "20600000005", "20600000005", "TRANSPORTES SIN ALTA EN LOGAWARE SAC")),
        new(PartyKind.Carrier, new("TRA-BAJA", null, "20512345671", "TRANSPORTES DADOS DE BAJA SAC"), Active: false),
    ];

    public static InMemoryCatalog Catalog() => new(
        new Dictionary<(EquivalenceKind, string), Equivalence>
        {
            [(EquivalenceKind.CargoCategory, "AGRO")] = new("AGRO", "CAT-AGRO", "Agroindustrial"),
            [(EquivalenceKind.ServiceType, "EXPO")] = new("EXPO", "EXPO", "EXPO"),
            [(EquivalenceKind.Unit, "CONTENEDOR")] = new("CONTENEDOR", "CNT", "CNT"),
            [(EquivalenceKind.CostCenter, "CALLAO")] = new("CALLAO", "CC-CALLAO", "CC Callao"),
        },
        new Dictionary<string, LocationDetail>
        {
            ["DEP-CALLAO-01"] = new("DEP-CALLAO-01", "DEPOSITO TEMPORAL CALLAO", "Av. Prueba 100, Callao", "070101", "-12.0501", "-77.1402", "DEP01"),
            ["PLA-AGRO-01"] = new("PLA-AGRO-01", "PLANTA AGRO SUR", "Km 12 Panamericana Sur, Lurín", "150119", "-12.2801", "-76.8801", null),
            ["TER-APM-01"] = new("TER-APM-01", "TERMINAL APM CALLAO", "Av. Contralmirante Mora 1000, Callao", "070101", "-12.0401", "-77.1501", "TER01"),
        },
        Parties());
}

/// <summary>Una fila de una tabla de mapeo en memoria.</summary>
internal sealed record PartyRow(PartyKind Kind, PartyMapping Mapping, bool Active = true);

internal sealed class InMemoryCatalog(
    IReadOnlyDictionary<(EquivalenceKind, string), Equivalence> equivalences,
    IReadOnlyDictionary<string, LocationDetail> places,
    IReadOnlyList<PartyRow> parties)
    : IEquivalenceCatalog, ILocationDirectory, IPartyMappings
{
    public int EquivalenceQueries { get; private set; }

    public int LocationQueries { get; private set; }

    /// <summary>Las consultas de mapeo de terceros, en orden.</summary>
    public List<PartyMappingQuery> PartyRequests { get; } = [];

    public Dictionary<(EquivalenceKind, string), Equivalence> Overrides { get; } = [];

    /// <summary>Los lugares proyectados con id de MDM, en orden de llegada; los demás solo tienen código, como los sembrados a mano.</summary>
    public IReadOnlyList<ReferencedLocation> Projected { get; init; } = [];

    private CodedLocation? Coded(string code)
    {
        if (Projected.LastOrDefault(l => l.Detail.Code == code) is { } last)
        {
            return new CodedLocation(last.Active, last.Detail);
        }

        return places.TryGetValue(code, out var place) ? new CodedLocation(true, place) : null;
    }

    public InMemoryCatalog Without(EquivalenceKind kind, string code)
    {
        Overrides.Remove((kind, code));
        return new InMemoryCatalog(equivalences.Where(pair => pair.Key != (kind, code)).ToDictionary(pair => pair.Key, pair => pair.Value), places, parties);
    }

    public InMemoryCatalog WithEquivalence(EquivalenceKind kind, Equivalence value) =>
        new(equivalences.Append(new(((kind, value.SilCode)), value)).GroupBy(pair => pair.Key).ToDictionary(g => g.Key, g => g.Last().Value), places, parties);

    public InMemoryCatalog WithPlace(LocationDetail place) =>
        new(equivalences, places.Append(new(place.Code, place)).GroupBy(pair => pair.Key).ToDictionary(g => g.Key, g => g.Last().Value), parties);

    /// <summary>El catálogo con estos lugares proyectados de MDM, en orden de llegada.</summary>
    public InMemoryCatalog WithProjected(params ReferencedLocation[] projected) => new(equivalences, places, parties) { Projected = projected };

    public InMemoryCatalog WithoutPlace(string code) =>
        new(equivalences, places.Where(pair => pair.Key != code).ToDictionary(pair => pair.Key, pair => pair.Value), parties);

    /// <summary>El catálogo con una fila de mapeo más (o que reemplaza la de la misma llave).</summary>
    public InMemoryCatalog WithParty(PartyKind kind, PartyMapping value, bool active = true) =>
        new(equivalences, places, [.. parties.Where(row => row.Kind != kind || !SameKey(row.Mapping, value)), new PartyRow(kind, value, active)]);

    /// <summary>El catálogo sin las filas de mapeo que tengan ese código o ese RUC de SIL.</summary>
    public InMemoryCatalog WithoutParty(PartyKind kind, string codeOrTaxId) =>
        new(equivalences, places, [.. parties.Where(row => row.Kind != kind || (row.Mapping.SilCode != codeOrTaxId && row.Mapping.SilTaxId != codeOrTaxId))]);

    private static bool SameKey(PartyMapping a, PartyMapping b) =>
        (a.SilCode is not null && a.SilCode == b.SilCode) || (a.SilTaxId is not null && a.SilTaxId == b.SilTaxId);

    public Task<EquivalenceSet> ResolveAsync(AdapterCode adapter, IReadOnlyCollection<EquivalenceRequest> requests, CancellationToken cancellationToken)
    {
        EquivalenceQueries++;
        var found = requests
            .Where(r => equivalences.ContainsKey((r.Kind, r.SilCode)))
            .ToDictionary(r => r, r => equivalences[(r.Kind, r.SilCode)]);
        return Task.FromResult(new EquivalenceSet(found));
    }

    // Como las tablas: la regla real, y el último lugar proyectado de cada código también en la tabla por código.
    public Task<IReadOnlyDictionary<LocationQuery, LocationMatch>> ResolveAsync(IReadOnlyCollection<LocationQuery> places, CancellationToken cancellationToken)
    {
        LocationQueries++;
        IReadOnlyDictionary<LocationQuery, LocationMatch> found = places.Distinct().ToDictionary(
            place => place,
            place => LocationMatcher.Match(place, [.. Projected.Where(l => l.ReferenceId == place.ReferenceId || l.Detail.Code == place.Code)], Coded(place.Code)));
        return Task.FromResult(found);
    }

    // Como la tabla: comparación exacta, solo lo vigente y por la columna de la llave (código SIL o RUC de SIL).
    public Task<PartyMapping?> ResolveAsync(PartyMappingQuery query, CancellationToken cancellationToken)
    {
        PartyRequests.Add(query);
        var key = query.Key;
        var row = parties.FirstOrDefault(row => row.Kind == query.Kind && row.Active
            && string.Equals(key.Type == PartyKeyType.SilCode ? row.Mapping.SilCode : row.Mapping.SilTaxId, key.Value, StringComparison.Ordinal));
        return Task.FromResult(row?.Mapping);
    }
}

internal static class Outcomes
{
    public static Error ErrorOf(Result<OrderRequest> result) => result.Error;
}
