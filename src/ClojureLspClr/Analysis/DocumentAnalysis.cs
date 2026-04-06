namespace ClojureLspClr.Analysis;

public enum ClojureSymbolKind
{
    Namespace,
    Function,
    Variable,
    Macro,
    Protocol,
    Type,
    Record,
    MultiMethod
}

public enum ClojureDiagnosticSeverity
{
    Error = 1,
    Warning = 2,
    Information = 3,
    Hint = 4
}

public record SymbolInfo(
    string Name,
    string? Namespace,
    ClojureSymbolKind Kind,
    int Line,
    int Column,
    string? Docstring,
    string? Arglists);

public record DiagnosticInfo(
    string Message,
    int Line,
    int Column,
    ClojureDiagnosticSeverity Severity);

public record NamespaceRequire(
    string Namespace,
    string? Alias,
    IReadOnlyList<string> Refers);

public record DocumentAnalysis(
    string Uri,
    IReadOnlyList<SymbolInfo> Symbols,
    IReadOnlyList<DiagnosticInfo> Diagnostics,
    string? Namespace,
    IReadOnlyList<NamespaceRequire> Requires);

public record CoreSymbolInfo(
    string Name,
    string? Docstring,
    string? Arglists,
    bool IsMacro);
