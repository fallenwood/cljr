using System.Collections.Concurrent;

namespace ClojureLspClr.Services;

public class DocumentStore
{
    private readonly ConcurrentDictionary<string, string> _documents = new();

    public void Open(string uri, string text) => _documents[uri] = text;

    public void Update(string uri, string text) => _documents[uri] = text;

    public void Close(string uri) => _documents.TryRemove(uri, out _);

    public string? GetText(string uri)
    {
        _documents.TryGetValue(uri, out var text);
        return text;
    }

    public IEnumerable<string> GetOpenUris() => _documents.Keys;

    /// <summary>
    /// Apply an incremental text edit (range replacement) to a stored document.
    /// </summary>
    public string ApplyChange(string uri, int startLine, int startChar, int endLine, int endChar, string newText)
    {
        var text = GetText(uri) ?? "";
        int startOffset = PositionToOffset(text, startLine, startChar);
        int endOffset = PositionToOffset(text, endLine, endChar);
        var result = string.Concat(text.AsSpan(0, startOffset), newText, text.AsSpan(endOffset));
        _documents[uri] = result;
        return result;
    }

    private static int PositionToOffset(string text, int line, int character)
    {
        int offset = 0;
        int currentLine = 0;

        while (currentLine < line && offset < text.Length)
        {
            if (text[offset] == '\n')
                currentLine++;
            offset++;
        }

        // Advance by character within the target line, respecting line boundaries
        int remaining = character;
        while (remaining > 0 && offset < text.Length && text[offset] != '\n')
        {
            offset++;
            remaining--;
        }

        return offset;
    }
}
