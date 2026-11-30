using Unimar.Xms.Adapters.Lgw.Ort06.Sil;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Validation;

/// <summary>
/// Puerto «validar» de ORT-06 (RF-XMS-003, CA-XMS-004 y 005): lee los datos de SIL y los pasa por las especificaciones de la
/// acción pedida. No llama a nadie ni consulta ninguna base: el rechazo vuelve a SIL con todos los motivos.
/// </summary>
public sealed class Ort06Validator(Ort06Options options) : IOrderValidator
{
    /// <inheritdoc />
    public Result<OrderRequest> Validate(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var data = SilOrderReader.Read(request);
        if (data.IsFailure)
        {
            return Result<OrderRequest>.Failure(data.Error);
        }

        var verdict = Ort06Specifications.For(request.Action).Validate(new Ort06Candidate(request, data.Value, options));
        return verdict.IsSuccess ? Result<OrderRequest>.Success(request) : Result<OrderRequest>.Failure(verdict.Error);
    }
}
