using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Application.Orders;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Validation;

/// <summary>Lo que evalúan las especificaciones: la solicitud, sus datos ya leídos y la configuración del adaptador.</summary>
/// <param name="Request">Solicitud que entra a la tubería.</param>
/// <param name="Data">Datos de la orden leídos de SIL.</param>
/// <param name="Options">Configuración de ORT-06.</param>
public sealed record Ort06Candidate(OrderRequest Request, Ort06OrderData Data, Ort06Options Options);

/// <summary>Límites de longitud del PDF v3 que XMS comprueba antes de llamar (R-11, R-14).</summary>
public static class Ort06Limits
{
    /// <summary><c>erpCodigo</c>.</summary>
    public const int ErpCodigo = 20;

    /// <summary><c>dctoReferenciaA</c> y <c>dctoReferenciaB</c>.</summary>
    public const int Reference = 100;

    /// <summary><c>notas</c> de la cabecera.</summary>
    public const int Notes = 500;

    /// <summary>Nombre y celular del contacto.</summary>
    public const int ContactShort = 20;

    /// <summary>Correo del contacto.</summary>
    public const int ContactMail = 60;

    /// <summary>
    /// Un código de SIL (cliente, transportista, tipo y categoría de carga, centro de costo, servicio, unidad, lugares): la columna
    /// <c>SilCode</c> de las tablas de equivalencia y de mapeo mide 64.
    /// </summary>
    public const int SilCode = 64;

    /// <summary>El RUC con que SIL envía al cliente o al transportista: la columna <c>SilTaxId</c> de las tablas de mapeo mide 20 (D-061).</summary>
    public const int SilTaxId = 20;

    /// <summary>Un dato adicional.</summary>
    public const int AdditionalData = 200;

    /// <summary>Cantidad de una línea de carga (NUMERIC 8,0).</summary>
    public const int Quantity = 99_999_999;

    /// <summary>Peso máximo de una línea (NUMERIC 12,2).</summary>
    public const decimal Weight = 9_999_999_999.99m;

    /// <summary>Volumen máximo de una línea (NUMERIC 8,2).</summary>
    public const decimal Volume = 999_999.99m;

    /// <summary>Temperatura máxima en valor absoluto (NUMERIC 8,2).</summary>
    public const decimal Temperature = 999_999.99m;

    /// <summary>Documento del cliente que sale de su mapeo (<c>clienteDctoIdentidadNumero</c>, STRING 20).</summary>
    public const int CustomerDocument = 20;

    /// <summary>Documento del transportista que sale de su mapeo (<c>transportistaDctoIdentidadNumero</c>, STRING 20).</summary>
    public const int CarrierDocument = 20;

    /// <summary>Abreviatura ISO de moneda del presupuesto (STRING 3).</summary>
    public const int CurrencyCode = 3;

    /// <summary>Valor máximo de la carga (NUMERIC 11,2).</summary>
    public const decimal CargoValue = 999_999_999.99m;
}

/// <summary>Cita de un valor de SIL dentro de un mensaje de error: acotada, para que un rechazo nunca supere el tamaño publicable.</summary>
public static class QuotedValue
{
    private const string Ellipsis = "…";

    /// <summary>El valor recortado a <see cref="Ort06Limits.SilCode"/> caracteres (con «…» si se recortó).</summary>
    public static string Of(string? value)
    {
        var text = value ?? string.Empty;
        return text.Length <= Ort06Limits.SilCode ? text : string.Concat(text.AsSpan(0, Ort06Limits.SilCode), Ellipsis);
    }
}
