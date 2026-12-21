using ErpCore.Modules.Ai.Application;

namespace ErpCore.Modules.Ai.Tests.Assistant;

/// <summary>Criterion 7: what the masker hides and what it leaves alone.</summary>
public sealed class InstructionMaskerTests
{
    [Theory]
    [InlineData("write to aysel.mammadova@example.az today", "write to [email] today")]
    [InlineData("e-mail: Müştəri.Əliyev@şirkət.az", "e-mail: [email]")]
    [InlineData("call +994 50 123 45 67", "call [phone]")]
    [InlineData("call +994501234567", "call [phone]")]
    [InlineData("call +994 (50) 123-45-67.", "call [phone].")]
    [InlineData("call 00994 12 404 50 00", "call [phone]")]
    [InlineData("call (050) 123-45-67", "call [phone]")]
    [InlineData("call 050 123 45 67", "call [phone]")]
    [InlineData("call 055-123-45-67 or 0501234567", "call [phone] or [phone]")]
    [InlineData("call +49 30 1234567", "call [phone]")]
    [InlineData("VÖEN 1403567891 of the buyer", "VÖEN [number] of the buyer")]
    [InlineData("passport 123456789", "passport [number]")]
    [InlineData("account AZ21NABZ00000000137010001944", "account [iban]")]
    [InlineData("account AZ21 NABZ 0000 0000 1370 1000 1944 please", "account [iban] please")]
    [InlineData("account DE89370400440532013000", "account [iban]")]
    [InlineData("sync from https://admin:s3cret@erp.example.com/api", "sync from [url]")]
    public void Personal_and_secret_looking_data_is_masked(string instruction, string expected) =>
        Assert.Equal(expected, InstructionMasker.Mask(instruction));

    [Theory]
    [InlineData("I need VIN and compatible-model fields for a car parts shop")]
    [InlineData("Add x_vin as a string with maxLength 17 and x_compatible_models")]
    [InlineData("Endirim (%) sahəsi əlavə et, ƏDV 18%")]
    [InlineData("Price 12480.00 AZN, weight 2.5 kg, 12345678 pieces")]
    [InlineData("Due 2026-12-11, version 4, order 10 fields")]
    [InlineData("See https://docs.example.com/fields?page=2")]
    [InlineData("Знижка (%) для клієнта, поле x_discount_percent")]
    [InlineData("VIN 1HGCM82633A004352 is an example")]
    public void Ordinary_words_field_names_and_short_numbers_stay(string instruction) =>
        Assert.Equal(instruction, InstructionMasker.Mask(instruction));
}
