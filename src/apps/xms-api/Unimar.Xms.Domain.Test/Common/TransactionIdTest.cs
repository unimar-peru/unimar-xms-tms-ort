using FluentAssertions;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Domain.Test.Common;

public sealed class TransactionIdTest
{
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Theory]
    [InlineData("TX-2026-ABCDEFGH")]
    [InlineData("TX-1999-01234567")]
    public void Un_localizador_con_la_forma_esperada_se_adopta_tal_cual(string candidate)
    {
        var result = TransactionId.Create(candidate);

        result.IsSuccess.Should().BeTrue();
        result.Value.Value.Should().Be(candidate);
        result.Value.ToString().Should().Be(candidate);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("tx-2026-ABCDEFGH")]
    [InlineData("TX-26-ABCDEFGH")]
    [InlineData("TX-2026-ABCDEFGI")]
    [InlineData("TX-2026-ABCDEFG")]
    [InlineData("TX-20X6-ABCDEFGH")]
    [InlineData("TX_2026_ABCDEFGH")]
    public void Un_localizador_mal_formado_se_rechaza(string? candidate)
    {
        var result = TransactionId.Create(candidate);

        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(TransactionId.Invalid);
        TransactionId.IsWellFormed(candidate).Should().BeFalse();
    }

    [Fact]
    public void Uno_nuevo_lleva_el_anio_del_reloj_y_es_valido()
    {
        var id = TransactionId.Next(new FixedTime(new DateTimeOffset(2031, 5, 1, 0, 0, 0, TimeSpan.Zero)));

        id.Value.Should().StartWith("TX-2031-");
        TransactionId.IsWellFormed(id.Value).Should().BeTrue();
    }

    [Fact]
    public void Dos_localizadores_nuevos_difieren()
    {
        var time = new FixedTime(DateTimeOffset.UnixEpoch);

        TransactionId.Next(time).Should().NotBe(TransactionId.Next(time));
    }
}
