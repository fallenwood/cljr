using System.Reflection;
using System.Runtime.Loader;

namespace Cljr.Commands;

/// <summary>
/// Loads assemblies from .NET shared framework directories so ClojureCLR
/// can find types like System.Text.Json.JsonDocumentOptions.
/// ClojureCLR resolves types by searching loaded assemblies, so assemblies
/// must be loaded before (:import ...) is evaluated.
/// </summary>
public static class FrameworkAssemblyResolver
{
    private static Dictionary<string, string>? _assemblyIndex;
    private static readonly object _lock = new();
    private static bool _registered;

    /// <summary>
    /// Sets up assembly resolution for the base .NET runtime and any
    /// additional shared frameworks (e.g., Microsoft.AspNetCore.App).
    /// Preloads the base runtime assemblies and registers a lazy
    /// AssemblyResolve handler for additional frameworks.
    /// </summary>
    public static void Register(IEnumerable<string>? additionalFrameworks = null)
    {
        lock (_lock)
        {
            if (_registered) return;
            _registered = true;

            _assemblyIndex = BuildAssemblyIndex(additionalFrameworks);

            // Preload base runtime assemblies — ClojureCLR searches loaded assemblies
            // directly, so AssemblyResolve alone isn't sufficient.
            PreloadBaseRuntime();

            // Preload declared framework assemblies
            if (additionalFrameworks != null)
            {
                var sharedDir = FindSharedFrameworkRoot();
                if (sharedDir != null)
                {
                    foreach (var fw in additionalFrameworks)
                        PreloadFramework(sharedDir, fw);
                }
            }

            // Also register AssemblyResolve as a fallback for transitive dependencies
            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
        }
    }

    private static Assembly? OnAssemblyResolve(object? sender, ResolveEventArgs args)
    {
        if (_assemblyIndex == null) return null;

        var name = new AssemblyName(args.Name).Name;
        if (name == null) return null;

        if (_assemblyIndex.TryGetValue(name, out var dllPath))
        {
            try
            {
                return Assembly.LoadFrom(dllPath);
            }
            catch
            {
                // Fall through
            }
        }

        return null;
    }

    private static void PreloadBaseRuntime()
    {
        var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location);
        if (runtimeDir == null) return;

        foreach (var dll in Directory.GetFiles(runtimeDir, "*.dll"))
        {
            try
            {
                AssemblyLoadContext.Default.LoadFromAssemblyPath(dll);
            }
            catch
            {
                // Skip native or incompatible assemblies
            }
        }
    }

    private static void PreloadFramework(string sharedDir, string frameworkName)
    {
        var fwDir = Path.Combine(sharedDir, frameworkName);
        if (!Directory.Exists(fwDir)) return;

        var versions = Directory.GetDirectories(fwDir)
            .OrderByDescending(d => Path.GetFileName(d))
            .ToArray();
        if (versions.Length == 0) return;

        foreach (var dll in Directory.GetFiles(versions[0], "*.dll"))
        {
            try
            {
                AssemblyLoadContext.Default.LoadFromAssemblyPath(dll);
            }
            catch
            {
                // Skip
            }
        }
    }

    private static Dictionary<string, string> BuildAssemblyIndex(
        IEnumerable<string>? additionalFrameworks)
    {
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var sharedDir = FindSharedFrameworkRoot();
        if (sharedDir == null) return index;

        IndexFramework(sharedDir, "Microsoft.NETCore.App", index);

        if (additionalFrameworks != null)
        {
            foreach (var fw in additionalFrameworks)
            {
                if (!fw.Equals("Microsoft.NETCore.App", StringComparison.OrdinalIgnoreCase))
                    IndexFramework(sharedDir, fw, index);
            }
        }

        return index;
    }

    private static void IndexFramework(string sharedDir, string frameworkName,
        Dictionary<string, string> index)
    {
        var fwDir = Path.Combine(sharedDir, frameworkName);
        if (!Directory.Exists(fwDir)) return;

        var versions = Directory.GetDirectories(fwDir)
            .OrderByDescending(d => Path.GetFileName(d))
            .ToArray();
        if (versions.Length == 0) return;

        foreach (var dll in Directory.GetFiles(versions[0], "*.dll"))
        {
            var name = Path.GetFileNameWithoutExtension(dll);
            index.TryAdd(name, dll);
        }
    }

    private static string? FindSharedFrameworkRoot()
    {
        var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (dotnetRoot != null)
        {
            var candidate = Path.Combine(dotnetRoot, "shared");
            if (Directory.Exists(candidate)) return candidate;
        }

        var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location);
        if (runtimeDir != null)
        {
            // runtime dir is typically .../shared/Microsoft.NETCore.App/x.y.z/
            var candidate = Path.GetFullPath(Path.Combine(runtimeDir, "..", ".."));
            if (Directory.Exists(candidate) && Path.GetFileName(candidate) == "shared")
                return candidate;

            candidate = Path.GetFullPath(Path.Combine(runtimeDir, "..", "..", ".."));
            var sharedCandidate = Path.Combine(candidate, "shared");
            if (Directory.Exists(sharedCandidate))
                return sharedCandidate;
        }

        return null;
    }
}
