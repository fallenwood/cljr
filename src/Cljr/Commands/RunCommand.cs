using System.Diagnostics;
using System.Reflection;
using Cljr.ProjectModel;
using clojure.clr.api;
using clojure.lang;

namespace Cljr.Commands;

/// <summary>
/// Loads all project source files and invokes the entry point function.
/// </summary>
public static class RunCommand
{
    public static int Execute(CljProject project, string[] extraArgs)
    {
        try
        {
            // Set up ClojureCLR load path so require can find source files
            var sourceRoots = SourceRootResolver.InferSourceRoots(project);
            SourceRootResolver.SetupLoadPath(sourceRoots);

            // Register lazy assembly resolver for base runtime + declared frameworks
            FrameworkAssemblyResolver.Register(project.GetAllFrameworkReferences());
            BuildAndLoadDotNetProjects(project);
            LoadAssemblyReferences(project);
            LoadSourceFiles(project);
            InvokeEntryPoint(project, extraArgs);
            return 0;
        }
        catch (Exception ex)
        {
            var inner = ex.InnerException ?? ex;
            Console.Error.WriteLine($"Error: {inner.Message}");
            if (Environment.GetEnvironmentVariable("CLJR_VERBOSE") != null)
                Console.Error.WriteLine(inner.StackTrace);
            return 1;
        }
    }

    private static void BuildAndLoadDotNetProjects(CljProject project)
    {
        var dotnetProjects = project.GetAllDotNetProjectReferences();
        if (dotnetProjects.Count == 0) return;

        foreach (var projPath in dotnetProjects)
        {
            if (!File.Exists(projPath))
            {
                Console.Error.WriteLine($"Warning: .NET project not found: {projPath}");
                continue;
            }

            // Build the project
            var psi = new ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = $"build \"{projPath}\" -c Release --nologo -v q",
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
                throw new InvalidOperationException(
                    $"Failed to build .NET project '{projPath}':\n{stderr}{stdout}");
            }

            // Find and load the output DLL
            var projDir = Path.GetDirectoryName(projPath)!;
            var projName = Path.GetFileNameWithoutExtension(projPath);
            var outputDll = FindProjectOutput(projDir, projName);

            if (outputDll != null)
            {
                Assembly.LoadFrom(outputDll);
            }
            else
            {
                Console.Error.WriteLine($"Warning: Could not find output DLL for '{projName}'");
            }
        }
    }

    private static string? FindProjectOutput(string projDir, string projName)
    {
        // Search common output paths: bin/Release/net*/
        var binRelease = Path.Combine(projDir, "bin", "Release");
        if (Directory.Exists(binRelease))
        {
            foreach (var tfmDir in Directory.GetDirectories(binRelease).OrderByDescending(d => d))
            {
                var dll = Path.Combine(tfmDir, $"{projName}.dll");
                if (File.Exists(dll)) return dll;
            }
        }

        // Fallback: bin/Debug/net*/
        var binDebug = Path.Combine(projDir, "bin", "Debug");
        if (Directory.Exists(binDebug))
        {
            foreach (var tfmDir in Directory.GetDirectories(binDebug).OrderByDescending(d => d))
            {
                var dll = Path.Combine(tfmDir, $"{projName}.dll");
                if (File.Exists(dll)) return dll;
            }
        }

        return null;
    }

    private static void LoadAssemblyReferences(CljProject project)
    {
        foreach (var asmPath in project.GetAllAssemblyReferences())
        {
            if (!File.Exists(asmPath))
            {
                Console.Error.WriteLine($"Warning: Assembly not found: {asmPath}");
                continue;
            }
            Assembly.LoadFrom(asmPath);
        }
    }

    private static void LoadSourceFiles(CljProject project)
    {
        var loadFile = Clojure.var("clojure.core", "load-file");
        // GetAllSourceFiles returns deps-first order (referenced projects first)
        foreach (var sourceFile in project.GetAllSourceFiles())
        {
            if (!File.Exists(sourceFile))
            {
                Console.Error.WriteLine($"Warning: Source file not found: {sourceFile}");
                continue;
            }
            loadFile.invoke(sourceFile);
        }
    }

    private static void InvokeEntryPoint(CljProject project, string[] extraArgs)
    {
        var (ns, fn) = project.GetEntryPoint();
        var entryVar = Clojure.var(ns, fn);
        if (entryVar == null || (entryVar is Var v && !v.isBound))
        {
            Console.Error.WriteLine($"Error: Entry point '{ns}/{fn}' not found.");
            return;
        }

        if (extraArgs.Length > 0)
        {
            var argVec = PersistentVector.create((object[])extraArgs);
            entryVar.invoke(argVec);
        }
        else
        {
            entryVar.invoke();
        }
    }
}
