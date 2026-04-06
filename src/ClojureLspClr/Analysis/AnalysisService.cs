using System.Collections.Concurrent;

namespace ClojureLspClr.Analysis;

public class AnalysisService
{
    private readonly ClojureParser _parser;
    private readonly ConcurrentDictionary<string, DocumentAnalysis> _analyses = new();
    private readonly HashSet<string> _sourceRoots = new(StringComparer.OrdinalIgnoreCase);
    private List<CoreSymbolInfo>? _coreSymbols;
    private string? _workspaceRoot;

    public AnalysisService(ClojureParser parser)
    {
        _parser = parser;
    }

    public DocumentAnalysis Analyze(string uri, string text)
    {
        var analysis = _parser.Parse(text, uri);
        _analyses[uri] = analysis;
        return analysis;
    }

    public DocumentAnalysis? GetAnalysis(string uri)
    {
        _analyses.TryGetValue(uri, out var analysis);
        return analysis;
    }

    public void Remove(string uri) => _analyses.TryRemove(uri, out _);

    public List<CoreSymbolInfo> GetCoreSymbols()
    {
        _coreSymbols ??= _parser.GetCoreSymbols();
        return _coreSymbols;
    }

    public IEnumerable<DocumentAnalysis> GetAllAnalyses() => _analyses.Values;

    /// <summary>
    /// Find the first document whose declared namespace matches the given name.
    /// </summary>
    public DocumentAnalysis? GetAnalysisByNamespace(string namespaceName)
    {
        foreach (var analysis in _analyses.Values)
        {
            if (analysis.Namespace == namespaceName)
                return analysis;
        }
        return null;
    }

    /// <summary>
    /// Set the workspace root path and scan for .cljr files.
    /// </summary>
    public void SetWorkspaceRoot(string rootPath)
    {
        _workspaceRoot = rootPath;
    }

    /// <summary>
    /// Scan the workspace for source files. Prefers .cljproj-based discovery
    /// (with ProjectReference support) over raw filesystem scanning.
    /// </summary>
    public void ScanWorkspace()
    {
        if (_workspaceRoot == null) return;

        try
        {
            // Try cljproj-based discovery first
            var scanResult = CljProjectScanner.ScanWorkspace(_workspaceRoot);
            if (scanResult.HasProjects)
            {
                // Store inferred source roots for namespace resolution
                foreach (var root in scanResult.SourceRoots)
                    _sourceRoots.Add(root);

                foreach (var filePath in scanResult.SourceFiles)
                {
                    var uri = new Uri(filePath).AbsoluteUri;
                    if (_analyses.ContainsKey(uri)) continue;

                    try
                    {
                        var text = File.ReadAllText(filePath);
                        Analyze(uri, text);
                    }
                    catch
                    {
                        // Skip files that can't be read or parsed
                    }
                }
                return;
            }

            // Fallback: scan all .cljr files
            var files = Directory.GetFiles(_workspaceRoot, "*.cljr", SearchOption.AllDirectories);
            foreach (var filePath in files)
            {
                var uri = new Uri(filePath).AbsoluteUri;
                if (_analyses.ContainsKey(uri)) continue;

                try
                {
                    var text = File.ReadAllText(filePath);
                    Analyze(uri, text);
                }
                catch
                {
                    // Skip files that can't be read or parsed
                }
            }
        }
        catch
        {
            // Workspace scanning is best-effort
        }
    }

    /// <summary>
    /// Ensure that a required namespace is loaded. If it is not yet analyzed,
    /// attempt to find and analyze the corresponding file from source roots
    /// (inferred from .cljproj) or the workspace.
    /// </summary>
    public DocumentAnalysis? EnsureNamespaceAnalyzed(string namespaceName)
    {
        var existing = GetAnalysisByNamespace(namespaceName);
        if (existing != null) return existing;

        // Convert namespace to relative file path
        var relativePath = namespaceName.Replace('.', Path.DirectorySeparatorChar).Replace('-', '_') + ".cljr";

        // Search in cljproj-inferred source roots first
        foreach (var root in _sourceRoots)
        {
            var candidate = Path.Combine(root, relativePath);
            if (File.Exists(candidate))
            {
                try
                {
                    var text = File.ReadAllText(candidate);
                    var uri = new Uri(candidate).AbsoluteUri;
                    return Analyze(uri, text);
                }
                catch
                {
                    // Skip
                }
            }
        }

        if (_workspaceRoot == null) return null;

        // Try direct path under workspace root
        var fullPath = Path.Combine(_workspaceRoot, relativePath);
        if (File.Exists(fullPath))
        {
            try
            {
                var text = File.ReadAllText(fullPath);
                var uri = new Uri(fullPath).AbsoluteUri;
                return Analyze(uri, text);
            }
            catch
            {
                return null;
            }
        }

        // Try searching subdirectories by filename
        try
        {
            var fileName = Path.GetFileName(relativePath);
            var files = Directory.GetFiles(_workspaceRoot, fileName, SearchOption.AllDirectories);
            foreach (var filePath in files)
            {
                try
                {
                    var text = File.ReadAllText(filePath);
                    var uri = new Uri(filePath).AbsoluteUri;
                    var analysis = Analyze(uri, text);
                    if (analysis.Namespace == namespaceName)
                        return analysis;
                }
                catch
                {
                    // Skip
                }
            }
        }
        catch
        {
            // Best-effort
        }

        return null;
    }
}
