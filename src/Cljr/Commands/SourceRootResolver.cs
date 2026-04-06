using Cljr.ProjectModel;

namespace Cljr.Commands;

/// <summary>
/// Shared utilities for resolving Clojure source roots and setting up load paths.
/// </summary>
public static class SourceRootResolver
{
    /// <summary>
    /// For each source file (including transitive project references), detect
    /// its namespace declaration and infer the source root directory.
    /// </summary>
    public static List<string> InferSourceRoots(CljProject project)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Use GetAllSourceFiles to include transitive dependency sources
        foreach (var sourceFile in project.GetAllSourceFiles())
        {
            if (!File.Exists(sourceFile)) continue;
            var ns = DetectNamespace(sourceFile);
            if (ns == null) continue;

            var expectedRelative = ns.Replace('.', Path.DirectorySeparatorChar)
                                     .Replace('-', '_') + ".cljr";
            var fullPath = Path.GetFullPath(sourceFile);

            if (fullPath.EndsWith(expectedRelative, StringComparison.OrdinalIgnoreCase))
            {
                var root = fullPath[..^expectedRelative.Length].TrimEnd(Path.DirectorySeparatorChar);
                if (Directory.Exists(root))
                    roots.Add(root);
            }
        }

        // Include project directory and all referenced project directories
        roots.Add(project.ProjectDirectory);
        CollectProjectDirs(project, roots);

        return roots.ToList();
    }

    private static void CollectProjectDirs(CljProject project, HashSet<string> roots)
    {
        foreach (var dep in project.ProjectReferences)
        {
            roots.Add(dep.ProjectDirectory);
            CollectProjectDirs(dep, roots);
        }
    }

    /// <summary>
    /// Sets CLOJURE_LOAD_PATH to include the given source roots,
    /// preserving any existing load path value.
    /// </summary>
    public static void SetupLoadPath(List<string> sourceRoots)
    {
        var loadPath = string.Join(Path.PathSeparator, sourceRoots);
        var existingPath = Environment.GetEnvironmentVariable("CLOJURE_LOAD_PATH");
        if (!string.IsNullOrEmpty(existingPath))
            loadPath = loadPath + Path.PathSeparator + existingPath;

        Environment.SetEnvironmentVariable("CLOJURE_LOAD_PATH", loadPath);
    }

    /// <summary>
    /// Scans a source file for the (ns ...) form and returns the namespace name.
    /// </summary>
    public static string? DetectNamespace(string filePath)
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
