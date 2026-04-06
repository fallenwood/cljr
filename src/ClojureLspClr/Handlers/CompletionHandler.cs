using ClojureLspClr.Analysis;
using ClojureLspClr.Lsp;
using ClojureLspClr.Services;

namespace ClojureLspClr.Handlers;

public class CompletionHandler
{
    private readonly AnalysisService _analysis;
    private readonly DocumentStore _store;
    private List<CompletionItem>? _coreCompletions;
    private List<CompletionItem>? _specialFormCompletions;

    public CompletionHandler(AnalysisService analysis, DocumentStore store)
    {
        _analysis = analysis;
        _store = store;
    }

    public CompletionList Handle(CompletionParams request)
    {
        var uri = request.TextDocument.Uri;
        var items = new List<CompletionItem>();

        var text = _store.GetText(uri);
        string? prefix = null;
        if (text != null)
        {
            prefix = GetPrefix(text, request.Position.Line, request.Position.Character);
        }

        items.AddRange(GetCoreCompletions());
        items.AddRange(GetSpecialFormCompletions());

        var analysis = _analysis.GetAnalysis(uri);
        if (analysis != null)
        {
            foreach (var sym in analysis.Symbols)
            {
                items.Add(new CompletionItem
                {
                    Label = sym.Name,
                    Kind = sym.Kind switch
                    {
                        ClojureSymbolKind.Function => CompletionItemKinds.Function,
                        ClojureSymbolKind.Macro => CompletionItemKinds.Snippet,
                        ClojureSymbolKind.Variable => CompletionItemKinds.Variable,
                        ClojureSymbolKind.Namespace => CompletionItemKinds.Module,
                        ClojureSymbolKind.Protocol => CompletionItemKinds.Interface,
                        ClojureSymbolKind.Type => CompletionItemKinds.Class,
                        ClojureSymbolKind.Record => CompletionItemKinds.Struct,
                        _ => CompletionItemKinds.Text
                    },
                    Detail = FormatDetail(sym),
                    Documentation = sym.Docstring != null
                        ? new MarkupContent { Kind = "markdown", Value = sym.Docstring }
                        : null,
                    SortText = "0_" + sym.Name
                });
            }
        }

        if (prefix != null && prefix.StartsWith(':'))
        {
            items.AddRange(GetKeywordCompletions());
        }

        return new CompletionList { IsIncomplete = false, Items = items };
    }

    private List<CompletionItem> GetCoreCompletions()
    {
        if (_coreCompletions != null) return _coreCompletions;

        _coreCompletions = new List<CompletionItem>();
        foreach (var sym in _analysis.GetCoreSymbols())
        {
            _coreCompletions.Add(new CompletionItem
            {
                Label = sym.Name,
                Kind = sym.IsMacro ? CompletionItemKinds.Snippet : CompletionItemKinds.Function,
                Detail = sym.Arglists,
                Documentation = sym.Docstring != null
                    ? new MarkupContent { Kind = "markdown", Value = TruncateDoc(sym.Docstring) }
                    : null,
                SortText = "1_" + sym.Name
            });
        }

        return _coreCompletions;
    }

    private List<CompletionItem> GetSpecialFormCompletions()
    {
        if (_specialFormCompletions != null) return _specialFormCompletions;

        string[] specialForms =
        [
            "if", "do", "let", "fn", "def", "var", "quote", "recur",
            "throw", "try", "catch", "finally", "new", "set!",
            "loop", "when", "when-not", "when-let", "when-first",
            "cond", "case", "condp", "if-let", "if-not", "if-some",
            "and", "or", "not", "nil?", "some?",
            "for", "doseq", "dotimes", "while",
            "->", "->>", "as->", "some->", "some->>", "cond->", "cond->>",
            "ns", "require", "import", "use", "refer",
            "defn", "defn-", "defmacro", "defonce", "defmulti", "defmethod",
            "defprotocol", "defrecord", "deftype", "reify", "extend-type", "extend-protocol"
        ];

        _specialFormCompletions = specialForms.Select(name => new CompletionItem
        {
            Label = name,
            Kind = CompletionItemKinds.Keyword,
            SortText = "2_" + name
        }).ToList();

        return _specialFormCompletions;
    }

    private static List<CompletionItem> GetKeywordCompletions()
    {
        string[] keywords =
        [
            ":require", ":import", ":as", ":refer", ":refer-clojure",
            ":exclude", ":only", ":rename", ":keys", ":strs", ":syms",
            ":or", ":as", ":pre", ":post", ":gen-class",
            ":dynamic", ":private", ":const", ":tag", ":doc"
        ];

        return keywords.Select(kw => new CompletionItem
        {
            Label = kw,
            Kind = CompletionItemKinds.Keyword,
            SortText = "3_" + kw
        }).ToList();
    }

    private static string? GetPrefix(string text, int line, int character)
    {
        var lines = text.Split('\n');
        if (line < 0 || line >= lines.Length) return null;

        var lineText = lines[line].TrimEnd('\r');
        if (character < 0 || character > lineText.Length) return null;

        int start = character;
        while (start > 0 && IsSymbolChar(lineText[start - 1]))
            start--;

        return start < character ? lineText[start..character] : null;
    }

    private static bool IsSymbolChar(char c) =>
        char.IsLetterOrDigit(c) || c is '-' or '_' or '!' or '?' or '*' or '+' or '/'
            or '.' or '<' or '>' or '=' or ':' or '\'' or '&';

    private static string? FormatDetail(SymbolInfo sym)
    {
        var parts = new List<string>();
        if (sym.Kind != ClojureSymbolKind.Namespace)
            parts.Add(sym.Kind.ToString().ToLowerInvariant());
        if (sym.Arglists != null)
            parts.Add(sym.Arglists);
        return parts.Count > 0 ? string.Join(" ", parts) : null;
    }

    private static string TruncateDoc(string doc)
    {
        const int maxLen = 300;
        if (doc.Length <= maxLen) return doc;
        return doc[..maxLen] + "...";
    }
}
