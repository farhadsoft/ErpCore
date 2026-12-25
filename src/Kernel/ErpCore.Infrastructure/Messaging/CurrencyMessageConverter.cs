using System.Text.Json;
using System.Text.Json.Serialization;
using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Messaging;

/// <summary>
/// A currency inside a stored message. <see cref="Currency"/> is a readonly struct whose code has no setter, so System.Text.Json
/// writes <c>{"code":"PLN"}</c> and reads it back empty: a message read back from the store (after a restart, on a replay, or when a
/// very large load leaves more waiting than memory holds) then carried no currency and the ledger refused it (GH #1140). This converter is for the bus's serializer only, never the API's. It
/// writes the object every version has written, so an older version reads a message of this one as it reads its own, and it also
/// reads a bare code. A currency with no code is refused both ways: sending it fails the request that tried, inside its transaction,
/// and a stored message without one goes to the error queue, never marked handled.
/// </summary>
internal sealed class CurrencyMessageConverter : JsonConverter<Currency>
{
    private const string NoCode = "A currency in a message is its code.";

    public override Currency Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        string? code = null;
        if (reader.TokenType == JsonTokenType.String)
        {
            code = reader.GetString();
        }
        else if (reader.TokenType == JsonTokenType.StartObject)
        {
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                var isCode = string.Equals(reader.GetString(), "code", StringComparison.OrdinalIgnoreCase);
                reader.Read();
                if (isCode)
                {
                    code = reader.GetString();
                }
                else
                {
                    reader.Skip();
                }
            }
        }

        return string.IsNullOrEmpty(code) ? throw new JsonException(NoCode) : new Currency(code);
    }

    public override void Write(Utf8JsonWriter writer, Currency value, JsonSerializerOptions options)
    {
        if (value.Code is null)
        {
            throw new JsonException(NoCode);
        }

        writer.WriteStartObject();
        writer.WriteString("code", value.Code);
        writer.WriteEndObject();
    }
}
