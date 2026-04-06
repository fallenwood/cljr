using System.Diagnostics;
using System.Text.Json;
using ClojureLspClr.Analysis;
using ClojureLspClr.Handlers;
using ClojureLspClr.Services;

namespace ClojureLspClr.Lsp;

public class LspServer
{
    private readonly JsonRpcServer _rpc;
    private readonly LspLogger _logger;
    private readonly DocumentStore _store = new();
    private readonly ClojureParser _parser = new();
    private readonly AnalysisService _analysis;

    private readonly TextDocumentSyncHandler _syncHandler;
    private readonly CompletionHandler _completionHandler;
    private readonly HoverHandler _hoverHandler;
    private readonly DefinitionHandler _definitionHandler;
    private readonly SemanticTokensHandler _semanticTokensHandler;

    private bool _shutdownRequested;

    public LspServer(Stream input, Stream output, LspLogger logger)
    {
        _rpc = new JsonRpcServer(input, output);
        _logger = logger;
        _analysis = new AnalysisService(_parser);
        var interop = new InteropResolver();
        var xmlDocs = new XmlDocProvider();
        var decompiler = new DecompilationService();
        _syncHandler = new TextDocumentSyncHandler(_store, _analysis, this);
        _completionHandler = new CompletionHandler(_analysis, _store);
        _hoverHandler = new HoverHandler(_analysis, _store, interop, xmlDocs);
        _definitionHandler = new DefinitionHandler(_analysis, _store, interop, decompiler);
        _semanticTokensHandler = new SemanticTokensHandler(_store);
    }

    public async Task PublishDiagnosticsAsync(PublishDiagnosticsParams @params)
    {
        _logger.LogOutgoingNotification("textDocument/publishDiagnostics", @params);
        await _rpc.SendNotificationAsync("textDocument/publishDiagnostics", @params);
    }

    public async Task RunAsync()
    {
        _logger.LogInfo("Server started, waiting for messages...");

        while (true)
        {
            using var message = await _rpc.ReadMessageAsync();
            if (message == null)
            {
                _logger.LogInfo("Input stream closed, shutting down.");
                break;
            }

            var root = message.RootElement;
            var method = root.TryGetProperty("method", out var m) ? m.GetString() : null;
            var hasId = root.TryGetProperty("id", out var id);
            var hasParams = root.TryGetProperty("params", out var @params);

            if (method != null && hasId)
            {
                await HandleRequestAsync(method, id, hasParams ? @params : default);
            }
            else if (method != null)
            {
                await HandleNotificationAsync(method, hasParams ? @params : default);
            }
        }
    }

    private async Task HandleRequestAsync(string method, JsonElement id, JsonElement @params)
    {
        _logger.LogIncomingRequest(method, id, @params);
        var sw = Stopwatch.StartNew();

        try
        {
            object? result = method switch
            {
                "initialize" => HandleInitialize(@params),
                "shutdown" => HandleShutdown(),
                "textDocument/completion" => _completionHandler.Handle(
                    _rpc.Deserialize<CompletionParams>(@params)!),
                "textDocument/hover" => _hoverHandler.Handle(
                    _rpc.Deserialize<HoverParams>(@params)!),
                "textDocument/definition" => _definitionHandler.Handle(
                    _rpc.Deserialize<DefinitionParams>(@params)!),
                "textDocument/semanticTokens/full" => _semanticTokensHandler.Handle(
                    _rpc.Deserialize<SemanticTokensParams>(@params)!),
                _ => null
            };

            sw.Stop();
            _logger.LogOutgoingResponse(method, id, result, sw.ElapsedMilliseconds);
            await _rpc.SendResponseAsync(id, result);
        }
        catch (Exception ex)
        {
            sw.Stop();
            _logger.LogOutgoingError(method, id, -32603, ex.Message, sw.ElapsedMilliseconds);
            await _rpc.SendErrorAsync(id, -32603, ex.Message);
        }
    }

    private async Task HandleNotificationAsync(string method, JsonElement @params)
    {
        _logger.LogIncomingNotification(method, @params);

        switch (method)
        {
            case "initialized":
                break;
            case "exit":
                _logger.LogInfo("Exit notification received.");
                Environment.Exit(_shutdownRequested ? 0 : 1);
                break;
            case "textDocument/didOpen":
                await _syncHandler.HandleOpenAsync(_rpc.Deserialize<DidOpenTextDocumentParams>(@params)!);
                break;
            case "textDocument/didChange":
                await _syncHandler.HandleChangeAsync(_rpc.Deserialize<DidChangeTextDocumentParams>(@params)!);
                break;
            case "textDocument/didClose":
                await _syncHandler.HandleCloseAsync(_rpc.Deserialize<DidCloseTextDocumentParams>(@params)!);
                break;
            case "textDocument/didSave":
                await _syncHandler.HandleSaveAsync(_rpc.Deserialize<DidSaveTextDocumentParams>(@params)!);
                break;
        }
    }

    private InitializeResult HandleInitialize(JsonElement @params)
    {
        // Extract workspace root from initialize params
        try
        {
            if (@params.TryGetProperty("rootUri", out var rootUri))
            {
                var rootUriStr = rootUri.GetString();
                if (rootUriStr != null)
                {
                    var rootPath = new Uri(rootUriStr).LocalPath;
                    _analysis.SetWorkspaceRoot(rootPath);
                    _analysis.ScanWorkspace();
                }
            }
            else if (@params.TryGetProperty("rootPath", out var rootPath))
            {
                var rootPathStr = rootPath.GetString();
                if (rootPathStr != null)
                {
                    _analysis.SetWorkspaceRoot(rootPathStr);
                    _analysis.ScanWorkspace();
                }
            }
        }
        catch
        {
            // Workspace scanning is best-effort
        }

        return new InitializeResult
        {
            Capabilities = new ServerCapabilities
            {
                TextDocumentSync = new TextDocumentSyncOptions
                {
                    OpenClose = true,
                    Change = 2, // Incremental
                    Save = new SaveOptions { IncludeText = true }
                },
                CompletionProvider = new CompletionOptions
                {
                    TriggerCharacters = ["(", ":", "/"],
                    ResolveProvider = false
                },
                HoverProvider = true,
                DefinitionProvider = true,
                SemanticTokensProvider = new SemanticTokensOptions
                {
                    Legend = new SemanticTokensLegend
                    {
                        TokenTypes =
                        [
                            "comment", "string", "number", "keyword",
                            "function", "variable", "macro", "namespace", "regexp"
                        ],
                        TokenModifiers = ["declaration", "defaultLibrary"]
                    },
                    Full = true,
                    Range = false
                }
            },
            ServerInfo = new ServerInfo
            {
                Name = "ClojureLspClr",
                Version = "0.1.0"
            }
        };
    }

    private object? HandleShutdown()
    {
        _shutdownRequested = true;
        return null;
    }
}
