using Cljr.ProjectModel;

namespace ClojureLspClr.Analysis;

/// <summary>
/// Scans .cljproj files to discover project source files for the LSP workspace.
/// Delegates to the shared <see cref="ProjectParser"/> for parsing, then infers
/// source roots from namespace declarations.
/// </summary>
public static class CljProjectScanner
{
    /// <summary>
    /// Discovers all source files defined in .cljproj files found under the workspace root.
    /// Returns source file paths and inferred source roots for namespace resolution.
    /// </summary>
    public static CljProjectScanResult ScanWorkspace(string workspaceRoot)
    {
        var cljprojFiles = Directory.GetFiles(workspaceRoot, "*.cljproj", SearchOption.AllDirectories);
        if (cljprojFiles.Length == 0)
            return CljProjectScanResult.Empty;

        var allSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sourceRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var cljproj in cljprojFiles)
        {
            try
            {
                var project = ProjectParser.Parse(Path.GetFullPath(cljproj));
                CollectFromProject(project, allSources, sourceRoots);
            }
            catch
            {
                // Skip malformed project files
            }
        }

        return new CljProjectScanResult(allSources.ToList(), sourceRoots.ToList());
    }

    private static void CollectFromProject(CljProject project, HashSet<string> allSources,
        HashSet<string> sourceRoots)
    {
        // Collect transitive sources (referenced projects first, then own)
        foreach (var src in project.GetAllSourceFiles())
        {
            if (allSources.Add(src))
                InferSourceRoot(src, sourceRoots);
        }

        // Always include project directories as fallback source roots
        sourceRoots.Add(project.ProjectDirectory);
        foreach (var dep in project.ProjectReferences)
            sourceRoots.Add(dep.ProjectDirectory);
    }

    private static void InferSourceRoot(string sourceFile, HashSet<string> sourceRoots)
    {
        var ns = DetectNamespace(sourceFile);
        if (ns == null) return;

        var expectedRelative = ns.Replace('.', Path.DirectorySeparatorChar)
                                 .Replace('-', '_') + ".cljr";
        if (sourceFile.EndsWith(expectedRelative, StringComparison.OrdinalIgnoreCase))
        {
            var inferredRoot = sourceFile[..^expectedRelative.Length].TrimEnd(Path.DirectorySeparatorChar);
            if (Directory.Exists(inferredRoot))
                sourceRoots.Add(inferredRoot);
        }
    }

    private static string? DetectNamespace(string filePath)
    {
        try
        {
            using var reader = new StreamReader(filePath);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                line = line.TrimStart();
                if (line.StartsWith("(ns "))
                {
                    var rest = line.Substring(4).TrimStart();
                    var endIdx = rest.IndexOfAny([' ', '\t', '\r', '\n', ')']);
                    return endIdx > 0 ? rest[..endIdx] : rest.TrimEnd(')');
                }
            }
        }
        catch
        {
            // Best effort
        }
        return null;
    }
}

public record CljProjectScanResult(
    IReadOnlyList<string> SourceFiles,
    IReadOnlyList<string> SourceRoots)
{
    public static readonly CljProjectScanResult Empty = new([], []);
    public bool HasProjects => SourceFiles.Count > 0;
}
