using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// The JSON a refused posting is stored as and the retry reads back. It needs its own options because <see cref="Currency"/> is a
/// readonly struct whose code has no setter: System.Text.Json writes <c>{"Code":"PLN"}</c> and cannot read it back, which a retry
/// would see as an empty currency and a <c>ledger.currency_mismatch</c>. The converter below keeps the code as a bare string.
/// An event without a currency is never stored: writing throws, so the message is parked and not marked handled (GH #1140).
/// Rows written before that hold <c>null</c>, and the retry reads them as the currency it is given.
/// </summary>
internal static class LedgerPayload
{
    private static readonly JsonSerializerOptions Options = OptionsFor(default);

    // Settings carry their own cache of type shapes, so they are built once per currency, not once per row.
    private static readonly ConcurrentDictionary<Currency, JsonSerializerOptions> ReadOptions = new();

    public static string Serialize(object message) =>
        JsonSerializer.Serialize(message, message.GetType(), Options);

    public static T? Deserialize<T>(string payload, Currency ifMissing) => JsonSerializer.Deserialize<T>(payload, ReadOptions.GetOrAdd(ifMissing, OptionsFor));

    private static JsonSerializerOptions OptionsFor(Currency ifMissing) => new(JsonSerializerDefaults.Web)
    {
        Converters = { new CurrencyCodeConverter(ifMissing) },
    };

    /// <summary>A currency on the payload is its ISO code, nothing else.</summary>
    private sealed class CurrencyCodeConverter(Currency ifMissing) : JsonConverter<Currency>
    {
        public override Currency Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.Null
                ? ifMissing
                : new(reader.GetString() ?? throw new JsonException("A currency on a stored payload is a code."));

        public override void Write(Utf8JsonWriter writer, Currency value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Code ?? throw new JsonException("A posting without a currency is not stored."));
    }
}
