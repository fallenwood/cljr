using Cljr.Commands;
using Cljr.ProjectModel;

// Pre-initialize ClojureCLR runtime (suppress startup noise on both stdout and stderr)
var savedOut = Console.Out;
Console.SetOut(TextWriter.Null);
Console.SetError(TextWriter.Null);
_ = clojure.clr.api.Clojure.var("clojure.core", "identity");
Console.SetOut(savedOut);
Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });

return Run(args);

static int Run(string[] args)
{
    if (args.Length == 0)
    {
        PrintUsage();
        return 1;
    }

    var command = args[0].ToLowerInvariant();

    switch (command)
    {
        case "run":
            return HandleRun(args[1..]);
        case "build":
            return HandleBuild(args[1..]);
        case "info":
            return HandleInfo(args[1..]);
        case "--help" or "-h" or "help":
            PrintUsage();
            return 0;
        case "--version" or "-v":
            Console.WriteLine("cljr 0.1.0");
            return 0;
        default:
            // If arg looks like a path/file, treat as implicit "run"
            if (command.EndsWith(".cljproj") || Directory.Exists(command))
                return HandleRun(args);
            Console.Error.WriteLine($"Unknown command: {command}");
            PrintUsage();
            return 1;
    }
}

static int HandleRun(string[] args)
{
    try
    {
        string? projectPath = null;
        var extraArgs = new List<string>();
        bool seenSeparator = false;

        foreach (var arg in args)
        {
            if (arg == "--")
            {
                seenSeparator = true;
                continue;
            }
            if (seenSeparator)
            {
                extraArgs.Add(arg);
            }
            else if (projectPath == null && !arg.StartsWith('-'))
            {
                projectPath = arg;
            }
            else
            {
                extraArgs.Add(arg);
            }
        }

        var projectFile = ProjectParser.ResolvePath(projectPath);
        var project = ProjectParser.Parse(projectFile);
        return RunCommand.Execute(project, extraArgs.ToArray());
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return 1;
    }
}

static int HandleBuild(string[] args)
{
    try
    {
        string? projectPath = args.Length > 0 && !args[0].StartsWith('-') ? args[0] : null;
        var projectFile = ProjectParser.ResolvePath(projectPath);
        var project = ProjectParser.Parse(projectFile);
        return BuildCommand.Execute(project);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return 1;
    }
}

static int HandleInfo(string[] args)
{
    try
    {
        string? projectPath = args.Length > 0 && !args[0].StartsWith('-') ? args[0] : null;
        var projectFile = ProjectParser.ResolvePath(projectPath);
        var project = ProjectParser.Parse(projectFile);

        Console.WriteLine($"Project:      {project.ProjectFilePath}");
        Console.WriteLine($"AssemblyName: {project.AssemblyName}");
        Console.WriteLine($"Target:       {project.TargetFrameworks}");
        Console.WriteLine($"Clojure:      {project.ClojureVersion}");
        Console.WriteLine($"EntryPoint:   {project.EntryPoint ?? "(auto)"}");
        Console.WriteLine($"OutputPath:   {project.OutputPath}");
        Console.WriteLine($"Sources ({project.SourceFiles.Count}):");
        foreach (var src in project.SourceFiles)
            Console.WriteLine($"  {Path.GetRelativePath(project.ProjectDirectory, src)}");
        if (project.ProjectReferences.Count > 0)
        {
            Console.WriteLine($"Project References ({project.ProjectReferences.Count}):");
            foreach (var pr in project.ProjectReferences)
                Console.WriteLine($"  {pr.AssemblyName} ({Path.GetRelativePath(project.ProjectDirectory, pr.ProjectFilePath)})");

            var allSources = project.GetAllSourceFiles();
            Console.WriteLine($"All Sources (transitive: {allSources.Count}):");
            foreach (var src in allSources)
                Console.WriteLine($"  {src}");
        }
        if (project.PackageReferences.Count > 0)
        {
            Console.WriteLine($"Packages ({project.PackageReferences.Count}):");
            foreach (var pkg in project.PackageReferences)
                Console.WriteLine($"  {pkg.Name} {pkg.Version}");
        }
        if (project.AssemblyReferences.Count > 0)
        {
            Console.WriteLine($"Assemblies ({project.AssemblyReferences.Count}):");
            foreach (var asm in project.AssemblyReferences)
                Console.WriteLine($"  {Path.GetRelativePath(project.ProjectDirectory, asm)}");
        }
        if (project.FrameworkReferences.Count > 0)
        {
            Console.WriteLine($"Frameworks ({project.FrameworkReferences.Count}):");
            foreach (var fw in project.FrameworkReferences)
                Console.WriteLine($"  {fw}");
        }
        if (project.DotNetProjectReferences.Count > 0)
        {
            Console.WriteLine($".NET Project References ({project.DotNetProjectReferences.Count}):");
            foreach (var pr in project.DotNetProjectReferences)
                Console.WriteLine($"  {Path.GetRelativePath(project.ProjectDirectory, pr)}");
        }
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        return 1;
    }
}

static void PrintUsage()
{
    Console.WriteLine("""
        cljr - ClojureCLR Project Tool

        Usage:
          cljr <command> [options]

        Commands:
          run [path] [-- args...]   Load source files and invoke the entry point.
          build [path]              Compile namespaces to DLL assemblies.
          info [path]               Display project configuration.

        Options:
          --help, -h                Show this help message.
          --version, -v             Show version.

        If [path] is omitted, searches the current directory for a .cljproj file.
        [path] can be a .cljproj file or a directory containing one.

        Environment:
          CLJR_VERBOSE              Set to any value for detailed error output.
        """);
}
