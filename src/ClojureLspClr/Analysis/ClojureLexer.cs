namespace ClojureLspClr.Analysis;

public record struct LexToken(int Line, int Col, int Length, int TokenTypeIndex);

/// <summary>
/// Lexer that produces semantic tokens for Clojure source code.
/// Token type indices match the legend defined in SemanticTokensHandler.
/// </summary>
public static class ClojureLexer
{
    // Token type indices — must match the legend order in SemanticTokensHandler
    public const int TComment = 0;
    public const int TString = 1;
    public const int TNumber = 2;
    public const int TKeyword = 3;
    public const int TFunction = 4;
    public const int TVariable = 5;
    public const int TMacro = 6;
    public const int TNamespace = 7;
    public const int TRegexp = 8;

    private static readonly HashSet<string> DefForms =
    [
        "def", "defn", "defn-", "defmacro", "defonce", "defmulti",
        "defmethod", "defprotocol", "defrecord", "deftype", "definterface"
    ];

    private static readonly HashSet<string> FnDefForms =
    [
        "defn", "defn-", "defmacro", "defmulti", "defmethod"
    ];

    private static readonly HashSet<string> MacroAndSpecialForms =
    [
        // special forms
        "if", "do", "let", "fn", "var", "quote", "recur",
        "throw", "try", "catch", "finally", "new", "set!",
        "loop", ".", "ns", "in-ns",
        // core macros
        "when", "when-not", "when-let", "when-first", "when-some",
        "cond", "condp", "case", "if-let", "if-not", "if-some",
        "and", "or",
        "for", "doseq", "dotimes", "while",
        "->", "->>", "as->", "some->", "some->>", "cond->", "cond->>",
        "binding", "with-open", "with-local-vars", "with-redefs",
        "reify", "extend-type", "extend-protocol",
        "letfn", "lazy-seq", "delay", "future",
        "assert", "comment", "declare",
        "require", "import", "use", "refer",
        // def forms (also colored as macro)
        "def", "defn", "defn-", "defmacro", "defonce", "defmulti",
        "defmethod", "defprotocol", "defrecord", "deftype", "definterface"
    ];

    public static List<LexToken> Tokenize(string text)
    {
        var tokens = new List<LexToken>();
        int pos = 0, line = 0, col = 0;
        int nextSymbolType = -1;

        while (pos < text.Length)
        {
            int prevPos = pos;
            char c = text[pos];

            // Whitespace
            if (char.IsWhiteSpace(c))
            {
                if (c == '\n') { line++; col = 0; } else col++;
                pos++;
                continue;
            }

            // Comment: ; to end of line
            if (c == ';')
            {
                int startCol = col;
                int len = 0;
                while (pos < text.Length && text[pos] != '\n') { pos++; col++; len++; }
                tokens.Add(new LexToken(line, startCol, len, TComment));
                continue;
            }

            // Regex literal: #"..."
            if (c == '#' && Peek(text, pos + 1) == '"')
            {
                pos++; col++;
                ReadString(text, ref pos, ref line, ref col, tokens, TRegexp);
                continue;
            }

            // String literal
            if (c == '"')
            {
                ReadString(text, ref pos, ref line, ref col, tokens, TString);
                continue;
            }

            // Dispatch macros: #' #_ #( #{ #? #:
            if (c == '#')
            {
                pos++; col++;
                char next = Peek(text, pos);
                if (next is '\'' or '_') { pos++; col++; }
                continue;
            }

            // Character literal: \a \newline \space etc.
            if (c == '\\')
            {
                int startCol = col;
                pos++; col++;
                while (pos < text.Length && !char.IsWhiteSpace(text[pos]) && !IsDelimiter(text[pos]))
                { pos++; col++; }
                tokens.Add(new LexToken(line, startCol, col - startCol, TString));
                continue;
            }

            // Keyword: :foo ::foo :ns/foo
            if (c == ':')
            {
                int startCol = col;
                pos++; col++;
                if (Peek(text, pos) == ':') { pos++; col++; }
                while (pos < text.Length && IsSymbolChar(text[pos])) { pos++; col++; }
                tokens.Add(new LexToken(line, startCol, col - startCol, TKeyword));
                continue;
            }

            // Number: starts with digit
            if (char.IsDigit(c))
            {
                int startCol = col;
                while (pos < text.Length && IsNumberChar(text[pos])) { pos++; col++; }
                tokens.Add(new LexToken(line, startCol, col - startCol, TNumber));
                nextSymbolType = -1;
                continue;
            }

            // Symbol / identifier
            if (IsSymbolStartChar(c))
            {
                int startCol = col;
                int startPos = pos;
                while (pos < text.Length && IsSymbolChar(text[pos])) { pos++; col++; }
                string sym = text[startPos..pos];
                int len = col - startCol;

                // Negative number: -42, -1.5, etc.
                if (sym.Length > 1 && sym[0] == '-' && char.IsDigit(sym[1]))
                {
                    tokens.Add(new LexToken(line, startCol, len, TNumber));
                    nextSymbolType = -1;
                    continue;
                }

                // Positive number: +42
                if (sym.Length > 1 && sym[0] == '+' && char.IsDigit(sym[1]))
                {
                    tokens.Add(new LexToken(line, startCol, len, TNumber));
                    nextSymbolType = -1;
                    continue;
                }

                // Context-based classification (name after def/ns)
                if (nextSymbolType >= 0)
                {
                    tokens.Add(new LexToken(line, startCol, len, nextSymbolType));
                    nextSymbolType = -1;
                }
                else if (sym is "true" or "false" or "nil")
                {
                    tokens.Add(new LexToken(line, startCol, len, TKeyword));
                }
                else if (sym is "ns" or "in-ns")
                {
                    tokens.Add(new LexToken(line, startCol, len, TMacro));
                    nextSymbolType = TNamespace;
                }
                else if (DefForms.Contains(sym))
                {
                    tokens.Add(new LexToken(line, startCol, len, TMacro));
                    nextSymbolType = FnDefForms.Contains(sym) ? TFunction : TVariable;
                }
                else if (MacroAndSpecialForms.Contains(sym))
                {
                    tokens.Add(new LexToken(line, startCol, len, TMacro));
                }
                // Unclassified symbols: no token (editor default coloring)
                continue;
            }

            // Metadata prefix: ^ — don't reset context
            if (c == '^')
            {
                pos++; col++;
                continue;
            }

            // All other characters (parens, brackets, quotes, etc.)
            if (c is not ('(' or ')' or '[' or ']' or '{' or '}' or '\'' or '`' or '~' or '@'))
            {
                nextSymbolType = -1;
            }
            pos++; col++;

            // Safety: ensure forward progress to prevent infinite loops
            if (pos == prevPos)
            {
                pos++; col++;
            }
        }

        return tokens;
    }

    private static void ReadString(string text, ref int pos, ref int line, ref int col,
        List<LexToken> tokens, int tokenType)
    {
        int startLine = line;
        int startCol = col;
        pos++; col++; // skip opening "

        while (pos < text.Length)
        {
            char c = text[pos];

            if (c == '\\' && pos + 1 < text.Length)
            {
                pos += 2; col += 2;
                continue;
            }

            if (c == '"')
            {
                pos++; col++;
                tokens.Add(new LexToken(
                    line == startLine ? startLine : line,
                    line == startLine ? startCol : 0,
                    line == startLine ? col - startCol : col,
                    tokenType));
                return;
            }

            if (c == '\n')
            {
                // Emit token for current line portion
                tokens.Add(new LexToken(line,
                    line == startLine ? startCol : 0,
                    line == startLine ? col - startCol : col,
                    tokenType));
                line++; col = 0; pos++;
                continue;
            }

            pos++; col++;
        }

        // Unterminated string
        if (col > (line == startLine ? startCol : 0))
        {
            tokens.Add(new LexToken(line,
                line == startLine ? startCol : 0,
                line == startLine ? col - startCol : col,
                tokenType));
        }
    }

    private static char Peek(string text, int pos) =>
        pos < text.Length ? text[pos] : '\0';

    private static bool IsSymbolStartChar(char c) =>
        char.IsLetter(c) || c is '_' or '!' or '?' or '*' or '+' or '-' or '/'
            or '<' or '>' or '=' or '&' or '.' or '%';

    private static bool IsSymbolChar(char c) =>
        char.IsLetterOrDigit(c) || c is '-' or '_' or '!' or '?' or '*' or '+' or '/'
            or '.' or '<' or '>' or '=' or '\'' or '&' or '#' or ':' or '%';

    private static bool IsNumberChar(char c) =>
        char.IsLetterOrDigit(c) || c is '.' or '/' or '_';

    private static bool IsDelimiter(char c) =>
        c is '(' or ')' or '[' or ']' or '{' or '}' or '"' or ';' or ',' or '\\' or ' '
            or '\t' or '\n' or '\r';
}
