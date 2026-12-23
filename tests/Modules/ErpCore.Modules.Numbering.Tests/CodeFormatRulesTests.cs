using System.Diagnostics;
using ErpCore.Modules.Numbering.Domain;

namespace ErpCore.Modules.Numbering.Tests;

public sealed class CodeFormatRulesTests
{
    [Theory]
    [InlineData("P-", false, 5, 1, "P-00001")]
    [InlineData("A-", false, 3, 1, "A-001")]
    [InlineData("MAL-", true, 5, 1, "MAL-2026-00001")]
    [InlineData("", false, 5, 42, "00042")]
    [InlineData("P-", false, 5, 100_000, "P-100000")]
    public void A_code_is_the_stem_and_the_padded_number(string prefix, bool yearPart, int digits, long value, string expected) =>
        Assert.Equal(expected, CodeFormatRules.Render(CodeFormatRules.Stem(prefix, yearPart, 2026), digits, value));

    [Theory]
    [InlineData("")]
    [InlineData("P-")]
    [InlineData("ТОВ-")]
    [InlineData("Ə_1./-")]
    [InlineData("ABCDEFGHIJKLMNOP")]
    public void A_prefix_of_letters_digits_and_four_marks_is_accepted(string prefix) =>
        Assert.Equal(prefix, CodeFormatRules.NormalizePrefix(prefix).Value);

    [Theory]
    [InlineData(null)]
    [InlineData("-P")]
    [InlineData("P ")]
    [InlineData("P%")]
    [InlineData("P\u202E")]
    [InlineData("P\u200D")]
    [InlineData("P\n")]
    [InlineData("ABCDEFGHIJKLMNOPQ")]
    public void Any_other_prefix_is_refused_with_the_field(string? prefix)
    {
        var refused = CodeFormatRules.NormalizePrefix(prefix);

        Assert.Equal("numbering.prefix_invalid", refused.Error?.Code);
        Assert.Contains("/prefix", refused.Error!.Fields!.Keys);
    }

    [Fact]
    public void A_lone_surrogate_is_refused() =>
        Assert.Equal("numbering.prefix_invalid", CodeFormatRules.NormalizePrefix("P" + '\uD800').Error?.Code);

    [Fact]
    public void A_prefix_is_stored_in_normal_form_C() =>
        Assert.Equal("\u00D6-", CodeFormatRules.NormalizePrefix("O\u0308-").Value);

    [Fact]
    public void The_longest_prefix_is_accepted_when_every_character_is_written_with_four()
    {
        var written = string.Concat(Enumerable.Repeat("\u03B1\u0313\u0300\u0345", 16));

        Assert.Equal(new string('\u1F82', 16), CodeFormatRules.NormalizePrefix(written).Value);
    }

    [Fact]
    public void A_long_run_of_combining_marks_is_refused_at_once()
    {
        // Normalizing this text takes many seconds; refusing it by its length takes microseconds.
        var marks = "a" + new string('\u0301', 80_000) + new string('\u0316', 80_000);
        var watch = Stopwatch.StartNew();

        var refused = CodeFormatRules.NormalizePrefix(marks);

        Assert.Equal("numbering.prefix_invalid", refused.Error?.Code);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"The refusal took {watch.Elapsed}.");
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(9, true)]
    [InlineData(10, false)]
    public void Digits_are_between_1_and_9(int digits, bool valid) =>
        Assert.Equal(valid ? null : "numbering.digits_invalid", CodeFormatRules.ValidateDigits(digits)?.Code);

    [Theory]
    [InlineData(500, 5, 500)]
    [InlineData(100_020, 5, 99_999)]
    [InlineData(999_999_999, 9, 999_999_999)]
    public void A_typed_number_counts_up_to_the_width_of_the_format(long typed, int digits, long expected) =>
        Assert.Equal(expected, CodeFormatRules.CapTyped(typed, digits));
}
