namespace ClojureLspClr.Lsp;

// === Base Types ===

public class Position
{
    public int Line { get; set; }
    public int Character { get; set; }
}

public class Range
{
    public Position Start { get; set; } = new();
    public Position End { get; set; } = new();
}

public class Location
{
    public string Uri { get; set; } = "";
    public Range Range { get; set; } = new();
}

public class TextDocumentIdentifier
{
    public string Uri { get; set; } = "";
}

public class TextDocumentItem
{
    public string Uri { get; set; } = "";
    public string LanguageId { get; set; } = "";
    public int Version { get; set; }
    public string Text { get; set; } = "";
}

public class VersionedTextDocumentIdentifier
{
    public string Uri { get; set; } = "";
    public int Version { get; set; }
}

public class MarkupContent
{
    public string Kind { get; set; } = "markdown";
    public string Value { get; set; } = "";
}

// === Initialize ===

public class InitializeResult
{
    public ServerCapabilities Capabilities { get; set; } = new();
    public ServerInfo? ServerInfo { get; set; }
}

public class ServerInfo
{
    public string Name { get; set; } = "";
    public string? Version { get; set; }
}

public class ServerCapabilities
{
    public TextDocumentSyncOptions? TextDocumentSync { get; set; }
    public CompletionOptions? CompletionProvider { get; set; }
    public bool? HoverProvider { get; set; }
    public bool? DefinitionProvider { get; set; }
    public SemanticTokensOptions? SemanticTokensProvider { get; set; }
}

public class TextDocumentSyncOptions
{
    public bool OpenClose { get; set; }
    public int Change { get; set; } // 0=None, 1=Full, 2=Incremental
    public SaveOptions? Save { get; set; }
}

public class SaveOptions
{
    public bool IncludeText { get; set; }
}

public class CompletionOptions
{
    public List<string>? TriggerCharacters { get; set; }
    public bool? ResolveProvider { get; set; }
}

public class SemanticTokensOptions
{
    public SemanticTokensLegend Legend { get; set; } = new();
    public object? Full { get; set; }
    public object? Range { get; set; }
}

public class SemanticTokensLegend
{
    public List<string> TokenTypes { get; set; } = new();
    public List<string> TokenModifiers { get; set; } = new();
}

// === Document Sync ===

public class DidOpenTextDocumentParams
{
    public TextDocumentItem TextDocument { get; set; } = new();
}

public class DidChangeTextDocumentParams
{
    public VersionedTextDocumentIdentifier TextDocument { get; set; } = new();
    public List<TextDocumentContentChangeEvent> ContentChanges { get; set; } = new();
}

public class TextDocumentContentChangeEvent
{
    public Range? Range { get; set; }
    public string Text { get; set; } = "";
}

public class DidCloseTextDocumentParams
{
    public TextDocumentIdentifier TextDocument { get; set; } = new();
}

public class DidSaveTextDocumentParams
{
    public TextDocumentIdentifier TextDocument { get; set; } = new();
    public string? Text { get; set; }
}

// === Diagnostics ===

public class PublishDiagnosticsParams
{
    public string Uri { get; set; } = "";
    public List<Diagnostic> Diagnostics { get; set; } = new();
}

public class Diagnostic
{
    public Range Range { get; set; } = new();
    public int? Severity { get; set; }
    public string? Source { get; set; }
    public string Message { get; set; } = "";
}

public static class DiagnosticSeverities
{
    public const int Error = 1;
    public const int Warning = 2;
    public const int Information = 3;
    public const int Hint = 4;
}

// === Completion ===

public class CompletionParams
{
    public TextDocumentIdentifier TextDocument { get; set; } = new();
    public Position Position { get; set; } = new();
}

public class CompletionList
{
    public bool IsIncomplete { get; set; }
    public List<CompletionItem> Items { get; set; } = new();
}

public class CompletionItem
{
    public string Label { get; set; } = "";
    public int? Kind { get; set; }
    public string? Detail { get; set; }
    public MarkupContent? Documentation { get; set; }
    public string? SortText { get; set; }
}

public static class CompletionItemKinds
{
    public const int Text = 1;
    public const int Function = 3;
    public const int Variable = 6;
    public const int Class = 7;
    public const int Interface = 8;
    public const int Module = 9;
    public const int Keyword = 14;
    public const int Snippet = 15;
    public const int Struct = 22;
}

// === Hover ===

public class HoverParams
{
    public TextDocumentIdentifier TextDocument { get; set; } = new();
    public Position Position { get; set; } = new();
}

public class Hover
{
    public MarkupContent Contents { get; set; } = new();
}

// === Definition ===

public class DefinitionParams
{
    public TextDocumentIdentifier TextDocument { get; set; } = new();
    public Position Position { get; set; } = new();
}

// Result: Location[]

// === Semantic Tokens ===

public class SemanticTokensParams
{
    public TextDocumentIdentifier TextDocument { get; set; } = new();
}

public class SemanticTokens
{
    public List<int> Data { get; set; } = new();
}
