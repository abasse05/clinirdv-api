using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CliniRdv.Api.Http;

/// <summary>
/// Instants écrits en ISO 8601 UTC à la seconde (« 2026-12-07T09:30:00Z »), comme l'attend le front
/// (<c>lib/types.ts</c>). Sans ce convertisseur, System.Text.Json écrirait « +00:00 » et les fractions de seconde.
/// </summary>
public sealed class InstantUtcJsonConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        DateTimeOffset.Parse(reader.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).ToUniversalTime();

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
}
