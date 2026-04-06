# Clojure (ClojureCLR LSP) — VS Code Extension

Clojure language support powered by the ClojureCLR LSP server running on .NET.

## Features

- **Syntax highlighting** — TextMate grammar + LSP semantic tokens
- **Diagnostics** — Syntax error detection via ClojureCLR reader
- **Completion** — 700+ clojure.core symbols, local definitions, keywords
- **Hover** — Docstrings and arglists
- **Go to Definition** — Jump to def/defn within file
- **Incremental sync** — Efficient document updates
- **Semantic token deltas** — Minimal highlighting updates on edits

## Setup

### Option 1: Use a published server binary

1. [Build the LSP server](https://github.com/clojure-lsp/clojure-lsp/tree/master/clr) as a self-contained binary
2. Set `clojureLspClr.serverPath` in VS Code settings to the binary path

### Option 2: Use `dotnet` with the DLL

1. Build the server: `cd ../src/ClojureLspClr && dotnet build -c Release`
2. Set `clojureLspClr.serverPath` to the path of `ClojureLspClr.dll`

### Option 3: Development mode

If you open the `clr/` folder in VS Code, the extension automatically finds
the server DLL at `src/ClojureLspClr/bin/Release/net10.0/`.

## Extension Settings

| Setting | Default | Description |
|---|---|---|
| `clojureLspClr.serverPath` | `""` | Path to ClojureLspClr executable or DLL |
| `clojureLspClr.trace.server` | `"off"` | Trace LSP communication |

## Development

```bash
cd vscode-extension
npm install
npm run compile    # or: npm run watch
```

Press **F5** in VS Code to launch the Extension Development Host.
