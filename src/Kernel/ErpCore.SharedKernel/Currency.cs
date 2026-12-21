namespace ErpCore.SharedKernel;

/// <summary>A currency identified by its three-letter uppercase ISO 4217 code (for example <c>PLN</c>).</summary>
public readonly record struct Currency
{
    public Currency(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.Length != 3 || !code.All(char.IsAsciiLetterUpper))
        {
            throw new ArgumentException("A currency code is exactly three uppercase ASCII letters.", nameof(code));
        }

        Code = code;
    }

    public string Code { get; }

    public override string ToString() => Code;
}
