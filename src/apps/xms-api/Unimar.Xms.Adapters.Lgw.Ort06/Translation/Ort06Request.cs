using System.Text.Json.Serialization;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Translation;

/// <summary>
/// Cuerpo de <c>POST /api/TransportOrder/TransportOrder-06</c> según el esquema del Swagger de LOGAWARE
/// (<c>TransportOrderTransportOperation.TransportOrderTransportOperationCriteriaModel</c>, <c>/test-api/swagger/v1/swagger.json</c>):
/// un <b>objeto plano</b>, una orden por llamada, sin el envoltorio <c>{"cabecera": [...]}</c> del ejemplo del PDF v3. El esquema
/// declara <c>additionalProperties: false</c>, así que solo viajan nombres del Swagger; el formato de ORT-06 no sale de este adaptador
/// (ACL). Solo se declaran los campos que XMS envía: los que el seguimiento marca «No soportado», sin valor por defecto, se omiten;
/// <c>paquetes[]</c> no se envía hasta que SIL capture contenedores individuales (G-024).
/// </summary>
public sealed record Ort06Order
{
    /// <summary>RUC del cliente (R).</summary>
    [JsonPropertyName("clienteDctoIdentidadNumero")]
    public string? CustomerDocument { get; init; }

    /// <summary>Documento del transportista (O, F-003); solo si SIL lo informa.</summary>
    [JsonPropertyName("transportistaDctoIdentidadNumero")]
    public string? CarrierDocument { get; init; }

    /// <summary>Documento de referencia A: N.° de expediente (F-004; antes llevaba el booking, D-052).</summary>
    [JsonPropertyName("dctoReferenciaA")]
    public string? ReferenceA { get; init; }

    /// <summary>Documento de referencia B: N.° de booking (F-005; antes llevaba el expediente, D-052).</summary>
    [JsonPropertyName("dctoReferenciaB")]
    public string? ReferenceB { get; init; }

    /// <summary>Clave de la orden: reenviarla actualiza, un código nuevo crea (R-01).</summary>
    [JsonPropertyName("erpCodigo")]
    public string? ErpCodigo { get; init; }

    /// <summary>Aire acondicionado (carga refrigerada).</summary>
    [JsonPropertyName("aireAcondicionado")]
    public bool? AirConditioning { get; init; }

    /// <summary>Temperatura en °C (NUMERIC 8,2); solo con carga refrigerada (F-096, por confirmar con LogAware).</summary>
    [JsonPropertyName("temperatura")]
    public decimal? Temperature { get; init; }

    /// <summary>Modalidad F/L (R).</summary>
    [JsonPropertyName("ftlltl")]
    public string? Modality { get; init; }

    /// <summary>Valor comercial estimado en PEN (R, ≥ 1).</summary>
    [JsonPropertyName("valor")]
    public decimal? Value { get; init; }

    /// <summary>Código de la categoría de carga (R).</summary>
    [JsonPropertyName("categoriaCargaCodigoERP")]
    public string? CategoryCode { get; init; }

    /// <summary>Nombre de la categoría de carga (R).</summary>
    [JsonPropertyName("categoriaCargaNombre")]
    public string? CategoryName { get; init; }

    /// <summary>Código del tipo de carga (R).</summary>
    [JsonPropertyName("tipoCargaCodigoERP")]
    public string? CargoTypeCode { get; init; }

    /// <summary>Nombre del tipo de carga (R).</summary>
    [JsonPropertyName("tipoCargaNombre")]
    public string? CargoTypeName { get; init; }

    /// <summary>Nombre del tipo de servicio (O).</summary>
    [JsonPropertyName("tipoServicioNombre")]
    public string? ServiceTypeName { get; init; }

    /// <summary>Prioridad ALTA, MEDIA o BAJA (R).</summary>
    [JsonPropertyName("prioridadNombre")]
    public string? Priority { get; init; }

    /// <summary>Código del centro de costo (R).</summary>
    [JsonPropertyName("centroCostoCodigo")]
    public string? CostCenterCode { get; init; }

    /// <summary>Nombre del contacto del cliente.</summary>
    [JsonPropertyName("contactoNombre")]
    public string? ContactName { get; init; }

    /// <summary>Correo del contacto.</summary>
    [JsonPropertyName("contactoMail")]
    public string? ContactMail { get; init; }

    /// <summary>Celular del contacto, sin guiones.</summary>
    [JsonPropertyName("contactoCelular")]
    public string? ContactMobile { get; init; }

    /// <summary>Un solo lugar de recojo y uno de entrega (R).</summary>
    [JsonPropertyName("puntoaPunto")]
    public bool? PointToPoint { get; init; }

    /// <summary>Entrega total en un solo viaje (R).</summary>
    [JsonPropertyName("entregaTotalUnViaje")]
    public bool? DeliveryInOneTrip { get; init; }

    /// <summary>Inicio requerido (el llenado, F-024), <c>YYYY-MM-DDTHH:MM:SS</c> en hora de Lima.</summary>
    [JsonPropertyName("fechaInicioReq")]
    public string? RequestedStart { get; init; }

    /// <summary>Fin requerido, <c>YYYY-MM-DDTHH:MM:SS</c> en hora de Lima.</summary>
    [JsonPropertyName("fechaFinReq")]
    public string? RequestedEnd { get; init; }

    /// <summary>Notas; en la anulación llevan delante el motivo, si lo hay (propuesta, B-12).</summary>
    [JsonPropertyName("notas")]
    public string? Notes { get; init; }

    /// <summary>Solo <c>C</c> (cancelar) está documentado; alta y reenvío se infieren por <c>erpCodigo</c> (F-027).</summary>
    [JsonPropertyName("evento")]
    public string? Event { get; init; }

    /// <summary>
    /// <c>presupuesto</c>: en el Swagger es una <b>lista</b> de objetos (<c>TransportOrderBudgetCriteriaModel</c>); XMS envía a lo sumo
    /// uno, y ninguno si el seguimiento no indica valor que enviar.
    /// </summary>
    [JsonPropertyName("presupuesto")]
    public IReadOnlyList<Ort06Budget>? Budget { get; init; }

    /// <summary>Líneas de carga de la orden (<c>cargas</c> en el Swagger; <c>carga</c> en el PDF v3).</summary>
    [JsonPropertyName("cargas")]
    public IReadOnlyList<Ort06Cargo>? Cargo { get; init; }

    /// <summary>Lugares de recojo (<c>localRecojos</c> en el Swagger; <c>recojo</c> en el PDF v3).</summary>
    [JsonPropertyName("localRecojos")]
    public IReadOnlyList<Ort06Pickup>? Pickups { get; init; }

    /// <summary>Lugares de entrega (<c>lugarEntregas</c> en el Swagger; <c>entrega</c> en el PDF v3).</summary>
    [JsonPropertyName("lugarEntregas")]
    public IReadOnlyList<Ort06Delivery>? Deliveries { get; init; }

    /// <summary>Tramos (<c>planes</c> en el Swagger; <c>plan</c> en el PDF v3).</summary>
    [JsonPropertyName("planes")]
    public IReadOnlyList<Ort06Leg>? Plan { get; init; }

    /// <summary>Datos adicionales <c>dato01</c> a <c>dato20</c> (R-10): los que la configuración envía, con texto vacío si la orden no trae el dato.</summary>
    [JsonPropertyName("datosAdicionales")]
    public IReadOnlyDictionary<string, string>? AdditionalData { get; init; }
}

/// <summary>
/// Un elemento de <c>presupuesto</c> (Swagger: <c>TransportOrderBudgetCriteriaModel</c>, con <c>presupuestoMonedaAbreviatura</c>
/// obligatoria y los ocho indicadores como <b>texto</b>, no booleanos). Todo es <b>propuesta</b>: el seguimiento de UNILOG no indica
/// hoy ningún valor que enviar y LOGAWARE no ha dicho qué valores admiten los indicadores (pregunta abierta), así que por omisión
/// no viaja; lo que se configure en <c>Xms:Adapters:LGW-ORT-06:Budget</c> viaja tal cual. <c>presupuestoVenta</c> y
/// <c>presupuestoCompra</c> no se envían.
/// </summary>
public sealed record Ort06Budget
{
    /// <summary>Abreviatura ISO de la moneda (STRING 3).</summary>
    [JsonPropertyName("presupuestoMonedaAbreviatura")]
    public string? CurrencyCode { get; init; }

    /// <summary>Notas (STRING 500).</summary>
    [JsonPropertyName("presupuestoNotas")]
    public string? Notes { get; init; }

    /// <summary>Creación automática de la liquidación de venta.</summary>
    [JsonPropertyName("liquidacionVentaCreacionAutomatica")]
    public string? SalesSettlementAutoCreate { get; init; }

    /// <summary>Aprobación automática de la liquidación de venta.</summary>
    [JsonPropertyName("liquidacionVentaAprobacionAutomatica")]
    public string? SalesSettlementAutoApprove { get; init; }

    /// <summary>Creación automática de la orden de venta.</summary>
    [JsonPropertyName("ordenVentaCreacionAutomatica")]
    public string? SalesOrderAutoCreate { get; init; }

    /// <summary>Aprobación automática de la orden de venta.</summary>
    [JsonPropertyName("ordenVentaAprobacionAutomatica")]
    public string? SalesOrderAutoApprove { get; init; }

    /// <summary>Creación automática de la liquidación de compra.</summary>
    [JsonPropertyName("liquidacionCompraCreacionAutomatica")]
    public string? PurchaseSettlementAutoCreate { get; init; }

    /// <summary>Aprobación automática de la liquidación de compra.</summary>
    [JsonPropertyName("liquidacionCompraAprobacionAutomatica")]
    public string? PurchaseSettlementAutoApprove { get; init; }

    /// <summary>Creación automática de la orden de compra.</summary>
    [JsonPropertyName("ordenCompraCreacionAutomatica")]
    public string? PurchaseOrderAutoCreate { get; init; }

    /// <summary>Aprobación automática de la orden de compra.</summary>
    [JsonPropertyName("ordenCompraAprobacionAutomatica")]
    public string? PurchaseOrderAutoApprove { get; init; }

    /// <summary>Si ningún campo trae valor: en ese caso el objeto no se envía.</summary>
    [JsonIgnore]
    public bool IsEmpty => this == new Ort06Budget();
}

/// <summary>Línea de carga de la orden.</summary>
public sealed record Ort06Cargo
{
    /// <summary>Nombre: «Contenedor {tipo y clase ISO} Vacio» o «… Lleno», el mismo con que lo reparten los tramos (STRING 60).</summary>
    [JsonPropertyName("nombre")]
    public required string Name { get; init; }

    /// <summary>Documento de referencia de la carga: el N.° de booking (STRING 20, F-044); se omite si no cabe.</summary>
    [JsonPropertyName("dctoRef")]
    public string? DocumentReference { get; init; }

    /// <summary>Unidad de cantidad.</summary>
    [JsonPropertyName("undCantidadNombre")]
    public required string UnitName { get; init; }

    /// <summary>Cantidad de contenedores.</summary>
    [JsonPropertyName("cantidad")]
    public required int Quantity { get; init; }

    /// <summary>Peso en kg.</summary>
    [JsonPropertyName("peso")]
    public required decimal Weight { get; init; }

    /// <summary>Volumen en m³.</summary>
    [JsonPropertyName("volumen")]
    public required decimal Volume { get; init; }
}

/// <summary>Línea de carga de un tramo: LOGAWARE la empareja por nombre con la de la orden y exige que las sumas coincidan.</summary>
public sealed record Ort06LegCargo
{
    /// <summary>Nombre: «Contenedor {tipo y clase ISO} Vacio» o «… Lleno» (STRING 60).</summary>
    [JsonPropertyName("nombre")]
    public required string Name { get; init; }

    /// <summary>Cantidad.</summary>
    [JsonPropertyName("cantidad")]
    public required int Quantity { get; init; }

    /// <summary>Peso en kg.</summary>
    [JsonPropertyName("peso")]
    public required decimal Weight { get; init; }

    /// <summary>Volumen en m³.</summary>
    [JsonPropertyName("volumen")]
    public required decimal Volume { get; init; }
}

/// <summary>Lugar de recojo con su ventana.</summary>
public sealed record Ort06Pickup
{
    /// <summary>Nombre exacto del local.</summary>
    [JsonPropertyName("localRecojoNombre")]
    public required string Name { get; init; }

    /// <summary>Dirección exacta.</summary>
    [JsonPropertyName("localRecojoDireccion")]
    public required string Address { get; init; }

    /// <summary>UBIGEO.</summary>
    [JsonPropertyName("localRecojoUbigeo")]
    public required string Ubigeo { get; init; }

    /// <summary>Latitud: el seguimiento marca «No soportado» y fija <c>0.0</c> (F-057).</summary>
    [JsonPropertyName("localRecojoLatitud")]
    public required string Latitude { get; init; }

    /// <summary>Longitud: <c>localRecojoLongitud</c> en el Swagger, obligatoria (el ejemplo del PDF usaba <c>ortRECLocalLongitud</c>, B-16). «No soportado»; <c>0.0</c> (F-058).</summary>
    [JsonPropertyName("localRecojoLongitud")]
    public required string Longitude { get; init; }

    /// <summary>Inicio de la ventana, <c>YYYY-MM-DDTHH:MM</c>.</summary>
    [JsonPropertyName("ventanaHorariaInicio")]
    public required string WindowStart { get; init; }

    /// <summary>Fin de la ventana, <c>YYYY-MM-DDTHH:MM</c>.</summary>
    [JsonPropertyName("ventanaHorariaFin")]
    public required string WindowEnd { get; init; }
}

/// <summary>Lugar de entrega con su ventana.</summary>
public sealed record Ort06Delivery
{
    /// <summary>Nombre exacto del local.</summary>
    [JsonPropertyName("localEntregaNombre")]
    public required string Name { get; init; }

    /// <summary>Dirección exacta.</summary>
    [JsonPropertyName("localEntregaDireccion")]
    public required string Address { get; init; }

    /// <summary>UBIGEO.</summary>
    [JsonPropertyName("localEntregaUbigeo")]
    public required string Ubigeo { get; init; }

    /// <summary>Latitud: «No soportado»; <c>0.0</c> (F-068).</summary>
    [JsonPropertyName("localEntregaLatitud")]
    public required string Latitude { get; init; }

    /// <summary>Longitud: «No soportado»; <c>0.0</c> (F-069).</summary>
    [JsonPropertyName("localEntregaLongitud")]
    public required string Longitude { get; init; }

    /// <summary>Inicio de la ventana, <c>YYYY-MM-DDTHH:MM</c>.</summary>
    [JsonPropertyName("ventanaHorariaInicio")]
    public required string WindowStart { get; init; }

    /// <summary>Fin de la ventana, <c>YYYY-MM-DDTHH:MM</c>.</summary>
    [JsonPropertyName("ventanaHorariaFin")]
    public required string WindowEnd { get; init; }
}

/// <summary>Un tramo del plan: de un local de recojo a uno de entrega, con sus ventanas y cargas.</summary>
public sealed record Ort06Leg
{
    /// <summary>Local de recojo, por nombre.</summary>
    [JsonPropertyName("localRecojoNombre")]
    public required string PickupName { get; init; }

    /// <summary>Inicio de la ventana de recojo (<c>YYYY-MM-DDTHH:MM</c>).</summary>
    [JsonPropertyName("localRecojoVentanaHorariaInicio")]
    public required string PickupStart { get; init; }

    /// <summary>Fin de la ventana de recojo (<c>YYYY-MM-DDTHH:MM</c>).</summary>
    [JsonPropertyName("localRecojoVentanaHorariaFin")]
    public required string PickupEnd { get; init; }

    /// <summary>Local de entrega, por nombre.</summary>
    [JsonPropertyName("localEntregaNombre")]
    public required string DeliveryName { get; init; }

    /// <summary>Inicio de la ventana de entrega (<c>YYYY-MM-DDTHH:MM:SS</c>).</summary>
    [JsonPropertyName("localEntregaVentanaHorariaInicio")]
    public required string DeliveryStart { get; init; }

    /// <summary>Fin de la ventana de entrega (<c>YYYY-MM-DDTHH:MM:SS</c>).</summary>
    [JsonPropertyName("localEntregaVentanaHorariaFin")]
    public required string DeliveryEnd { get; init; }

    /// <summary>Cargas del tramo.</summary>
    [JsonPropertyName("cargas")]
    public required IReadOnlyList<Ort06LegCargo> Cargo { get; init; }
}
