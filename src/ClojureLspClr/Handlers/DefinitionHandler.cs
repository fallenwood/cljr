using ClojureLspClr.Analysis;
using ClojureLspClr.Lsp;
using ClojureLspClr.Services;
using Range = ClojureLspClr.Lsp.Range;

namespace ClojureLspClr.Handlers;

public class DefinitionHandler
{
    private readonly AnalysisService _analysis;
    private readonly DocumentStore _store;
    private readonly InteropResolver _interop;
    private readonly DecompilationService _decompiler;

    public DefinitionHandler(AnalysisService analysis, DocumentStore store,
        InteropResolver interop, DecompilationService decompiler)
    {
        _analysis = analysis;
        _store = store;
        _interop = interop;
        _decompiler = decompiler;
    }

    public Location[]? Handle(DefinitionParams request)
    {
        var uri = request.TextDocument.Uri;
        var text = _store.GetText(uri);
        if (text == null) return null;

        var symbol = ClojureParser.GetSymbolAtPosition(
            text, request.Position.Line, request.Position.Character);
        if (symbol == null) return null;

        var analysis = _analysis.GetAnalysis(uri);

        // Check local Clojure symbols first
        if (analysis != null)
        {
            var bareSymbol = symbol.Contains('/') ? symbol.Split('/').Last() : symbol;
            var target = analysis.Symbols.FirstOrDefault(
                s => s.Name == symbol || s.Name == bareSymbol);

            if (target != null)
            {
                return [MakeLocation(uri, target)];
            }
        }

        // Try cross-file resolution via namespace constraints
        if (analysis != null)
        {
            var crossFileResult = ResolveCrossFile(symbol, analysis);
            if (crossFileResult != null)
                return crossFileResult;
        }

        // Try .NET interop — decompile and jump to source
        var interopInfo = _interop.Resolve(symbol);
        if (interopInfo?.Type != null)
        {
            var decompiled = _decompiler.DecompileType(interopInfo.Type);
            if (decompiled != null)
            {
                int line = 0;
                if (interopInfo.MemberName != null && interopInfo.MemberName != ".ctor")
                    line = DecompilationService.FindMemberLine(decompiled.Source, interopInfo.MemberName);

                var fileUri = new Uri(decompiled.FilePath).AbsoluteUri;
                return [MakeLocation(fileUri, line)];
            }
        }

        return null;
    }

    private Location[]? ResolveCrossFile(string symbol, DocumentAnalysis currentAnalysis)
    {
        if (symbol.Contains('/'))
        {
            // Namespace-qualified symbol: alias/name or full.ns/name
            var parts = symbol.Split('/', 2);
            var nsOrAlias = parts[0];
            var name = parts[1];

            // Resolve alias to actual namespace
            var targetNs = ResolveNamespace(nsOrAlias, currentAnalysis);
            if (targetNs != null)
            {
                var targetAnalysis = _analysis.EnsureNamespaceAnalyzed(targetNs);
                if (targetAnalysis != null)
                {
                    var target = targetAnalysis.Symbols.FirstOrDefault(s => s.Name == name);
                    if (target != null)
                        return [MakeLocation(targetAnalysis.Uri, target)];
                }
            }
        }
        else
        {
            // Bare symbol — check if it's referred from another namespace
            foreach (var req in currentAnalysis.Requires)
            {
                bool isReferred = req.Refers.Contains(symbol) || req.Refers.Contains("*");
                if (!isReferred) continue;

                var targetAnalysis = _analysis.EnsureNamespaceAnalyzed(req.Namespace);
                if (targetAnalysis == null) continue;

                var target = targetAnalysis.Symbols.FirstOrDefault(s => s.Name == symbol);
                if (target != null)
                    return [MakeLocation(targetAnalysis.Uri, target)];
            }

            // Also check all workspace documents by fully-qualified namespace match
            foreach (var other in _analysis.GetAllAnalyses())
            {
                if (other.Uri == currentAnalysis.Uri) continue;
                var target = other.Symbols.FirstOrDefault(s => s.Name == symbol);
                if (target != null)
                    return [MakeLocation(other.Uri, target)];
            }
        }

        return null;
    }

    private static string? ResolveNamespace(string nsOrAlias, DocumentAnalysis analysis)
    {
        // Check aliases from require clauses
        foreach (var req in analysis.Requires)
        {
            if (req.Alias == nsOrAlias)
                return req.Namespace;
        }

        // Check if it's a fully qualified namespace name
        foreach (var req in analysis.Requires)
        {
            if (req.Namespace == nsOrAlias)
                return req.Namespace;
        }

        // Return as-is; it might be a full namespace name not in the requires
        return nsOrAlias;
    }

    private static Location MakeLocation(string uri, SymbolInfo target) => new()
    {
        Uri = uri,
        Range = new Range
        {
            Start = new Position { Line = target.Line, Character = target.Column },
            End = new Position { Line = target.Line, Character = target.Column + target.Name.Length }
        }
    };

    private static Location MakeLocation(string uri, int line) => new()
    {
        Uri = uri,
        Range = new Range
        {
            Start = new Position { Line = line, Character = 0 },
            End = new Position { Line = line, Character = 0 }
        }
    };
}
