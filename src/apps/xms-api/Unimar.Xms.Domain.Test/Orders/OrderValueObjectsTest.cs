using FluentAssertions;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Domain.Test.Orders;

public sealed class OrderValueObjectsTest
{
    [Theory]
    [InlineData("ORD-1")]
    [InlineData("a")]
    public void Un_id_de_orden_valido_se_crea(string value)
    {
        var result = OrderId.Create(value);

        result.IsSuccess.Should().BeTrue();
        result.Value.ToString().Should().Be(value);
        result.Value.Should().Be(OrderId.Create(value).Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" ORD-1")]
    [InlineData("ORD-1 ")]
    [InlineData("ORD\n1")]
    public void Un_id_de_orden_invalido_se_rechaza(string? value)
    {
        OrderId.Create(value).Error.Should().Be(OrderId.Invalid);
    }

    [Fact]
    public void El_id_de_orden_no_pasa_de_128_caracteres()
    {
        OrderId.Create(new string('x', OrderId.MaxLength)).IsSuccess.Should().BeTrue();
        OrderId.Create(new string('x', OrderId.MaxLength + 1)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Un_erpCodigo_valido_se_crea_y_uno_invalido_se_rechaza()
    {
        ErpCodigo.Create("ERP-0001").Value.ToString().Should().Be("ERP-0001");
        ErpCodigo.Create(" ").Error.Should().Be(ErpCodigo.Invalid);
        ErpCodigo.Create(new string('e', ErpCodigo.MaxLength + 1)).IsFailure.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Una_version_menor_que_uno_se_rechaza(long value)
    {
        OrderVersion.Create(value).Error.Should().Be(OrderVersion.Invalid);
    }

    [Fact]
    public void La_primera_version_siempre_es_posterior_a_nada()
    {
        OrderVersion.Create(1).Value.IsNewerThan(null).Should().BeTrue();
    }

    [Theory]
    [InlineData(2, 1, true)]
    [InlineData(1, 1, false)]
    [InlineData(1, 2, false)]
    public void Una_version_es_posterior_solo_si_es_estrictamente_mayor(long incoming, long applied, bool expected)
    {
        var version = OrderVersion.Create(incoming).Value;

        version.IsNewerThan(OrderVersion.Create(applied).Value).Should().Be(expected);
    }

    [Fact]
    public void Las_versiones_se_comparan_por_valor()
    {
        var low = OrderVersion.Create(1).Value;
        var high = OrderVersion.Create(2).Value;

        (low < high).Should().BeTrue();
        (high > low).Should().BeTrue();
        var sameAsLow = OrderVersion.Create(1).Value;
        (low <= sameAsLow).Should().BeTrue();
        (high >= sameAsLow).Should().BeTrue();
        low.CompareTo(high).Should().BeNegative();
        low.ToString().Should().Be("1");
        low.Should().Be(OrderVersion.Create(1).Value);
    }

    [Fact]
    public void Los_value_objects_son_iguales_por_valor_con_operadores_y_hash_coherentes()
    {
        OrderId.Create("ORD-1").Value.Equals(OrderId.Create("ORD-1").Value).Should().BeTrue();
        (OrderId.Create("ORD-1").Value == OrderId.Create("ORD-1").Value).Should().BeTrue();
        (OrderId.Create("ORD-1").Value != OrderId.Create("ORD-2").Value).Should().BeTrue();
        OrderId.Create("ORD-1").Value.GetHashCode().Should().Be(OrderId.Create("ORD-1").Value.GetHashCode());
        ErpCodigo.Create("E-1").Value.Should().Be(ErpCodigo.Create("E-1").Value).And.NotBe(ErpCodigo.Create("E-2").Value);
    }

    [Fact]
    public void La_version_se_iguala_por_valor_y_tolera_nulos()
    {
        var one = OrderVersion.Create(1).Value;
        OrderVersion? none = null;

        one.Equals(OrderVersion.Create(1).Value).Should().BeTrue();
        one.Equals(OrderVersion.Create(2).Value).Should().BeFalse();
        one.Equals(none).Should().BeFalse();
        one.Equals("1").Should().BeFalse();
        one.CompareTo(none).Should().BePositive();
        one.GetHashCode().Should().Be(OrderVersion.Create(1).Value.GetHashCode());
    }
}
