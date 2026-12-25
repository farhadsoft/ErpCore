using ErpCore.Modules.Catalog.Domain;

namespace ErpCore.Modules.Catalog.Tests;

/// <summary>How a characteristic value's text is stored and compared (plan 58 part B, C-4).</summary>
public sealed class ProductCharacteristicTextTests
{
    [Theory]
    [InlineData("İpək", "ipək")]
    [InlineData("qırmızı", "QIRMIZI")]
    [InlineData("sarı", "SARI")]
    [InlineData("Açıq", "AÇIQ")]
    public void Azerbaijani_dotted_and_dotless_i_count_as_one_letter(string first, string second) =>
        Assert.Equal(ProductCharacteristic.Key(first), ProductCharacteristic.Key(second));

    [Fact]
    public void Half_a_surrogate_pair_is_refused_and_a_whole_pair_is_kept()
    {
        foreach (var half in new[] { (char)0xD800, (char)0xDC00 })
        {
            Assert.Equal("catalog.characteristic_invalid", ProductCharacteristic.Clean("Re" + half + "d").Error?.Code);
            Assert.Equal("catalog.characteristic_invalid", ProductCharacteristic.Clean("Red" + half).Error?.Code);
        }

        Assert.Equal("Red \U0001F534", ProductCharacteristic.Clean(" Red \U0001F534 ").Value);
    }
}
