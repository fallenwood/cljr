using ClojureLspClr.Analysis;
using ClojureLspClr.Lsp;
using ClojureLspClr.Services;

namespace ClojureLspClr.Handlers;

public class SemanticTokensHandler
{
    private readonly DocumentStore _store;

    public SemanticTokensHandler(DocumentStore store)
    {
        _store = store;
    }

    public SemanticTokens Handle(SemanticTokensParams request)
    {
        var uri = request.TextDocument.Uri;
        var text = _store.GetText(uri);
        if (text == null) return new SemanticTokens();

        var tokens = ClojureLexer.Tokenize(text);
        var data = new List<int>();

        int prevLine = 0;
        int prevChar = 0;

        foreach (var token in tokens)
        {
            int deltaLine = token.Line - prevLine;
            int deltaChar = deltaLine == 0 ? token.Col - prevChar : token.Col;

            data.Add(deltaLine);
            data.Add(deltaChar);
            data.Add(token.Length);
            data.Add(token.TokenTypeIndex);
            data.Add(0); // no modifiers

            prevLine = token.Line;
            prevChar = token.Col;
        }

        return new SemanticTokens { Data = data };
    }
}
