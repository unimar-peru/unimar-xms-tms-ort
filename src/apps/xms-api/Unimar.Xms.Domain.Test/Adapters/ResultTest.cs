using FluentAssertions;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Domain.Test.Adapters;

public sealed class ResultTest
{
    [Fact]
    public void Un_exito_expone_su_valor_y_no_tiene_error()
    {
        var result = Result<int>.Success(7);

        result.IsSuccess.Should().BeTrue();
        result.IsFailure.Should().BeFalse();
        result.Value.Should().Be(7);
        var readError = () => result.Error;
        readError.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Un_fallo_expone_su_error_y_no_tiene_valor()
    {
        var error = new Error("x.y", "mensaje");
        var result = Result<int>.Failure(error);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(error);
        var readValue = () => result.Value;
        readValue.Should().Throw<InvalidOperationException>();
    }
}
