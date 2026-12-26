using System.Text.Json.Serialization;
using Elastic.CommonSchema;
using Elastic.CommonSchema.Serialization;
using Elastic.CommonSchema.Serilog;
using Serilog.Events;

namespace Common.Logging;

/// <summary>
/// A log line in Elasticsearch. The names are those of the Elastic Common Schema. The names in
/// <see cref="KeptFields"/> also stay below "fields", where the old sink wrote them, so one
/// filter in Kibana finds old and new logs.
/// </summary>
[JsonConverter(typeof(EcsDocumentJsonConverterFactory))]
public class LogDocument : LogEventEcsDocument
{
    private static readonly string[] KeptFields =
        ["ApplicationName", "EnvironmentName", "CorrelationId", "correlationId"];

    protected override void WriteAdditionalProperties(Action<string, object> write)
    {
        var fields = KeptFields
            .Where(name => Text(LogEvent, name) is not null)
            .ToDictionary(name => name, name => Text(LogEvent, name)!);
        if (fields.Count > 0) write("fields", fields);
    }

    internal static LogDocument AddService(LogDocument document, LogEvent logEvent)
    {
        document.Service = new Service
        {
            Name = Text(logEvent, "ApplicationName"),
            Environment = Text(logEvent, "EnvironmentName")
        };
        return document;
    }

    private static string? Text(LogEvent logEvent, string name) =>
        logEvent.Properties.TryGetValue(name, out var value) && value is ScalarValue scalar
            ? scalar.Value?.ToString()
            : null;
}
