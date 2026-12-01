using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Validation;

/// <summary>
/// Puerto «validar» de ORT-06 (RF-XMS-003, CA-XMS-004 y 005): traduce la foto de <c>ServiceOrderSent</c> de SIL al modelo interno
/// (<see cref="ServiceOrderSentReader"/>, D-055 y D-056) y lo pasa por las especificaciones de la acción pedida. Deja el modelo interno
/// como <c>data</c> de la solicitud para los pasos siguientes. No llama a nadie ni consulta ninguna base: el rechazo vuelve a SIL con todos
/// los motivos.
/// </summary>
public sealed class Ort06Validator(Ort06Options options) : IOrderValidator
{
    /// <inheritdoc />
    public Result<OrderRequest> Validate(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var data = ServiceOrderSentReader.Read(request, options);
        return data.IsFailure
            ? Result<OrderRequest>.Failure(data.Error)
            : ValidateModel(request with { Data = Ort06OrderDataReader.Serialize(data.Value) });
    }

    /// <summary>
    /// Valida una solicitud cuyo <c>data</c> ya es el modelo interno (<see cref="Ort06OrderData"/>): el segundo tramo de
    /// <see cref="Validate"/>, expuesto para probar cada regla sobre el modelo.
    /// </summary>
    public Result<OrderRequest> ValidateModel(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var data = Ort06OrderDataReader.Read(request);
        if (data.IsFailure)
        {
            return Result<OrderRequest>.Failure(data.Error);
        }

        var verdict = Ort06Specifications.For(request.Action).Validate(new Ort06Candidate(request, data.Value, options));
        return verdict.IsSuccess ? Result<OrderRequest>.Success(request) : Result<OrderRequest>.Failure(verdict.Error);
    }
}
