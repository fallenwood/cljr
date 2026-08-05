using System.Diagnostics;
using System.Text;
using Cljr.ProjectModel;

namespace Cljr.Commands;

/// <summary>
/// Builds a distributable .NET assembly by generating a wrapper project
/// that embeds Clojure source files and uses ClojureCLR to load them.
/// </summary>
public static class BuildCommand
{
    public static int Execute(CljProject project)
    {
        try
        {
            var outputDir = Path.GetFullPath(Path.Combine(project.ProjectDirectory, project.OutputPath));
            Directory.CreateDirectory(outputDir);

            var tempDir = Path.Combine(Path.GetTempPath(), "cljr-build-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tempDir);

            try
            {
                GenerateWrapperProject(project, tempDir);
                CopySourceFiles(project, tempDir);
                var exitCode = RunDotnetBuild(tempDir, outputDir);

                if (exitCode == 0)
                {
                    var dlls = Directory.GetFiles(outputDir, "*.dll");
                    Console.WriteLine($"Build succeeded. Output: {outputDir}");
                    Console.WriteLine($"  {dlls.Length} file(s) generated.");
                }

                return exitCode;
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
        catch (Exception ex)
        {
            var inner = ex.InnerException ?? ex;
            Console.Error.WriteLine($"Build failed: {inner.Message}");
            if (Environment.GetEnvironmentVariable("CLJR_VERBOSE") != null)
                Console.Error.WriteLine(inner.StackTrace);
            return 1;
        }
    }

    private static void GenerateWrapperProject(CljProject project, string tempDir)
    {
        var (ns, fn) = project.GetEntryPoint();
        var isExe = !string.IsNullOrEmpty(project.EntryPoint);

        var allPackages = project.GetAllPackageReferences();
        var allAssemblies = project.GetAllAssemblyReferences();
        var allFrameworks = project.GetAllFrameworkReferences();

        var packageRefs = new StringBuilder();
        bool hasClojure = allPackages.Any(
            p => p.Name.Equals("Clojure", StringComparison.OrdinalIgnoreCase));
        if (!hasClojure)
            packageRefs.AppendLine($"    <PackageReference Include=\"Clojure\" Version=\"{project.ClojureVersion}\" />");
        foreach (var pkg in allPackages)
            packageRefs.AppendLine($"    <PackageReference Include=\"{pkg.Name}\" Version=\"{pkg.Version}\" />");

        var asmRefs = new StringBuilder();
        foreach (var asm in allAssemblies)
            asmRefs.AppendLine($"    <Reference Include=\"{Path.GetFileNameWithoutExtension(asm)}\"><HintPath>{asm}</HintPath></Reference>");

        var fwRefs = new StringBuilder();
        foreach (var fw in allFrameworks)
            fwRefs.AppendLine($"    <FrameworkReference Include=\"{fw}\" />");

        // Use Web SDK when ASP.NET Core framework is referenced
        bool hasAspNet = allFrameworks.Any(
            f => f.Equals("Microsoft.AspNetCore.App", StringComparison.OrdinalIgnoreCase));
        var sdk = hasAspNet ? "Microsoft.NET.Sdk.Web" : "Microsoft.NET.Sdk";

        var outputType = isExe ? "Exe" : "Library";
        var isMultiTarget = project.TargetFrameworks.Contains(';');
        var tfmElement = isMultiTarget
            ? $"    <TargetFrameworks>{project.TargetFrameworks}</TargetFrameworks>"
            : $"    <TargetFramework>{project.TargetFrameworks}</TargetFramework>";

        var csproj = new StringBuilder();
        csproj.AppendLine($"<Project Sdk=\"{sdk}\">");
        csproj.AppendLine("  <PropertyGroup>");
        csproj.AppendLine($"    <OutputType>{outputType}</OutputType>");
        csproj.AppendLine(tfmElement);
        csproj.AppendLine($"    <AssemblyName>{project.AssemblyName}</AssemblyName>");
        csproj.AppendLine("    <ImplicitUsings>enable</ImplicitUsings>");
        csproj.AppendLine("    <Nullable>enable</Nullable>");
        csproj.AppendLine("  </PropertyGroup>");
        csproj.AppendLine("  <ItemGroup>");
        csproj.Append(packageRefs);
        csproj.AppendLine("  </ItemGroup>");
        if (asmRefs.Length > 0)
        {
            csproj.AppendLine("  <ItemGroup>");
            csproj.Append(asmRefs);
            csproj.AppendLine("  </ItemGroup>");
        }
        if (fwRefs.Length > 0 && !hasAspNet)
        {
            // Web SDK already implies Microsoft.AspNetCore.App; only emit others
            var nonAspNetFw = allFrameworks.Where(
                f => !f.Equals("Microsoft.AspNetCore.App", StringComparison.OrdinalIgnoreCase)).ToList();
            if (nonAspNetFw.Count > 0)
            {
                csproj.AppendLine("  <ItemGroup>");
                foreach (var fw in nonAspNetFw)
                    csproj.AppendLine($"    <FrameworkReference Include=\"{fw}\" />");
                csproj.AppendLine("  </ItemGroup>");
            }
        }
        else if (fwRefs.Length > 0)
        {
            csproj.AppendLine("  <ItemGroup>");
            csproj.Append(fwRefs);
            csproj.AppendLine("  </ItemGroup>");
        }
        csproj.AppendLine("  <ItemGroup>");
        csproj.AppendLine("    <Content Include=\"cljr-sources\\**\\*.cljr\" CopyToOutputDirectory=\"PreserveNewest\" />");
        csproj.AppendLine("  </ItemGroup>");
        var dotnetProjRefs = project.GetAllDotNetProjectReferences();
        if (dotnetProjRefs.Count > 0)
        {
            csproj.AppendLine("  <ItemGroup>");
            foreach (var pr in dotnetProjRefs)
                csproj.AppendLine($"    <ProjectReference Include=\"{pr}\" />");
            csproj.AppendLine("  </ItemGroup>");
        }
        csproj.AppendLine("</Project>");

        File.WriteAllText(Path.Combine(tempDir, $"{project.AssemblyName}.csproj"), csproj.ToString());

        // Use GetAllSourceFiles for deps-first ordering
        var allSources = project.GetAllSourceFiles();

        var code = new StringBuilder();
        if (!isExe)
        {
            code.AppendLine("internal static class CljrModule");
            code.AppendLine("{");
            code.AppendLine("    [System.Runtime.CompilerServices.ModuleInitializer]");
            code.AppendLine("    internal static void Initialize()");
            code.AppendLine("    {");
        }
        code.AppendLine("var baseDir = AppContext.BaseDirectory;");
        code.AppendLine();
        // Preload all DLLs next to the exe so ClojureCLR can find types from referenced projects
        code.AppendLine("foreach (var dll in System.IO.Directory.GetFiles(baseDir, \"*.dll\"))");
        code.AppendLine("{");
        code.AppendLine("    try { System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromAssemblyPath(dll); }");
        code.AppendLine("    catch { }");
        code.AppendLine("}");
        code.AppendLine();
        code.AppendLine("var loadFile = clojure.clr.api.Clojure.var(\"clojure.core\", \"load-file\");");
        code.AppendLine();

        foreach (var src in allSources)
        {
            // Store all sources under cljr-sources/ using a stable relative path
            var stableRelative = GetStableRelativePath(src, project);
            var escaped = stableRelative.Replace("\\", "\\\\");
            code.AppendLine($"loadFile.invoke(Path.Combine(baseDir, \"cljr-sources\", \"{escaped}\"));");
        }

        if (isExe)
        {
            code.AppendLine();
            code.AppendLine($"var entryVar = clojure.clr.api.Clojure.var(\"{ns}\", \"{fn}\");");
            code.AppendLine("if (entryVar is clojure.lang.Var v && v.isBound)");
            code.AppendLine("{");
            code.AppendLine("    if (args.Length > 0)");
            code.AppendLine("        entryVar.invoke(clojure.lang.PersistentVector.create((object[])args));");
            code.AppendLine("    else");
            code.AppendLine("        entryVar.invoke();");
            code.AppendLine("}");
            code.AppendLine("else");
            code.AppendLine("{");
            code.AppendLine($"    Console.Error.WriteLine(\"Entry point '{ns}/{fn}' not found.\");");
            code.AppendLine("    Environment.Exit(1);");
            code.AppendLine("}");
        }
        else
        {
            code.AppendLine("    }");
            code.AppendLine("}");
        }

        File.WriteAllText(Path.Combine(tempDir, "Program.cs"), code.ToString());
    }

    /// <summary>
    /// Produces a stable relative path for a source file, namespaced by project assembly name
    /// to avoid collisions between referenced projects.
    /// </summary>
    private static string GetStableRelativePath(string sourceFile, CljProject rootProject)
    {
        // Try the root project first
        if (IsUnderDirectory(sourceFile, rootProject.ProjectDirectory))
            return Path.GetRelativePath(rootProject.ProjectDirectory, sourceFile);

        // Check referenced projects
        var owner = FindOwningProject(sourceFile, rootProject);
        if (owner != null)
            return Path.Combine(owner.AssemblyName, Path.GetRelativePath(owner.ProjectDirectory, sourceFile));

        // Fallback: just use the file name
        return Path.GetFileName(sourceFile);
    }

    private static CljProject? FindOwningProject(string sourceFile, CljProject project)
    {
        foreach (var dep in project.ProjectReferences)
        {
            if (IsUnderDirectory(sourceFile, dep.ProjectDirectory))
                return dep;
            var found = FindOwningProject(sourceFile, dep);
            if (found != null)
                return found;
        }
        return null;
    }

    private static bool IsUnderDirectory(string filePath, string dirPath)
    {
        var normFile = Path.GetFullPath(filePath);
        var normDir = Path.GetFullPath(dirPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return normFile.StartsWith(normDir, StringComparison.OrdinalIgnoreCase);
    }

    private static void CopySourceFiles(CljProject project, string tempDir)
    {
        var allSources = project.GetAllSourceFiles();
        foreach (var sourceFile in allSources)
        {
            if (!File.Exists(sourceFile)) continue;
            var stableRelative = GetStableRelativePath(sourceFile, project);
            var destPath = Path.Combine(tempDir, "cljr-sources", stableRelative);
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            File.Copy(sourceFile, destPath, overwrite: true);
        }
    }

    private static int RunDotnetBuild(string tempDir, string outputDir)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = $"publish -c Release -o \"{outputDir}\" --nologo",
            WorkingDirectory = tempDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi)!;
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();

        if (proc.ExitCode != 0)
        {
            Console.Error.WriteLine("dotnet publish failed:");
            if (!string.IsNullOrWhiteSpace(stdout)) Console.Error.WriteLine(stdout);
            if (!string.IsNullOrWhiteSpace(stderr)) Console.Error.WriteLine(stderr);
        }

        return proc.ExitCode;
    }
}
