using System.Xml.Linq;
using Microsoft.Extensions.FileSystemGlobbing;
using Microsoft.Extensions.FileSystemGlobbing.Abstractions;

namespace Cljr.ProjectModel;

/// <summary>
/// Parses .cljproj XML files into <see cref="CljProject"/> instances.
/// </summary>
public static class ProjectParser
{
    /// <summary>
    /// Locate a .cljproj file. If <paramref name="path"/> is a directory,
    /// searches for a single .cljproj file in that directory.
    /// If it is a file, uses it directly.
    /// </summary>
    public static string ResolvePath(string? path)
    {
        path ??= Directory.GetCurrentDirectory();

        if (File.Exists(path) && path.EndsWith(".cljproj", StringComparison.OrdinalIgnoreCase))
            return Path.GetFullPath(path);

        if (Directory.Exists(path))
        {
            var files = Directory.GetFiles(path, "*.cljproj");
            if (files.Length == 1)
                return Path.GetFullPath(files[0]);
            if (files.Length == 0)
                throw new FileNotFoundException($"No .cljproj file found in '{path}'.");
            throw new InvalidOperationException(
                $"Multiple .cljproj files found in '{path}'. Specify one explicitly.");
        }

        throw new FileNotFoundException($"Path not found: '{path}'.");
    }

    /// <summary>
    /// Parse a .cljproj file into a <see cref="CljProject"/>.
    /// Recursively resolves ProjectReference dependencies with cycle detection.
    /// </summary>
    public static CljProject Parse(string projectFilePath)
    {
        var parsing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return ParseInternal(projectFilePath, parsing);
    }

    private static CljProject ParseInternal(string projectFilePath, HashSet<string> parsing)
    {
        projectFilePath = Path.GetFullPath(projectFilePath);
        var projectDir = Path.GetDirectoryName(projectFilePath)!;

        if (!parsing.Add(projectFilePath))
            throw new InvalidOperationException(
                $"Circular project reference detected: '{projectFilePath}'.");

        var doc = XDocument.Load(projectFilePath);
        var root = doc.Root ?? throw new InvalidOperationException($"Empty .cljproj file: '{projectFilePath}'.");

        var project = new CljProject
        {
            ProjectFilePath = projectFilePath,
            ProjectDirectory = projectDir,
            AssemblyName = Path.GetFileNameWithoutExtension(projectFilePath)
        };

        foreach (var pg in root.Elements("PropertyGroup"))
        {
            ReadPropertyGroup(pg, project);
        }

        foreach (var ig in root.Elements("ItemGroup"))
        {
            ReadItemGroup(ig, project, projectDir, parsing);
        }

        // If no sources specified, default to all .cljr files under project dir
        if (project.SourceFiles.Count == 0)
        {
            var defaultFiles = Directory.GetFiles(projectDir, "*.cljr", SearchOption.AllDirectories);
            project.SourceFiles.AddRange(defaultFiles.Select(Path.GetFullPath).Order());
        }

        parsing.Remove(projectFilePath);
        return project;
    }

    private static void ReadPropertyGroup(XElement pg, CljProject project)
    {
        var assemblyName = pg.Element("AssemblyName")?.Value;
        if (!string.IsNullOrWhiteSpace(assemblyName))
            project.AssemblyName = assemblyName;

        var entryPoint = pg.Element("EntryPoint")?.Value;
        if (!string.IsNullOrWhiteSpace(entryPoint))
            project.EntryPoint = entryPoint;

        var outputPath = pg.Element("OutputPath")?.Value;
        if (!string.IsNullOrWhiteSpace(outputPath))
            project.OutputPath = outputPath;

        // TargetFrameworks (multi) takes precedence over TargetFramework (single)
        var targetFrameworks = pg.Element("TargetFrameworks")?.Value;
        if (!string.IsNullOrWhiteSpace(targetFrameworks))
            project.TargetFrameworks = targetFrameworks;
        else
        {
            var targetFramework = pg.Element("TargetFramework")?.Value;
            if (!string.IsNullOrWhiteSpace(targetFramework))
                project.TargetFrameworks = targetFramework;
        }

        var clojureVersion = pg.Element("ClojureVersion")?.Value;
        if (!string.IsNullOrWhiteSpace(clojureVersion))
            project.ClojureVersion = clojureVersion;
    }

    private static void ReadItemGroup(XElement ig, CljProject project, string projectDir,
        HashSet<string> parsing)
    {
        foreach (var el in ig.Elements())
        {
            switch (el.Name.LocalName)
            {
                case "Source":
                    AddSources(el, project, projectDir);
                    break;
                case "PackageReference":
                    AddPackageReference(el, project);
                    break;
                case "AssemblyReference":
                    AddAssemblyReference(el, project, projectDir);
                    break;
                case "FrameworkReference":
                    AddFrameworkReference(el, project);
                    break;
                case "ProjectReference":
                    AddProjectReference(el, project, projectDir, parsing);
                    break;
            }
        }
    }

    private static void AddSources(XElement el, CljProject project, string projectDir)
    {
        var include = el.Attribute("Include")?.Value;
        if (string.IsNullOrWhiteSpace(include)) return;

        // Support glob patterns
        if (include.Contains('*') || include.Contains('?'))
        {
            var matcher = new Matcher();
            matcher.AddInclude(include);

            var exclude = el.Attribute("Exclude")?.Value;
            if (!string.IsNullOrWhiteSpace(exclude))
                matcher.AddExclude(exclude);

            var result = matcher.Execute(new DirectoryInfoWrapper(new DirectoryInfo(projectDir)));
            foreach (var file in result.Files)
            {
                project.SourceFiles.Add(Path.GetFullPath(Path.Combine(projectDir, file.Path)));
            }
        }
        else
        {
            var fullPath = Path.GetFullPath(Path.Combine(projectDir, include));
            if (File.Exists(fullPath))
                project.SourceFiles.Add(fullPath);
        }
    }

    private static void AddPackageReference(XElement el, CljProject project)
    {
        var name = el.Attribute("Include")?.Value;
        var version = el.Attribute("Version")?.Value ?? "*";
        if (!string.IsNullOrWhiteSpace(name))
            project.PackageReferences.Add(new PackageRef(name, version));
    }

    private static void AddAssemblyReference(XElement el, CljProject project, string projectDir)
    {
        var include = el.Attribute("Include")?.Value;
        if (string.IsNullOrWhiteSpace(include)) return;
        var fullPath = Path.GetFullPath(Path.Combine(projectDir, include));
        project.AssemblyReferences.Add(fullPath);
    }

    private static void AddFrameworkReference(XElement el, CljProject project)
    {
        var include = el.Attribute("Include")?.Value;
        if (!string.IsNullOrWhiteSpace(include))
            project.FrameworkReferences.Add(include);
    }

    private static void AddProjectReference(XElement el, CljProject project, string projectDir,
        HashSet<string> parsing)
    {
        var include = el.Attribute("Include")?.Value;
        if (string.IsNullOrWhiteSpace(include)) return;

        var refPath = Path.GetFullPath(Path.Combine(projectDir, include));

        // .csproj / .fsproj → store as opaque .NET project reference
        if (File.Exists(refPath) && (
            refPath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
            refPath.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase)))
        {
            project.DotNetProjectReferences.Add(refPath);
            return;
        }

        // .cljproj → parse recursively
        string resolvedFile;
        if (File.Exists(refPath) && refPath.EndsWith(".cljproj", StringComparison.OrdinalIgnoreCase))
        {
            resolvedFile = refPath;
        }
        else if (Directory.Exists(refPath))
        {
            var files = Directory.GetFiles(refPath, "*.cljproj");
            if (files.Length == 1)
                resolvedFile = Path.GetFullPath(files[0]);
            else if (files.Length == 0)
                throw new FileNotFoundException(
                    $"No .cljproj file found in referenced path '{refPath}'.");
            else
                throw new InvalidOperationException(
                    $"Multiple .cljproj files in referenced path '{refPath}'. Specify the file explicitly.");
        }
        else
        {
            throw new FileNotFoundException(
                $"Project reference not found: '{refPath}' (from '{project.ProjectFilePath}').");
        }

        var referenced = ParseInternal(resolvedFile, parsing);
        project.ProjectReferences.Add(referenced);
    }
}
