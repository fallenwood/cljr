namespace Cljr.ProjectModel;

/// <summary>
/// Represents a parsed .cljproj project file.
/// </summary>
public class CljProject
{
    /// <summary>Directory containing the .cljproj file (project root).</summary>
    public string ProjectDirectory { get; set; } = "";

    /// <summary>Full path to the .cljproj file.</summary>
    public string ProjectFilePath { get; set; } = "";

    // -- PropertyGroup --

    /// <summary>Output assembly name (without extension). Defaults to directory name.</summary>
    public string AssemblyName { get; set; } = "";

    /// <summary>
    /// Entry point in the form "namespace/-main" or just "namespace".
    /// When only a namespace is given, -main is assumed.
    /// </summary>
    public string? EntryPoint { get; set; }

    /// <summary>Output directory for build artifacts, relative to project root.</summary>
    public string OutputPath { get; set; } = "bin";

    /// <summary>
    /// Target framework(s) for the project (e.g., "net10.0" or "net9.0;net10.0").
    /// Defaults to "net10.0". Multiple targets are semicolon-separated.
    /// </summary>
    public string TargetFrameworks { get; set; } = "net10.0";

    /// <summary>
    /// ClojureCLR NuGet package version. Defaults to "1.12.2".
    /// Set via &lt;ClojureVersion&gt; in PropertyGroup.
    /// </summary>
    public string ClojureVersion { get; set; } = "1.12.2";

    // -- Source files --

    /// <summary>Resolved list of source file paths (absolute) for this project only.</summary>
    public List<string> SourceFiles { get; set; } = [];

    // -- Dependencies --

    /// <summary>NuGet package references (name → version).</summary>
    public List<PackageRef> PackageReferences { get; set; } = [];

    /// <summary>Direct assembly file references (absolute paths).</summary>
    public List<string> AssemblyReferences { get; set; } = [];

    /// <summary>Framework references (e.g., Microsoft.AspNetCore.App).</summary>
    public List<string> FrameworkReferences { get; set; } = [];

    /// <summary>Resolved project references (recursively parsed).</summary>
    public List<CljProject> ProjectReferences { get; set; } = [];

    /// <summary>
    /// References to .NET projects (.csproj, .fsproj) — absolute paths.
    /// These are opaque to cljr and handled by MSBuild during build.
    /// </summary>
    public List<string> DotNetProjectReferences { get; set; } = [];

    /// <summary>
    /// Resolves the entry namespace and function from the EntryPoint property.
    /// </summary>
    public (string Namespace, string Function) GetEntryPoint()
    {
        if (string.IsNullOrEmpty(EntryPoint))
        {
            if (SourceFiles.Count > 0)
            {
                var name = Path.GetFileNameWithoutExtension(SourceFiles[0]);
                return (name.Replace('_', '-'), "-main");
            }
            return ("user", "-main");
        }

        if (EntryPoint.Contains('/'))
        {
            var parts = EntryPoint.Split('/', 2);
            return (parts[0], parts[1]);
        }

        return (EntryPoint, "-main");
    }

    /// <summary>
    /// Returns all source files in dependency order: referenced projects first (depth-first),
    /// then this project's own sources. Deduplicates by absolute path.
    /// </summary>
    public List<string> GetAllSourceFiles()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        CollectSourceFiles(this, result, seen);
        return result;
    }

    /// <summary>
    /// Returns all package references from this project and all referenced projects (deduplicated).
    /// </summary>
    public List<PackageRef> GetAllPackageReferences()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<PackageRef>();
        CollectPackageRefs(this, result, seen);
        return result;
    }

    /// <summary>
    /// Returns all assembly references from this project and all referenced projects (deduplicated).
    /// </summary>
    public List<string> GetAllAssemblyReferences()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        CollectAssemblyRefs(this, result, seen);
        return result;
    }

    /// <summary>
    /// Returns all framework references from this project and all referenced projects (deduplicated).
    /// </summary>
    public List<string> GetAllFrameworkReferences()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        CollectFrameworkRefs(this, result, seen);
        return result;
    }

    /// <summary>
    /// Returns all .NET project references (.csproj/.fsproj) from this project and
    /// all referenced cljproj projects (deduplicated).
    /// </summary>
    public List<string> GetAllDotNetProjectReferences()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        CollectDotNetProjectRefs(this, result, seen);
        return result;
    }

    private static void CollectSourceFiles(CljProject project, List<string> result, HashSet<string> seen)
    {
        // Depth-first: referenced projects first
        foreach (var dep in project.ProjectReferences)
            CollectSourceFiles(dep, result, seen);

        foreach (var src in project.SourceFiles)
        {
            if (seen.Add(src))
                result.Add(src);
        }
    }

    private static void CollectPackageRefs(CljProject project, List<PackageRef> result, HashSet<string> seen)
    {
        foreach (var dep in project.ProjectReferences)
            CollectPackageRefs(dep, result, seen);

        foreach (var pkg in project.PackageReferences)
        {
            if (seen.Add(pkg.Name))
                result.Add(pkg);
        }
    }

    private static void CollectAssemblyRefs(CljProject project, List<string> result, HashSet<string> seen)
    {
        foreach (var dep in project.ProjectReferences)
            CollectAssemblyRefs(dep, result, seen);

        foreach (var asm in project.AssemblyReferences)
        {
            if (seen.Add(asm))
                result.Add(asm);
        }
    }

    private static void CollectFrameworkRefs(CljProject project, List<string> result, HashSet<string> seen)
    {
        foreach (var dep in project.ProjectReferences)
            CollectFrameworkRefs(dep, result, seen);

        foreach (var fw in project.FrameworkReferences)
        {
            if (seen.Add(fw))
                result.Add(fw);
        }
    }

    private static void CollectDotNetProjectRefs(CljProject project, List<string> result, HashSet<string> seen)
    {
        foreach (var dep in project.ProjectReferences)
            CollectDotNetProjectRefs(dep, result, seen);

        foreach (var pr in project.DotNetProjectReferences)
        {
            if (seen.Add(pr))
                result.Add(pr);
        }
    }
}

public record PackageRef(string Name, string Version);
