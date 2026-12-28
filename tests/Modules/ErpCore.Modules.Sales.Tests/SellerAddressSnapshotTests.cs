using System.Text.Json;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Sales.Infrastructure;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Sales.Tests;

/// <summary>What posting stores of the seller's address and phone, and what an older stored address reads as.</summary>
public sealed class SellerAddressSnapshotTests
{
    private static readonly CompanyAddress Address = new("Nizami 1", null, "Bakı", "AZ1000");

    [Fact]
    public void The_phone_is_stored_with_the_address() =>
        Assert.Equal(
            new SellerAddressSnapshot("Nizami 1", null, "Bakı", "AZ1000", "+994 12"),
            Read(SellerAddressSnapshot.Of(Profile(Address, " +994 12 "))));

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Without_a_phone_the_stored_address_is_what_it_always_was(string? phone) =>
        Assert.Equal(JsonSerializer.Serialize(Address), SellerAddressSnapshot.Of(Profile(Address, phone)));

    [Fact]
    public void A_company_without_an_address_stores_its_phone_alone_and_without_both_nothing()
    {
        Assert.Equal(new SellerAddressSnapshot(null, null, null, null, "+994 12"), Read(SellerAddressSnapshot.Of(Profile(null, "+994 12"))));
        Assert.Null(SellerAddressSnapshot.Of(Profile(null, null)));
    }

    private static SellerAddressSnapshot? Read(string? json) => JsonSerializer.Deserialize<SellerAddressSnapshot>(json!);

    private static TenantProfile Profile(CompanyAddress? address, string? phone) => new(
        new TenantId(Guid.Parse("0195f000-0000-7000-8000-0000000000aa")), "AZ", new Currency("AZN"), "Alfa",
        null, address, null, phone, null, null, null, null, null, true, "Asia/Baku");
}
