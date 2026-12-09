using System.Text.Json;
using System.Text.Json.Serialization;

namespace OptimaFY.Core.Domain.Sla;

/// <summary>
/// Serialises a <see cref="WorkingWeek"/> as its canonical CSV ("sunday,monday,..."). The value object has no
/// settable day set, so it carries a converter instead of a deserialisation constructor - which also keeps the
/// wire form readable in an audit trail or a publication snapshot.
/// </summary>
public sealed class WorkingWeekJsonConverter : JsonConverter<WorkingWeek>
{
    public override WorkingWeek Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String
            ? WorkingWeek.Parse(reader.GetString(), WorkingWeek.MondayToFriday)
            : WorkingWeek.MondayToFriday;

    public override void Write(
        Utf8JsonWriter writer,
        WorkingWeek value,
        JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToCsv());
}
