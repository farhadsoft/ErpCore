using System.Text.Json;
using System.Text.Json.Serialization;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// The JSON a refused posting is stored as and the retry reads back. It needs its own options because <see cref="Currency"/> is a
/// readonly struct whose code has no setter: System.Text.Json writes <c>{"Code":"PLN"}</c> and cannot read it back, which a retry
/// would see as an empty currency and a <c>ledger.currency_mismatch</c>. The converter below keeps the code as a bare string.
/// </summary>
internal static class LedgerPayload
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new CurrencyCodeConverter() },
    };

    public static string Serialize(object message) =>
        JsonSerializer.Serialize(message, message.GetType(), Options);

    public static T? Deserialize<T>(string payload) => JsonSerializer.Deserialize<T>(payload, Options);

    /// <summary>A currency on the payload is its ISO code, nothing else.</summary>
    private sealed class CurrencyCodeConverter : JsonConverter<Currency>
    {
        public override Currency Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(reader.GetString() ?? throw new JsonException("A currency on a stored payload is a code."));

        public override void Write(Utf8JsonWriter writer, Currency value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Code);
    }
}
