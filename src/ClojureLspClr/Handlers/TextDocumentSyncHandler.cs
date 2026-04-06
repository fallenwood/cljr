using ClojureLspClr.Analysis;
using ClojureLspClr.Lsp;
using ClojureLspClr.Services;
using Range = ClojureLspClr.Lsp.Range;

namespace ClojureLspClr.Handlers;

public class TextDocumentSyncHandler
{
    private readonly DocumentStore _store;
    private readonly AnalysisService _analysis;
    private readonly LspServer _server;

    public TextDocumentSyncHandler(DocumentStore store, AnalysisService analysis, LspServer server)
    {
        _store = store;
        _analysis = analysis;
        _server = server;
    }

    public async Task HandleOpenAsync(DidOpenTextDocumentParams request)
    {
        var uri = request.TextDocument.Uri;
        var text = request.TextDocument.Text;
        _store.Open(uri, text);
        await AnalyzeAndPublishAsync(uri, text);
    }

    public async Task HandleChangeAsync(DidChangeTextDocumentParams request)
    {
        var uri = request.TextDocument.Uri;
        string? text = null;

        foreach (var change in request.ContentChanges)
        {
            if (change.Range != null)
            {
                text = _store.ApplyChange(uri,
                    change.Range.Start.Line, change.Range.Start.Character,
                    change.Range.End.Line, change.Range.End.Character,
                    change.Text);
            }
            else
            {
                text = change.Text;
                _store.Update(uri, text);
            }
        }

        if (text != null)
            await AnalyzeAndPublishAsync(uri, text);
    }

    public async Task HandleCloseAsync(DidCloseTextDocumentParams request)
    {
        var uri = request.TextDocument.Uri;
        _store.Close(uri);
        _analysis.Remove(uri);

        await _server.PublishDiagnosticsAsync(new PublishDiagnosticsParams
        {
            Uri = uri,
            Diagnostics = []
        });
    }

    public async Task HandleSaveAsync(DidSaveTextDocumentParams request)
    {
        if (request.Text != null)
        {
            var uri = request.TextDocument.Uri;
            _store.Update(uri, request.Text);
            await AnalyzeAndPublishAsync(uri, request.Text);
        }
    }

    private async Task AnalyzeAndPublishAsync(string uri, string text)
    {
        var result = _analysis.Analyze(uri, text);

        var diagnostics = result.Diagnostics.Select(d => new Diagnostic
        {
            Range = new Range
            {
                Start = new Position { Line = d.Line, Character = d.Column },
                End = new Position { Line = d.Line, Character = d.Column + 1 }
            },
            Severity = d.Severity switch
            {
                ClojureDiagnosticSeverity.Error => DiagnosticSeverities.Error,
                ClojureDiagnosticSeverity.Warning => DiagnosticSeverities.Warning,
                ClojureDiagnosticSeverity.Information => DiagnosticSeverities.Information,
                _ => DiagnosticSeverities.Hint
            },
            Source = "clojure-lsp-clr",
            Message = d.Message
        }).ToList();

        await _server.PublishDiagnosticsAsync(new PublishDiagnosticsParams
        {
            Uri = uri,
            Diagnostics = diagnostics
        });
    }
}
