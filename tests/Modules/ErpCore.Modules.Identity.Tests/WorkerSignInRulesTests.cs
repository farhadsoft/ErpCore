using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Identity.Domain;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>What a worker types and which passwords they may have (ERPCO-782).</summary>
public sealed class WorkerSignInRulesTests
{
    [Theory]
    [InlineData("kassir1@482915", "kassir1", "482915")]
    [InlineData("  Kassir1@482915 ", "kassir1", "482915")]
    [InlineData("KASSİR1", "kassir1", null)]
    [InlineData("kassır.2_a-b", "kassir.2_a-b", null)]
    public void A_worker_name_is_read_in_one_form(string typed, string name, string? code)
    {
        Assert.True(SignInNames.TryParseWorker(typed, out var read, out var readCode));
        Assert.Equal(name, read);
        Assert.Equal(code, readCode);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("kas sir")]
    [InlineData("satıcı")]
    [InlineData("şəfəq")]
    [InlineData("kassir1@48291")]
    [InlineData("kassir1@4829150")]
    [InlineData("kassir1@48291a")]
    [InlineData("kassir1@482915@482915")]
    public void Anything_else_is_not_a_worker_name(string typed)
    {
        // "satıcı" folds to "satici", which is a name; the letters outside a-z that do not fold are not.
        Assert.Equal(typed == "satıcı", SignInNames.TryParseWorker(typed, out _, out _));
    }

    [Theory]
    [InlineData("a@b.co", true)]
    [InlineData("kassir1@482915", false)]
    [InlineData("kassir1", false)]
    [InlineData("a@localhost", false)]
    public void An_email_address_has_a_dot_after_the_at_sign(string typed, bool isEmail) =>
        Assert.Equal(isEmail, SignInNames.IsEmail(typed));

    [Fact]
    public void The_spellings_of_one_name_share_one_allowance() =>
        Assert.Equal(SignInNames.LimitKey("kassir1@482915"), SignInNames.LimitKey(" KASSİR1@482915 "));

    [Fact]
    public void A_first_password_is_three_groups_without_lookalike_characters_and_compares_without_hyphens()
    {
        var first = WorkerPassword.NewFirst();

        Assert.Matches("^[a-hjkmnp-z2-9]{4}-[a-hjkmnp-z2-9]{4}-[a-hjkmnp-z2-9]{4}$", first);
        Assert.NotEqual(first, WorkerPassword.NewFirst());
        Assert.Equal(
            WorkerPassword.Canonical(first),
            WorkerPassword.Canonical(" " + first.Replace("-", " ", StringComparison.Ordinal).ToUpperInvariant()));
    }

    [Theory]
    [InlineData("blue kettle on the shelf")]
    [InlineData("qapını bağla axşam")]
    [InlineData("vr7mq2tzx9")]
    public void A_long_enough_password_needs_no_symbols(string password) =>
        Assert.Empty(WorkerPassword.Faults(password, "kassir1"));

    [Theory]
    [InlineData("vr7mq2tzx", new[] { nameof(PasswordFault.TooShort) })]
    [InlineData("my KASSİR1 password", new[] { nameof(PasswordFault.ContainsName) })]
    [InlineData("1234567890", new[] { nameof(PasswordFault.Common) })]
    [InlineData("aaaaaaaaaaaa", new[] { nameof(PasswordFault.Common) })]
    [InlineData("abcabcabcabc", new[] { nameof(PasswordFault.Common) })]
    [InlineData("qwertyuiop", new[] { nameof(PasswordFault.Common) })]
    [InlineData("Password2026!", new[] { nameof(PasswordFault.Common) })]
    [InlineData("şifrə123456", new[] { nameof(PasswordFault.Common) })]
    [InlineData("kassir1", new[] { nameof(PasswordFault.TooShort), nameof(PasswordFault.ContainsName), nameof(PasswordFault.Common) })]
    [InlineData("", new[] { nameof(PasswordFault.TooShort) })]
    public void Every_fault_of_a_password_is_named_at_once(string password, string[] faults) =>
        Assert.Equal(faults, WorkerPassword.Faults(password, "kassir1").Select(fault => fault.ToString()));

    [Fact]
    public void A_password_has_a_longest_length() =>
        Assert.Equal([PasswordFault.TooLong], WorkerPassword.Faults(new string('x', 129), "kassir1"));
}
