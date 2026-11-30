using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Domain.Adapters;

/// <summary>Errores de validación del código de adaptador y de su selector.</summary>
public static class AdapterCodeErrors
{
    public static readonly Error Empty = new("adapter_code.empty", "El código del adaptador no puede estar vacío.");

    public static readonly Error Format = new(
        "adapter_code.format", "El código debe tener la forma <SIS>-<FAM>-<NN>, por ejemplo LGW-ORT-06.");

    public static readonly Error InvalidSystem = new(
        "adapter_code.system_invalid", "El sistema son de 2 a 5 letras mayúsculas ASCII.");

    public static readonly Error InvalidFamily = new(
        "adapter_code.family_invalid", "La familia son de 2 a 5 letras mayúsculas ASCII.");

    public static readonly Error InvalidNumber = new(
        "adapter_code.number_invalid", "El número del adaptador son exactamente dos dígitos.");

    public static readonly Error InvalidSelector = new(
        "adapter_selector.format", "El selector debe ser <SIS>, <SIS>-<FAM> o <SIS>-<FAM>-<NN>.");
}
