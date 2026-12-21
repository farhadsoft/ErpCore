using System.Text.Json;
using System.Text.Json.Serialization;

namespace ErpCore.Modules.Ai.Infrastructure;

/// <summary>
/// A provider key (Design 8). It prints, serialises and logs as <see cref="Redacted"/>; only <see cref="Reveal"/> returns
/// the value, and its one caller hands it to the provider SDK's credential.
/// </summary>
[JsonConverter(typeof(SecretStringJsonConverter))]
internal sealed class SecretString
{
    public const string Redacted = "[redacted]";

    private readonly string _value;

    private SecretString(string value) => _value = value;

    /// <summary>The secret, or <c>null</c> for a missing or blank value.</summary>
    public static SecretString? From(string? value) => string.IsNullOrWhiteSpace(value) ? null : new SecretString(value.Trim());

    public string Reveal() => _value;

    public override string ToString() => Redacted;

    private sealed class SecretStringJsonConverter : JsonConverter<SecretString>
    {
        public override SecretString Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException("A secret is never read from JSON.");

        public override void Write(Utf8JsonWriter writer, SecretString value, JsonSerializerOptions options) =>
            writer.WriteStringValue(Redacted);
    }
}
