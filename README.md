# ClojureCLR Development Toolchain

A development toolchain for [ClojureCLR](https://github.com/clojure/clojure-clr) on .NET, consisting of:

- **ClojureLspClr** — Language Server Protocol (LSP) server for IDE support
- **cljr** — Project management CLI with a `.cljproj` project file format
- **VS Code Extension** — Editor integration (see `vscode-extension/`)

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (or later)

---

## LSP Server (ClojureLspClr)

### Features

- **Diagnostics** — Syntax error detection powered by ClojureCLR's reader
- **Completion** — All `clojure.core` public vars + local definitions + keywords + special forms
- **Hover** — Docstrings and arglists for core functions and local definitions
- **Go to Definition** — Cross-file navigation with namespace-aware resolution (aliases, refers, qualified symbols)
- **Semantic Tokens** — Syntax highlighting for macros, strings, keywords, namespaces, etc.
- **Workspace Scanning** — Discovers source files from `.cljproj` when present, falls back to `*.cljr` glob
- **Document Sync** — Incremental text sync on open/change/save/close

### Build & Run

```bash
cd src/ClojureLspClr
dotnet build -c Release

# LSP server communicates via stdio
dotnet run -c Release
```

### Publish Self-Contained Binary

```bash
# Windows
dotnet publish -c Release --self-contained -r win-x64 -o ../../publish

# Linux
dotnet publish -c Release --self-contained -r linux-x64 -o ../../publish

# macOS
dotnet publish -c Release --self-contained -r osx-x64 -o ../../publish
```

### Editor Configuration

#### VS Code

Use the included extension in `vscode-extension/`, or add to `settings.json`:

```json
{
  "clojure.lsp.path": "/path/to/ClojureLspClr"
}
```

#### Neovim (nvim-lspconfig)

```lua
vim.lsp.start({
  name = 'clojure-lsp-clr',
  cmd = { '/path/to/ClojureLspClr' },
  filetypes = { 'clojure' },
})
```

---

## Project Tool (cljr)

A CLI tool for managing ClojureCLR projects using a `.cljproj` file format inspired by MSBuild's `.csproj`.

### Install

```bash
dotnet tool install --global Cljr --version 0.1.0
```

### Commands

```bash
cljr run [path] [-- args...]   # Load sources and invoke the entry point
cljr build [path]              # Compile to a distributable .NET assembly
cljr info [path]               # Display project configuration
dotnet build [path]            # Build through the Cljr MSBuild SDK
```

If `[path]` is omitted, searches the current directory for a `.cljproj` file.

### .cljproj Format

```xml
<Project Sdk="Cljr/0.1.0">
  <PropertyGroup>
    <AssemblyName>MyApp</AssemblyName>
    <EntryPoint>my-app.core/-main</EntryPoint>
    <OutputPath>bin</OutputPath>
    <TargetFramework>net10.0</TargetFramework>
    <ClojureVersion>1.12.2</ClojureVersion>
  </PropertyGroup>

  <ItemGroup>
    <!-- Explicit source files (order matters for load order) -->
    <Source Include="src/my_app/math.cljr" />
    <Source Include="src/my_app/core.cljr" />

    <!-- Or use glob patterns -->
    <Source Include="src/**/*.cljr" />
  </ItemGroup>

  <ItemGroup>
    <!-- NuGet packages -->
    <PackageReference Include="Newtonsoft.Json" Version="13.*" />

    <!-- .NET shared frameworks -->
    <FrameworkReference Include="Microsoft.AspNetCore.App" />

    <!-- Direct assembly references -->
    <AssemblyReference Include="path/to/some.dll" />

    <!-- Reference other .cljproj projects -->
    <ProjectReference Include="../lib/mylib.cljproj" />

    <!-- Reference .csproj or .fsproj projects -->
    <ProjectReference Include="../mylib/MyLib.csproj" />
  </ItemGroup>
</Project>
```

#### PropertyGroup Elements

| Element | Default | Description |
|---------|---------|-------------|
| `AssemblyName` | filename | Output assembly name |
| `EntryPoint` | auto | Entry function, e.g. `my-app.core/-main` |
| `OutputPath` | `bin` | Build output directory |
| `TargetFramework` | `net10.0` | Target .NET version (or `TargetFrameworks` for multi-target) |
| `ClojureVersion` | `1.12.2` | ClojureCLR NuGet package version |

#### ItemGroup Elements

| Element | Description |
|---------|-------------|
| `Source` | Clojure source files (supports glob patterns with `*`/`**`, and `Exclude` attribute) |
| `PackageReference` | NuGet packages (`Include` + `Version` attributes) |
| `FrameworkReference` | .NET shared frameworks (e.g. `Microsoft.AspNetCore.App`) |
| `AssemblyReference` | Direct DLL file references |
| `ProjectReference` | References to `.cljproj`, `.csproj`, or `.fsproj` projects |

### How It Works

- **`cljr run`** — Sets `CLOJURE_LOAD_PATH`, loads source files via ClojureCLR `load-file` in dependency order, then invokes the entry point. Referenced .NET projects are built and their DLLs loaded automatically.
- **`cljr build`** — Generates a wrapper .NET project that embeds Clojure sources, runs `dotnet publish` to produce a distributable executable or library.
- **`dotnet build`** — Uses the Cljr MSBuild SDK and produces the same output as `cljr build`.
- **Namespace convention** — `my-app.core` maps to `my_app/core.cljr` (dots → separators, dashes → underscores).
- **Source root inference** — Source roots are inferred from namespace declarations for `require` resolution.

---

## Project Structure

```
src/
├── Cljr.ProjectModel/            # Shared library: .cljproj model & parser
│   ├── CljProject.cs             # Project model with transitive collection
│   └── ProjectParser.cs          # XML parser (glob, ProjectReference, cycle detection)
├── Cljr/                         # CLI tool
│   ├── Program.cs                # CLI routing (run, build, info, help, version)
│   └── Commands/
│       ├── RunCommand.cs          # Load sources & invoke entry point
│       ├── BuildCommand.cs        # Generate wrapper .NET project & publish
│       ├── SourceRootResolver.cs  # Infer source roots, set CLOJURE_LOAD_PATH
│       └── FrameworkAssemblyResolver.cs  # Preload .NET runtime assemblies
└── ClojureLspClr/                # LSP server
    ├── Program.cs                 # Entry point, stdio server setup
    ├── Lsp/
    │   └── LspServer.cs           # JSON-RPC dispatcher
    ├── Analysis/
    │   ├── ClojureParser.cs       # ClojureCLR reader integration
    │   ├── DocumentAnalysis.cs    # Analysis result models
    │   ├── AnalysisService.cs     # Per-document analysis cache + workspace scanning
    │   └── CljProjectScanner.cs   # .cljproj-aware workspace discovery
    └── Handlers/
        ├── TextDocumentSyncHandler.cs
        ├── CompletionHandler.cs
        ├── HoverHandler.cs
        ├── DefinitionHandler.cs
        └── SemanticTokensHandler.cs

examples/
├── multi-file/        # Explicit source listing
├── glob-example/      # Glob pattern sources
├── project-ref/       # .cljproj → .cljproj reference
├── dotnet-ref/        # .cljproj → .csproj reference
└── aspnetcore/        # ASP.NET Core web app
```

## Limitations

- No clj-kondo integration (unused vars, arity checks, etc.)
- No refactoring (rename, extract function, etc.)
- No formatting
- No ClojureScript or `.cljc` reader conditional support
