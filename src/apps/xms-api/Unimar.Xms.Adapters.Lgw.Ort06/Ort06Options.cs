namespace Unimar.Xms.Adapters.Lgw.Ort06;

/// <summary>
/// Capacidad nominal y peso estimado por tipo de contenedor (R-05, B-06). <b>Propuesta</b>: los valores los fija y valida el
/// negocio; sin entrada para un tipo, una orden sin peso o volumen declarado se rechaza con el dato que falta.
/// </summary>
public sealed class ContainerSpec
{
    /// <summary>Volumen nominal en m³ (NUMERIC 8,2), mayor que cero.</summary>
    public decimal NominalVolumeM3 { get; set; }

    /// <summary>
    /// Peso del contenedor <b>lleno</b> que se informa en el tramo que lo lleva a puerto, en kg por contenedor (NUMERIC 12,2), mayor que
    /// cero; sin valor si no se estima. Es la carga máxima del tipo (payload), <b>sin sumar la tara</b>, y viaja tal cual. Solo se usa si la
    /// orden no declara el peso.
    /// </summary>
    public decimal? EstimatedWeightKg { get; set; }

    /// <summary>
    /// Peso del contenedor <b>vacío</b> (la tara) que se informa en el tramo que lo lleva al lugar de llenado, en kg por contenedor
    /// (NUMERIC 12,2), mayor que cero. No se suma a <see cref="EstimatedWeightKg"/>. Sin valor, el vacío viaja con el peso del lleno.
    /// </summary>
    public decimal? EmptyWeightKg { get; set; }
}

/// <summary>Valores por omisión de lo que ORT-06 exige y SIL no tiene (R-16, RF-ORT-011). Todos son <b>propuesta</b> por validar con LogAware y el negocio.</summary>
public sealed class Ort06Defaults
{
    /// <summary><c>ftlltl</c> de la carga consolidada (F-008).</summary>
    public const string ConsolidatedModality = "L";

    /// <summary><c>ftlltl</c> de todo tipo de embarque que no es carga consolidada: «F» (full, F-008 de la v0.2).</summary>
    public string Modality { get; set; } = "F";

    /// <summary><c>prioridadNombre</c> cuando SIL no la trae: «MEDIA» en la fase 1 (F-015, v0.2; el defecto de la API es BAJA).</summary>
    public string Priority { get; set; } = "MEDIA";

    /// <summary><c>valor</c> en PEN cuando SIL no lo trae (la API exige al menos 1).</summary>
    public decimal CargoValue { get; set; } = 1m;

    /// <summary><c>entregaTotalUnViaje</c>: el seguimiento fija «False» (F-023, v0.2; antes true, M-49).</summary>
    public bool DeliveryInOneTrip { get; set; }

    /// <summary>
    /// Retiro del vacío en el depósito temporal: cuánto antes del llenado (D-056, propuesta). SIL no trae esa cita; R-06 queda incumplida
    /// hasta que se decida otra cosa (G-031).
    /// </summary>
    public TimeSpan EmptyPickupLead { get; set; } = TimeSpan.FromHours(4);

    /// <summary>Ingreso a puerto: cuánto después del llenado, sin pasar del cut-off (D-056, propuesta).</summary>
    public TimeSpan PortEntryLead { get; set; } = TimeSpan.FromHours(6);
}

/// <summary>
/// Contacto de la cabecera de ORT-06 que se envía cuando la orden de SIL no trae ninguno (<c>contactoNombre</c>, <c>contactoMail</c>,
/// <c>contactoCelular</c>). El Swagger declara <c>contactoMail</c> opcional, pero LOGAWARE rechazó una orden sin él con «El campo
/// 'Correo de contacto' no tiene un formato válido.» (prueba real contra UNITST del 2026-12-18): en la práctica es obligatorio. Vacío
/// por omisión: el valor lo pone el entorno, nunca el repositorio. Si la orden trae contacto, viaja el de la orden.
/// </summary>
public sealed class Ort06DefaultContact
{
    /// <summary>Nombre (<c>contactoNombre</c>, hasta 20 caracteres).</summary>
    public string? Name { get; set; }

    /// <summary>Correo (<c>contactoMail</c>, formato de correo y hasta 60 caracteres).</summary>
    public string? Mail { get; set; }

    /// <summary>Celular (<c>contactoCelular</c>, solo dígitos y hasta 20).</summary>
    public string? Mobile { get; set; }
}

/// <summary>
/// Configuración de <c>LGW-ORT-06</c> (<c>Xms:Adapters:LGW-ORT-06:*</c>, D-012): la común de LOGAWARE más lo propio de ORT-06. Los
/// secretos no van aquí, solo sus referencias (S-43).
/// </summary>
public sealed class Ort06Options : LogawareOptions
{
    /// <summary>Tolerancia de una ventana cuando SIL solo trae la hora de la cita (R-06: 60 minutos por defecto).</summary>
    public TimeSpan WindowTolerance { get; set; } = TimeSpan.FromMinutes(60);

    /// <summary>Valores por omisión de los obligatorios que SIL no tiene.</summary>
    public Ort06Defaults Defaults { get; set; } = new();

    /// <summary>
    /// Los tipos de embarque de SIL que son carga consolidada y viajan con <c>ftlltl</c> = «L» (F-008); los demás, y el dato ausente, van con
    /// <see cref="Ort06Defaults.Modality"/>. Es una lista y no la primera letra del código: <c>CONS-AEREO</c> es consolidado y
    /// <c>FCL-LCL</c>, no.
    /// </summary>
    public IReadOnlyList<string> ConsolidatedShipmentTypes { get; set; } = [];

    /// <summary>
    /// El elemento de <c>presupuesto</c> (una lista en el Swagger; XMS envía uno). Vacío por omisión: el seguimiento no indica ningún
    /// valor que enviar y entonces no viaja (propuesta, G-025). Si se configura algo, <c>CurrencyCode</c> es obligatoria (el Swagger
    /// exige <c>presupuestoMonedaAbreviatura</c>) y los indicadores viajan como texto.
    /// </summary>
    public Translation.Ort06Budget Budget { get; set; } = new();

    /// <summary>Contacto que viaja cuando la orden no trae ninguno (<c>Xms:Adapters:LGW-ORT-06:DefaultContact:*</c>); vacío por omisión.</summary>
    public Ort06DefaultContact DefaultContact { get; set; } = new();

    /// <summary>
    /// Los datos adicionales que se envían, por su clave (<c>dato01</c>…<c>dato19</c>; el significado de cada una, en
    /// <see cref="Translation.AdditionalDataKeys"/>). Sin configurar, la aduana y el régimen. Los demás se activan aquí cuando el área
    /// usuaria los registre en el TMS. Nula por omisión a propósito: el enlace de configuración añade a una lista con valores en vez de
    /// reemplazarla.
    /// </summary>
    public IReadOnlyList<string>? AdditionalData { get; set; }

    /// <summary>Los datos adicionales que se envían: los configurados o, sin configurar, los de por omisión.</summary>
    public IReadOnlyList<string> AdditionalDataToSend => AdditionalData ?? Translation.AdditionalDataKeys.SentByDefault;

    /// <summary>
    /// Código de aduana (tres dígitos, como texto: <c>046</c>) por puerto de embarque. SIL no lo envía. Es por el puerto y no por la
    /// sede: hay expedientes de una sede que embarcan por el puerto de otra.
    /// </summary>
    public Dictionary<string, string> CustomsOffices { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Código de régimen aduanero (<c>40</c>) por tipo de operación de SIL (<c>EXPO</c>). SIL no lo envía.</summary>
    public Dictionary<string, string> CustomsRegimes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Capacidad y peso estimado por código ISO de contenedor (por ejemplo <c>40RH</c>).</summary>
    public Dictionary<string, ContainerSpec> ContainerSpecs { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Los problemas de configuración de LOGAWARE más los propios de ORT-06, con la clave afectada.</summary>
    public override IReadOnlyList<string> Problems() =>
    [
        .. base.Problems(),
        .. Ort06OptionProblems.Of(this),
        .. Quota.Problems(Ort06AdapterModule.MaxCallsPerOrder),
    ];

    /// <summary>La modalidad (<c>ftlltl</c>) de un tipo de embarque de SIL, sin distinguir mayúsculas. Un código desconocido no rechaza la orden.</summary>
    public string ModalityOf(string? shipmentType) =>
        ConsolidatedShipmentTypes.Contains(Homologation.TextNormalizer.Clean(shipmentType), StringComparer.OrdinalIgnoreCase)
            ? Ort06Defaults.ConsolidatedModality
            : Defaults.Modality;

    /// <summary>Busca la ficha de un tipo de contenedor, sin distinguir mayúsculas.</summary>
    public ContainerSpec? SpecOf(string isoType) => ContainerSpecs.GetValueOrDefault(isoType);

    /// <summary>
    /// La aduana de un puerto de embarque, sin distinguir mayúsculas; <c>null</c> si no está configurada. SIL admite como puerto un lugar
    /// propio dentro de un UN/LOCODE (<c>PECLL-DT01</c>): sin entrada propia, vale la de su puerto (<c>PECLL</c>).
    /// </summary>
    public string? CustomsOfficeOf(string? portOfLoading) =>
        Homologation.TextNormalizer.Clean(portOfLoading) is { } port
            ? CustomsOffices.GetValueOrDefault(port) ?? CustomsOffices.GetValueOrDefault(port.Split('-')[0])
            : null;

    /// <summary>El régimen de un tipo de operación, sin distinguir mayúsculas; <c>null</c> si no está configurado.</summary>
    public string? CustomsRegimeOf(string? operationType) =>
        Homologation.TextNormalizer.Clean(operationType) is { } operation ? CustomsRegimes.GetValueOrDefault(operation) : null;
}

/// <summary>Las reglas de configuración propias de ORT-06: fallan al armar la conexión, no en la primera orden.</summary>
internal static class Ort06OptionProblems
{
    private const int CustomsOfficeDigits = 3;
    private static readonly TimeSpan MaxTolerance = TimeSpan.FromDays(1);
    private static readonly string[] Priorities = ["ALTA", "MEDIA", "BAJA"];

    public static IEnumerable<string> Of(Ort06Options options)
    {
        if (options.WindowTolerance <= TimeSpan.Zero || options.WindowTolerance > MaxTolerance)
        {
            yield return "WindowTolerance debe ser mayor que cero y no pasar de un día.";
        }

        foreach (var problem in LeadProblems(options.Defaults))
        {
            yield return problem;
        }

        if (!Priorities.Contains(options.Defaults.Priority?.Trim().ToUpperInvariant()))
        {
            yield return "Defaults:Priority debe ser ALTA, MEDIA o BAJA.";
        }

        if (options.Defaults.CargoValue < 1m || options.Defaults.CargoValue > Validation.Ort06Limits.CargoValue)
        {
            yield return "Defaults:CargoValue debe estar entre 1 y 999999999.99.";
        }

        foreach (var problem in BudgetProblems(options.Budget).Concat(ContactProblems(options.DefaultContact)).Concat(AdditionalDataProblems(options)))
        {
            yield return problem;
        }

        foreach (var (isoType, spec) in options.ContainerSpecs)
        {
            if (SpecProblem(spec) is { } problem)
            {
                yield return $"ContainerSpecs:{isoType}: {problem}";
            }
        }
    }

    // D-056: las citas que SIL no trae se estiman desde el llenado; un desfase nulo o de más de un día no es una cita.
    private static IEnumerable<string> LeadProblems(Ort06Defaults defaults)
    {
        if (defaults.EmptyPickupLead <= TimeSpan.Zero || defaults.EmptyPickupLead > MaxTolerance)
        {
            yield return "Defaults:EmptyPickupLead debe ser mayor que cero y no pasar de un día.";
        }

        if (defaults.PortEntryLead <= TimeSpan.Zero || defaults.PortEntryLead > MaxTolerance)
        {
            yield return "Defaults:PortEntryLead debe ser mayor que cero y no pasar de un día.";
        }
    }

    private static IEnumerable<string> BudgetProblems(Translation.Ort06Budget? budget)
    {
        if (budget is null)
        {
            yield return "Budget no puede ser nulo: déjelo vacío para no enviar presupuesto.";
            yield break;
        }

        if (!budget.IsEmpty && string.IsNullOrWhiteSpace(budget.CurrencyCode))
        {
            yield return "Budget:CurrencyCode es obligatoria si se configura el presupuesto (presupuestoMonedaAbreviatura es obligatoria en ORT-06).";
        }

        if (budget.CurrencyCode is { } currency && currency.Length != Validation.Ort06Limits.CurrencyCode)
        {
            yield return $"Budget:CurrencyCode debe tener {Validation.Ort06Limits.CurrencyCode} letras (abreviatura ISO).";
        }

        if (budget.Notes is { } notes && notes.Length > Validation.Ort06Limits.Notes)
        {
            yield return $"Budget:Notes excede {Validation.Ort06Limits.Notes} caracteres.";
        }
    }

    // Un mapa vacío con su dato activado rechazaría todas las órdenes: falla aquí, no en cada una.
    private static IEnumerable<string> AdditionalDataProblems(Ort06Options options)
    {
        var keys = options.AdditionalDataToSend;
        foreach (var key in keys.Where(key => !Translation.AdditionalDataKeys.All.Contains(key)))
        {
            yield return $"AdditionalData: «{key}» no es un dato adicional conocido; se admiten {string.Join(", ", Translation.AdditionalDataKeys.All)}.";
        }

        if (options.CustomsOffices.Count == 0 && keys.Contains(Translation.AdditionalDataKeys.CustomsOffice))
        {
            yield return $"CustomsOffices está vacío y {Translation.AdditionalDataKeys.CustomsOffice} (aduana) se envía: falta la aduana de cada puerto de embarque.";
        }

        if (options.CustomsRegimes.Count == 0 && keys.Contains(Translation.AdditionalDataKeys.CustomsRegime))
        {
            yield return $"CustomsRegimes está vacío y {Translation.AdditionalDataKeys.CustomsRegime} (régimen) se envía: falta el régimen de cada tipo de operación.";
        }

        foreach (var (port, _) in options.CustomsOffices.Where(office => office.Value is not { Length: CustomsOfficeDigits } || !office.Value.All(char.IsAsciiDigit)))
        {
            yield return $"CustomsOffices:{port} debe ser un código de aduana de {CustomsOfficeDigits} dígitos, con sus ceros (046).";
        }

        foreach (var (operation, _) in options.CustomsRegimes.Where(regime => string.IsNullOrEmpty(regime.Value) || !regime.Value.All(char.IsAsciiDigit)))
        {
            yield return $"CustomsRegimes:{operation} debe ser un código de régimen, solo dígitos (40).";
        }
    }

    // Los límites del Swagger para la cabecera: contactoNombre 20, contactoMail 60 (formato email) y contactoCelular 20.
    private static IEnumerable<string> ContactProblems(Ort06DefaultContact? contact)
    {
        if (contact is null)
        {
            yield return "DefaultContact no puede ser nulo: déjelo vacío para no enviar contacto por omisión.";
            yield break;
        }

        if (contact.Name is { Length: > Validation.Ort06Limits.ContactShort })
        {
            yield return $"DefaultContact:Name excede {Validation.Ort06Limits.ContactShort} caracteres.";
        }

        if (contact.Mobile is { } mobile && !IsMobile(mobile))
        {
            yield return $"DefaultContact:Mobile debe ser un número de hasta {Validation.Ort06Limits.ContactShort} dígitos.";
        }

        if (!string.IsNullOrWhiteSpace(contact.Mail) && !IsMail(contact.Mail.Trim()))
        {
            yield return $"DefaultContact:Mail debe ser un correo válido de hasta {Validation.Ort06Limits.ContactMail} caracteres.";
        }
    }

    private static bool IsMobile(string mobile) =>
        mobile.Length <= Validation.Ort06Limits.ContactShort && mobile.All(c => char.IsAsciiDigit(c) || c is ' ' or '-' or '+');

    private static bool IsMail(string mail) =>
        mail.Length <= Validation.Ort06Limits.ContactMail
        && !mail.Any(char.IsWhiteSpace)
        && System.Net.Mail.MailAddress.TryCreate(mail, out var address)
        && address.Address == mail
        && address.Host.Contains('.', StringComparison.Ordinal);

    private static string? SpecProblem(ContainerSpec? spec) => spec switch
    {
        null => "falta la ficha.",
        { NominalVolumeM3: <= 0 or > Validation.Ort06Limits.Volume } => "NominalVolumeM3 debe ser mayor que cero y caber en NUMERIC(8,2).",
        { EstimatedWeightKg: <= 0 or > Validation.Ort06Limits.Weight } => "EstimatedWeightKg, si se informa, debe ser mayor que cero y caber en NUMERIC(12,2).",
        { EmptyWeightKg: <= 0 or > Validation.Ort06Limits.Weight } => "EmptyWeightKg, si se informa, debe ser mayor que cero y caber en NUMERIC(12,2).",
        _ => null,
    };
}
