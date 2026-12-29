using System.Text.Json.Serialization;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Input;

/// <summary>
/// El modelo interno de la orden en el adaptador ORT-06 (contrato de LGW-ORT-06 §1): lo que el traductor ACL
/// (<see cref="ServiceOrderSentReader"/>) saca de la foto de <c>ServiceOrderSent</c> de SIL, ya con los valores por omisión (D-056), y lo
/// que validan las especificaciones y usan la homologación y la traducción. Ya no llega de fuera (D-055): los nombres JSON son los de su
/// serialización interna entre pasos de la tubería.
/// </summary>
public sealed record Ort06OrderData
{
    /// <summary>
    /// Tipo de operación; con la clase de carga elige la plantilla de tramos (D-052). Hoy solo <c>EXPO</c> con contenedores está
    /// soportado (SP-XMS-08); importación, carga suelta, bobinas y autos vendrán con su plantilla.
    /// </summary>
    [JsonPropertyName("tipoOperacion")]
    public string? OperationType { get; init; }

    /// <summary>Código SIL del tipo de embarque (<c>FCL</c>, <c>LCL</c>…); de él sale <c>ftlltl</c> (F-008).</summary>
    [JsonPropertyName("tipoEmbarque")]
    public string? ShipmentType { get; init; }

    /// <summary>N.° de expediente (<c>dctoReferenciaB</c>, M-03).</summary>
    [JsonPropertyName("expediente")]
    public string? Expedient { get; init; }

    /// <summary>Booking (<c>dctoReferenciaA</c>, M-02).</summary>
    [JsonPropertyName("booking")]
    public string? Booking { get; init; }

    /// <summary>Cliente de la orden, tal como lo identifica SIL (D-061).</summary>
    [JsonPropertyName("cliente")]
    public Ort06Customer? Customer { get; init; }

    /// <summary>Transportista terrestre de la orden (propuesta a SIL, F-003, D-061); opcional: sin él no se envía transportista.</summary>
    [JsonPropertyName("transportista")]
    public Ort06Carrier? Carrier { get; init; }

    /// <summary>Código SIL del tipo de carga: el producto.</summary>
    [JsonPropertyName("tipoCarga")]
    public string? CargoType { get; init; }

    /// <summary>Nombre SIL del tipo de carga; viaja si no hay equivalencia y cabe en LOGAWARE.</summary>
    [JsonPropertyName("tipoCargaNombre")]
    public string? CargoTypeName { get; init; }

    /// <summary>Código SIL de la categoría de carga: el tipo de producto.</summary>
    [JsonPropertyName("categoriaCarga")]
    public string? CargoCategory { get; init; }

    /// <summary>Nombre SIL de la categoría de carga; viaja si no hay equivalencia y cabe en LOGAWARE.</summary>
    [JsonPropertyName("categoriaCargaNombre")]
    public string? CargoCategoryName { get; init; }

    /// <summary>Código SIL del tipo de servicio (opcional en la API).</summary>
    [JsonPropertyName("tipoServicio")]
    public string? ServiceType { get; init; }

    /// <summary>Código SIL de la unidad de cantidad; por omisión <c>CONTENEDOR</c>.</summary>
    [JsonPropertyName("unidad")]
    public string? Unit { get; init; }

    /// <summary>Código SIL del centro de costo (CeCo: sede, R-13).</summary>
    [JsonPropertyName("centroCosto")]
    public string? CostCenter { get; init; }

    /// <summary>Prioridad ALTA, MEDIA o BAJA; sin ella se usa el valor por omisión.</summary>
    [JsonPropertyName("prioridad")]
    public string? Priority { get; init; }

    /// <summary>Valor referencial de la carga en PEN; sin él se usa el valor por omisión (marcado propuesta).</summary>
    [JsonPropertyName("valorReferencial")]
    public decimal? CargoValue { get; init; }

    /// <summary>Si la carga es refrigerada (<c>aireAcondicionado</c>, M-50).</summary>
    [JsonPropertyName("refrigerada")]
    public bool? Refrigerated { get; init; }

    /// <summary>Contenedores del booking, una línea por tipo ISO.</summary>
    [JsonPropertyName("contenedores")]
    public IReadOnlyList<Ort06ContainerLine>? Containers { get; init; }

    /// <summary>Códigos de los lugares (de MDM).</summary>
    [JsonPropertyName("ubicaciones")]
    public Ort06Places? Places { get; init; }

    /// <summary>Citas, como instantes con zona (UTC); el adaptador las pasa a hora de Lima.</summary>
    [JsonPropertyName("citas")]
    public Ort06Appointments? Appointments { get; init; }

    /// <summary>Observaciones (<c>notas</c>).</summary>
    [JsonPropertyName("notas")]
    public string? Notes { get; init; }

    /// <summary>Motivo de la anulación; viaja en <c>notas</c> del mensaje «C» (propuesta, B-12).</summary>
    [JsonPropertyName("motivoAnulacion")]
    public string? CancelReason { get; init; }

    /// <summary>Datos marítimos para «Datos adicionales».</summary>
    [JsonPropertyName("maritimo")]
    public Ort06Maritime? Maritime { get; init; }

    /// <summary>Condiciones reefer y fitosanitarias para «Datos adicionales».</summary>
    [JsonPropertyName("reefer")]
    public Ort06Reefer? Reefer { get; init; }
}

/// <summary>
/// Cliente de la orden (F-002, D-061): cómo lo identifica SIL. A LOGAWARE viaja su RUC de SIL, salvo que tenga una fila vigente en la
/// tabla propia de XMS (<c>[xms_lgw_ort06].[Sil_Logaware_Clientes]</c>), por el código o por el RUC: entonces manda la fila.
/// </summary>
public sealed record Ort06Customer
{
    /// <summary>Código interno del cliente en SIL (<c>job.customer.code</c>, propuesta a SIL); hasta 64 caracteres.</summary>
    [JsonPropertyName("codigo")]
    public string? Code { get; init; }

    /// <summary>RUC con que SIL envía al cliente (<c>job.customer.taxIdentifier</c> de tipo <c>PE-RUC</c>): el que viaja si no hay mapeo.</summary>
    [JsonPropertyName("ruc")]
    public string? Ruc { get; init; }

    /// <summary>Empleado del cliente que solicita el servicio.</summary>
    [JsonPropertyName("contacto")]
    public Ort06Contact? Contact { get; init; }
}

/// <summary>
/// Transportista terrestre de la orden (F-003, D-061): <c>sentOrder.transport.carrier</c>, <b>propuesta a SIL</b> (no es
/// <c>job.carrier</c>, la naviera). La homologación lo mapea al documento que LOGAWARE tiene registrado
/// (<c>transportistaDctoIdentidadNumero</c>) con la tabla propia de XMS (<c>[xms_lgw_ort06].[Sil_Logaware_Transportistas]</c>).
/// </summary>
public sealed record Ort06Carrier
{
    /// <summary>Código interno del transportista en SIL; hasta 64 caracteres.</summary>
    [JsonPropertyName("codigo")]
    public string? Code { get; init; }

    /// <summary>RUC con que SIL envía al transportista: la llave de respaldo.</summary>
    [JsonPropertyName("ruc")]
    public string? Ruc { get; init; }
}

/// <summary>Contacto: nombre, un solo correo y celular sin guiones.</summary>
public sealed record Ort06Contact
{
    /// <summary>Nombre.</summary>
    [JsonPropertyName("nombre")]
    public string? Name { get; init; }

    /// <summary>Correo.</summary>
    [JsonPropertyName("correo")]
    public string? Mail { get; init; }

    /// <summary>Celular.</summary>
    [JsonPropertyName("celular")]
    public string? Mobile { get; init; }
}

/// <summary>Una línea de contenedores del booking.</summary>
public sealed record Ort06ContainerLine
{
    /// <summary>Tipo ISO de tamaño y tipo (<c>20GP</c>, <c>40HC</c>, <c>40RH</c>).</summary>
    [JsonPropertyName("tipoIso")]
    public string? IsoType { get; init; }

    /// <summary>Cantidad de contenedores (entero mayor que cero, hasta 8 dígitos).</summary>
    [JsonPropertyName("cantidad")]
    public int? Quantity { get; init; }

    /// <summary>Peso declarado de la línea, en kg; sin él se estima por tipo (R-05).</summary>
    [JsonPropertyName("pesoKg")]
    public decimal? WeightKg { get; init; }

    /// <summary>Volumen de la línea, en m³; sin él se toma la capacidad nominal del tipo (R-05).</summary>
    [JsonPropertyName("volumenM3")]
    public decimal? VolumeM3 { get; init; }
}

/// <summary>
/// Códigos de lugar en MDM de los dos tramos que XMS arma siempre: depósito temporal, lugar de llenado y puerto de embarque con
/// su institución portuaria. SIL no define planes (D-052).
/// </summary>
public sealed record Ort06Places
{
    /// <summary>
    /// Depósito temporal: recojo del tramo 1. <b>Propuesta a SIL</b> (D-052): sale de los datos adicionales del servicio de
    /// transporte de SIL; el contrato de entrada anterior lo llamaba <c>depositoVacios</c> (G-022).
    /// </summary>
    [JsonPropertyName("depositoTemporal")]
    public string? TemporaryDepot { get; init; }

    /// <summary>
    /// Id en MDM del lugar que nombra el código de arriba: el de la dirección elegida o, sin ella, el del depósito. Con él se busca en la
    /// proyección, porque el código se puede repetir entre empresas.
    /// </summary>
    [JsonPropertyName("depositoTemporalId")]
    public Guid? TemporaryDepotId { get; init; }

    /// <summary>
    /// Nombre del depósito de vacíos en SIL, solo si SIL trae una dirección elegida: el código de arriba es entonces el de la dirección, cuyo
    /// nombre («PLANTA PRINCIPAL») no identifica al depósito (F-053). Sin él viaja el nombre del lugar proyectado de MDM.
    /// </summary>
    [JsonPropertyName("depositoTemporalNombre")]
    public string? TemporaryDepotName { get; init; }

    /// <summary>
    /// Dirección elegida del depósito, de la foto de SIL y escrita como en la proyección de MDM; va siempre con su UBIGEO. Manda sobre la
    /// proyección.
    /// </summary>
    [JsonPropertyName("depositoTemporalDireccion")]
    public string? TemporaryDepotAddress { get; init; }

    /// <summary>UBIGEO de la dirección elegida, de la foto de SIL.</summary>
    [JsonPropertyName("depositoTemporalUbigeo")]
    public string? TemporaryDepotUbigeo { get; init; }

    /// <summary>Lugar de llenado: entrega del tramo 1 y recojo del tramo 2 (la planta del cliente).</summary>
    [JsonPropertyName("planta")]
    public string? FillingPlace { get; init; }

    /// <summary>Id del lugar de llenado en MDM: dos empresas pueden dar el mismo código a su planta.</summary>
    [JsonPropertyName("plantaId")]
    public Guid? FillingPlaceId { get; init; }

    /// <summary>Puerto de embarque con su institución portuaria (terminal): entrega del tramo 2.</summary>
    [JsonPropertyName("terminal")]
    public string? Port { get; init; }
}

/// <summary>Las citas de una exportación FCL.</summary>
public sealed record Ort06Appointments
{
    /// <summary>Cita de recojo en el depósito temporal (tramo 1).</summary>
    [JsonPropertyName("retiroVacio")]
    public Ort06Window? DepotPickup { get; init; }

    /// <summary>Cita de llenado en la planta.</summary>
    [JsonPropertyName("llenado")]
    public Ort06Window? Filling { get; init; }

    /// <summary>Cita de ingreso a puerto.</summary>
    [JsonPropertyName("ingresoPuerto")]
    public Ort06Window? PortEntry { get; init; }

    /// <summary>Cut-off de carga; el ingreso a puerto no puede pasarlo.</summary>
    [JsonPropertyName("cutOff")]
    [JsonConverter(typeof(RequireOffsetConverter))]
    public DateTimeOffset? CutOff { get; init; }
}

/// <summary>Una cita: inicio y, si SIL la tiene, fin; sin fin se aplica la tolerancia configurada.</summary>
public sealed record Ort06Window
{
    /// <summary>Inicio (instante con zona obligatoria: <c>Z</c> o <c>±hh:mm</c>).</summary>
    [JsonPropertyName("inicio")]
    [JsonConverter(typeof(RequireOffsetConverter))]
    public DateTimeOffset? Start { get; init; }

    /// <summary>Fin, si SIL lo tiene.</summary>
    [JsonPropertyName("fin")]
    [JsonConverter(typeof(RequireOffsetConverter))]
    public DateTimeOffset? End { get; init; }
}

/// <summary>Datos marítimos (R-10; sus posiciones, propuestas, en <see cref="Translation.AdditionalDataKeys"/>).</summary>
public sealed record Ort06Maritime
{
    /// <summary>Naviera.</summary>
    [JsonPropertyName("naviera")]
    public string? ShippingLine { get; init; }

    /// <summary>Nave.</summary>
    [JsonPropertyName("nave")]
    public string? Vessel { get; init; }

    /// <summary>Viaje.</summary>
    [JsonPropertyName("viaje")]
    public string? Voyage { get; init; }

    /// <summary>Fecha estimada de zarpe.</summary>
    [JsonPropertyName("etd")]
    [JsonConverter(typeof(RequireOffsetConverter))]
    public DateTimeOffset? Etd { get; init; }

    /// <summary>Puerto de embarque: UN/LOCODE (<c>PECLL</c>) o un lugar propio dentro de él (<c>PECLL-DT01</c>). De él sale la aduana.</summary>
    [JsonPropertyName("pol")]
    public string? PortOfLoading { get; init; }

    /// <summary>Puerto de destino (UN/LOCODE).</summary>
    [JsonPropertyName("pod")]
    public string? PortOfDischarge { get; init; }

    /// <summary>N.° de cita del depósito.</summary>
    [JsonPropertyName("citaDeposito")]
    public string? DepotAppointmentNumber { get; init; }

    /// <summary>N.° de cita de puerto.</summary>
    [JsonPropertyName("citaPuerto")]
    public string? PortAppointmentNumber { get; init; }
}

/// <summary>Condiciones reefer y fitosanitarias (R-10: <c>dato10</c> a <c>dato16</c>, propuesta).</summary>
public sealed record Ort06Reefer
{
    /// <summary>Temperatura en °C con signo.</summary>
    [JsonPropertyName("temperatura")]
    public string? Temperature { get; init; }

    /// <summary>Ventilación.</summary>
    [JsonPropertyName("ventilacion")]
    public string? Ventilation { get; init; }

    /// <summary>Cold treatment (Sí/No).</summary>
    [JsonPropertyName("coldTreatment")]
    public bool? ColdTreatment { get; init; }

    /// <summary>SENASA (Sí/No).</summary>
    [JsonPropertyName("senasa")]
    public bool? Senasa { get; init; }

    /// <summary>Fumigación (Sí/No).</summary>
    [JsonPropertyName("fumigacion")]
    public bool? Fumigation { get; init; }

    /// <summary>Gasificación (Sí/No).</summary>
    [JsonPropertyName("gasificacion")]
    public bool? Gasification { get; init; }

    /// <summary>Carta de temperatura (Sí/No).</summary>
    [JsonPropertyName("cartaTemperatura")]
    public bool? TemperatureLetter { get; init; }
}
