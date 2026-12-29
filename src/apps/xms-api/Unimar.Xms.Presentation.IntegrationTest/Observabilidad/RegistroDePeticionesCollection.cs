using Unimar.Xms.Presentation.IntegrationTest.Support;

namespace Unimar.Xms.Presentation.IntegrationTest.Observabilidad;

/// <summary>
/// Las pruebas que leen el sink en memoria y la fuente global de actividades de la petición comparten UN host y corren una tras otra:
/// cada una vacía el sink al empezar y, en paralelo con otro host, una actividad que aún no terminó o un host que arranca a la vez
/// vuelven la prueba inestable.
/// </summary>
[CollectionDefinition(Name)]
public sealed class RegistroDePeticionesCollection : ICollectionFixture<XmsApiFactory>
{
    public const string Name = "Registro de peticiones";
}
