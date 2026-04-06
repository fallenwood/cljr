using System.Diagnostics;
using System.Text.Json;

namespace ClojureLspClr.Lsp;

public enum LogLevel
{
    Off = 0,
    Messages = 1,
    Verbose = 2
}

public class LspLogger
{
    private readonly TextWriter _writer;
    private readonly Stopwatch _uptime = Stopwatch.StartNew();

    public LogLevel Level { get; set; } = LogLevel.Messages;

    public LspLogger(TextWriter writer)
    {
        _writer = writer;
    }

    public void LogIncomingRequest(string method, JsonElement id, JsonElement @params)
    {
        if (Level < LogLevel.Messages) return;

        var idStr = FormatId(id);
        var line = $"[{Timestamp}] ← request #{idStr} {method}";

        if (Level >= LogLevel.Verbose)
            line += $"\n  params: {FormatJson(@params)}";

        Write(line);
    }

    public void LogIncomingNotification(string method, JsonElement @params)
    {
        if (Level < LogLevel.Messages) return;

        var line = $"[{Timestamp}] ← notification {method}";

        if (Level >= LogLevel.Verbose)
            line += $"\n  params: {FormatJson(@params)}";

        Write(line);
    }

    public void LogOutgoingResponse(string method, JsonElement id, object? result, long elapsedMs)
    {
        if (Level < LogLevel.Messages) return;

        var idStr = FormatId(id);
        var line = $"[{Timestamp}] → response #{idStr} {method} ({elapsedMs}ms)";

        if (Level >= LogLevel.Verbose)
            line += $"\n  result: {FormatObject(result)}";

        Write(line);
    }

    public void LogOutgoingError(string method, JsonElement id, int code, string message, long elapsedMs)
    {
        if (Level < LogLevel.Messages) return;

        var idStr = FormatId(id);
        Write($"[{Timestamp}] → error #{idStr} {method} code={code} ({elapsedMs}ms)\n  {message}");
    }

    public void LogOutgoingNotification(string method, object? @params)
    {
        if (Level < LogLevel.Messages) return;

        var line = $"[{Timestamp}] → notification {method}";

        if (Level >= LogLevel.Verbose)
            line += $"\n  params: {FormatObject(@params)}";

        Write(line);
    }

    public void LogInfo(string message)
    {
        if (Level < LogLevel.Messages) return;
        Write($"[{Timestamp}] {message}");
    }

    public void LogError(string message, Exception? ex = null)
    {
        if (Level < LogLevel.Messages) return;
        var line = $"[{Timestamp}] ERROR: {message}";
        if (ex != null)
            line += $"\n  {ex.GetType().Name}: {ex.Message}";
        Write(line);
    }

    private string Timestamp => _uptime.Elapsed.ToString(@"hh\:mm\:ss\.fff");

    private void Write(string message)
    {
        try { _writer.WriteLine(message); _writer.Flush(); }
        catch { /* ignore write failures */ }
    }

    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    private static string FormatId(JsonElement id) =>
        id.ValueKind == JsonValueKind.Number ? id.GetInt64().ToString() : id.GetRawText();

    private static string FormatJson(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Undefined) return "{}";

        try
        {
            using var doc = JsonDocument.Parse(element.GetRawText());
            return JsonSerializer.Serialize(doc.RootElement, PrettyJsonOptions);
        }
        catch
        {
            return element.GetRawText();
        }
    }

    private static string FormatObject(object? result)
    {
        if (result == null) return "null";

        try
        {
            return JsonSerializer.Serialize(result, result.GetType(), PrettyJsonOptions);
        }
        catch
        {
            return result.GetType().Name;
        }
    }
}
