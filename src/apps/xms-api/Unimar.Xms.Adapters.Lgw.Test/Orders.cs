using System.Text.Json;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>Cuerpos de ORT-06 para las pruebas: una orden mínima válida según el PDF v3 y la anulación.</summary>
internal static class Orders
{
    public static string Valid(string erp, Action<Dictionary<string, object?>>? change = null)
    {
        var header = new Dictionary<string, object?>
        {
            ["clienteDctoIdentidadNumero"] = "20100412447", ["erpCodigo"] = erp, ["ftlltl"] = "F", ["valor"] = 1500.5m,
            ["categoriaCargaCodigoERP"] = "CAT-1", ["categoriaCargaNombre"] = "Categoria", ["tipoCargaCodigoERP"] = "TC-1",
            ["tipoCargaNombre"] = "Tipo", ["prioridadNombre"] = "BAJA", ["centroCostoCodigo"] = "CC-1", ["puntoaPunto"] = false,
            ["entregaTotalUnViaje"] = true, ["fechaInicioReq"] = "2026-01-15T08:30:00", ["fechaFinReq"] = "2026-01-15T18:30:00",
            ["carga"] = new object[] { new { nombre = "Contenedor 40RH Lleno", undCantidadNombre = "Contenedor", cantidad = 2, peso = 40000.5, volumen = 134.6 } },
            ["recojo"] = new object[] { new { localRecojoNombre = "Deposito", localRecojoDireccion = "Av 1", localRecojoUbigeo = "070101", localRecojoLatitud = "-12.05", ortRECLocalLongitud = "-77.1", ventanaHorariaInicio = "2026-01-15T08:30", ventanaHorariaFin = "2026-01-15T09:30" } },
            ["entrega"] = new object[] { new { localEntregaNombre = "Planta", localEntregaDireccion = "Av 2", localEntregaUbigeo = "070101", localEntregaLatitud = "-12.0", localEntregaLongitud = "-77.0", ventanaHorariaInicio = "2026-01-15T12:00", ventanaHorariaFin = "2026-01-15T13:00" } },
            ["plan"] = new object[]
            {
                new
                {
                    localRecojoNombre = "Deposito", localRecojoVentanaHorariaInicio = "2026-01-15T08:30", localRecojoVentanaHorariaFin = "2026-01-15T09:30",
                    localEntregaNombre = "Planta", localEntregaVentanaHorariaInicio = "2026-01-15T12:00:00", localEntregaVentanaHorariaFin = "2026-01-15T13:00:00",
                    cargas = new object[] { new { nombre = "Contenedor 40RH Vacio", cantidad = 2, peso = 40000.5, volumen = 134.6 } },
                },
            },
        };
        change?.Invoke(header);
        return JsonSerializer.Serialize(new { cabecera = new[] { header } });
    }

    public static string Cancel(string erp) => JsonSerializer.Serialize(new { cabecera = new[] { new { clienteDctoIdentidadNumero = "20100412447", erpCodigo = erp, evento = "C", notas = "motivo" } } });
}
