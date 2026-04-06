# ClojureCLR LSP Server

A minimal Language Server Protocol (LSP) server for Clojure, built on .NET using [ClojureCLR](https://github.com/clojure/clojure-clr) as the parser. Produces a self-contained .NET 10 binary.

## Features

- **Diagnostics** — Syntax error detection powered by ClojureCLR's reader
- **Completion** — All `clojure.core` public vars + local definitions + keywords + special forms
- **Hover** — Docstrings and arglists for core functions and local definitions
- **Go to Definition** — Jump to `def`/`defn`/`defmacro`/etc. within the same file
- **Document Sync** — Full text sync on open/change/save/close

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (or later)

## Build & Run

```bash
# Build
cd clr/src/ClojureLspClr
dotnet build -c Release

# Run (LSP server communicates via stdio)
dotnet run -c Release
```

## Publish Self-Contained Binary

```bash
# Windows
dotnet publish -c Release --self-contained -r win-x64 -o ../../publish

# Linux
dotnet publish -c Release --self-contained -r linux-x64 -o ../../publish

# macOS
dotnet publish -c Release --self-contained -r osx-x64 -o ../../publish
```

## Editor Configuration

### VS Code

Add to `settings.json`:
```json
{
  "clojure.lsp.path": "/path/to/ClojureLspClr"
}
```

Or configure a custom language server extension pointing the command to the published binary.

### Neovim (nvim-lspconfig)

```lua
vim.lsp.start({
  name = 'clojure-lsp-clr',
  cmd = { '/path/to/ClojureLspClr' },
  filetypes = { 'clojure' },
})
```

## Architecture

```
src/ClojureLspClr/
├── Program.cs                     # Entry point, stdio LSP server setup
├── Analysis/
│   ├── ClojureParser.cs           # ClojureCLR reader integration
│   ├── DocumentAnalysis.cs        # Analysis result models
│   └── AnalysisService.cs         # Per-document analysis cache
├── Handlers/
│   ├── TextDocumentSyncHandler.cs # Document open/change/close/save
│   ├── CompletionHandler.cs       # Completion provider
│   ├── HoverHandler.cs            # Hover information
│   └── DefinitionHandler.cs       # Go-to-definition
└── Services/
    └── DocumentStore.cs           # In-memory document storage
```

### Key Design Decisions

- **ClojureCLR as parser**: Uses `clojure.core/read` via the ClojureCLR NuGet package to parse Clojure source files. This gives us accurate S-expression parsing, metadata with line/column positions, and syntax error detection.
- **OmniSharp LSP library**: Handles all JSON-RPC protocol details, handler registration, and capability negotiation.
- **Console.Out redirect**: ClojureCLR prints initialization messages to stdout; we redirect `Console.Out` to stderr before init to keep the LSP stdio channel clean.

## Limitations

This is a **minimal** LSP — it does not replicate the full feature set of [clojure-lsp](https://github.com/clojure-lsp/clojure-lsp). Notable gaps:

- No cross-file navigation or workspace-wide analysis
- No clj-kondo integration (unused vars, arity checks, etc.)
- No refactoring (rename, extract function, etc.)
- No formatting
- No ClojureScript or `.cljc` reader conditional support
- Definition lookup is within the current file only
