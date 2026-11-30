using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Application.Adapters;

/// <summary>
/// Nombres derivados del código del adaptador (D-006): el grupo de consumo y la DLQ nacen del código, nunca se escriben a
/// mano. El grupo sigue ADR-0249 D4 (<c>&lt;sistema&gt;-&lt;propósito&gt;</c>) y la DLQ es <c>dlq.&lt;grupo&gt;</c> (D10).
/// </summary>
public static class AdapterNaming
{
    private const string GroupPrefix = "xms-";
    private const string DeadLetterPrefix = "dlq.";
    private const string LeaderPrefix = "xms:leader:";

    /// <summary>Error de un grupo que no corresponde a ningún adaptador.</summary>
    public static readonly Error NotAnAdapterGroup = new("adapter.group.invalid", "El grupo de consumo no deriva de un código de adaptador.");

    /// <summary>Grupo de consumo del adaptador: <c>xms-lgw-ort-06</c>.</summary>
    public static string ConsumerGroup(AdapterCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return GroupPrefix + code.Slug;
    }

    /// <summary>Topic de mensajes envenenados del grupo del adaptador: <c>dlq.xms-lgw-ort-06</c>.</summary>
    public static string DeadLetterTopic(AdapterCode code) => DeadLetterPrefix + ConsumerGroup(code);

    /// <summary>Recurso del candado de líder del adaptador (<c>sp_getapplock</c>, D-036): <c>xms:leader:LGW-ORT-06</c>.</summary>
    public static string LeaderResource(AdapterCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return LeaderPrefix + code;
    }

    /// <summary>Recupera el código del adaptador a partir de su grupo de consumo.</summary>
    public static Result<AdapterCode> CodeOfGroup(string? group)
    {
        if (group is null || !group.StartsWith(GroupPrefix, StringComparison.Ordinal))
        {
            return Result<AdapterCode>.Failure(NotAnAdapterGroup);
        }

        var code = AdapterCode.Create(group[GroupPrefix.Length..].ToUpperInvariant());
        return code.IsSuccess ? code : Result<AdapterCode>.Failure(NotAnAdapterGroup);
    }
}
