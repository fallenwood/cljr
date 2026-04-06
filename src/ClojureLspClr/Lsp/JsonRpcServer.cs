using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClojureLspClr.Lsp;

public class JsonRpcServer
{
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public JsonRpcServer(Stream input, Stream output)
    {
        _input = input;
        _output = output;
    }

    public async Task<JsonDocument?> ReadMessageAsync()
    {
        int contentLength = -1;
        while (true)
        {
            var line = await ReadLineAsync();
            if (line == null) return null;
            if (line.Length == 0) break;
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                contentLength = int.Parse(line["Content-Length:".Length..].Trim());
        }

        if (contentLength < 0) return null;

        var buffer = new byte[contentLength];
        int read = 0;
        while (read < contentLength)
        {
            var n = await _input.ReadAsync(buffer.AsMemory(read, contentLength - read));
            if (n == 0) return null;
            read += n;
        }

        return JsonDocument.Parse(buffer);
    }

    public async Task SendResponseAsync(JsonElement id, object? result)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            id.WriteTo(writer);
            writer.WritePropertyName("result");
            if (result != null)
                JsonSerializer.Serialize(writer, result, result.GetType(), JsonOptions);
            else
                writer.WriteNullValue();
            writer.WriteEndObject();
        }
        await SendRawAsync(buffer.ToArray());
    }

    public async Task SendErrorAsync(JsonElement id, int code, string message)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            id.WriteTo(writer);
            writer.WritePropertyName("error");
            writer.WriteStartObject();
            writer.WriteNumber("code", code);
            writer.WriteString("message", message);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        await SendRawAsync(buffer.ToArray());
    }

    public async Task SendNotificationAsync(string method, object? @params)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WriteString("method", method);
            writer.WritePropertyName("params");
            if (@params != null)
                JsonSerializer.Serialize(writer, @params, @params.GetType(), JsonOptions);
            else
            {
                writer.WriteStartObject();
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        await SendRawAsync(buffer.ToArray());
    }

    public T? Deserialize<T>(JsonElement element) =>
        JsonSerializer.Deserialize<T>(element.GetRawText(), JsonOptions);

    private async Task SendRawAsync(byte[] json)
    {
        var header = Encoding.UTF8.GetBytes($"Content-Length: {json.Length}\r\n\r\n");
        await _writeLock.WaitAsync();
        try
        {
            await _output.WriteAsync(header);
            await _output.WriteAsync(json);
            await _output.FlushAsync();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task<string?> ReadLineAsync()
    {
        var sb = new StringBuilder();
        var buf = new byte[1];
        while (true)
        {
            var n = await _input.ReadAsync(buf);
            if (n == 0) return sb.Length > 0 ? sb.ToString() : null;
            var c = (char)buf[0];
            if (c == '\n')
                return sb.ToString().TrimEnd('\r');
            sb.Append(c);
        }
    }
}
