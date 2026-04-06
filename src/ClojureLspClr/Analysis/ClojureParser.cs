using clojure.clr.api;
using clojure.lang;

namespace ClojureLspClr.Analysis;

public class ClojureParser
{
    private static readonly object EofSentinel = new();
    private readonly IFn _readFn;
    private readonly Keyword _lineKw;
    private readonly Keyword _colKw;

    public ClojureParser()
    {
        _readFn = Clojure.var("clojure.core", "read");
        _lineKw = Keyword.intern(null, "line");
        _colKw = Keyword.intern(null, "column");
    }

    public DocumentAnalysis Parse(string sourceText, string uri)
    {
        var diagnostics = new List<DiagnosticInfo>();
        var symbols = new List<SymbolInfo>();
        var requires = new List<NamespaceRequire>();
        string? nsName = null;

        try
        {
            var stringReader = new StringReader(sourceText);
            var reader = new LineNumberingTextReader(stringReader);

            while (true)
            {
                try
                {
                    var form = _readFn.invoke(reader, false, EofSentinel);
                    if (ReferenceEquals(form, EofSentinel)) break;
                    if (form == null) continue;

                    ProcessForm(form, symbols, requires, ref nsName);
                }
                catch (Exception ex)
                {
                    int line = Math.Max(0, reader.LineNumber - 1);
                    diagnostics.Add(new DiagnosticInfo(
                        CleanMessage(ex.Message), line, 0, ClojureDiagnosticSeverity.Error));
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add(new DiagnosticInfo(
                $"Parser error: {CleanMessage(ex.Message)}",
                0, 0, ClojureDiagnosticSeverity.Error));
        }

        return new DocumentAnalysis(uri, symbols, diagnostics, nsName, requires);
    }

    private void ProcessForm(object form, List<SymbolInfo> symbols, List<NamespaceRequire> requires, ref string? nsName)
    {
        var seq = RT.seq(form);
        if (seq == null) return;

        var first = seq.first();
        if (first is not Symbol sym) return;

        int line = 0, col = 0;
        if (form is IMeta metaObj)
        {
            var m = metaObj.meta();
            if (m != null)
            {
                var lineVal = m.valAt(_lineKw);
                var colVal = m.valAt(_colKw);
                if (lineVal != null) line = Convert.ToInt32(lineVal) - 1;
                if (colVal != null) col = Convert.ToInt32(colVal) - 1;
            }
        }

        switch (sym.Name)
        {
            case "ns":
                ProcessNs(seq, symbols, requires, ref nsName, line, col);
                break;
            case "def":
            case "defonce":
                ProcessDef(seq, symbols, nsName, line, col, ClojureSymbolKind.Variable);
                break;
            case "defn":
            case "defn-":
                ProcessDef(seq, symbols, nsName, line, col, ClojureSymbolKind.Function);
                break;
            case "defmacro":
                ProcessDef(seq, symbols, nsName, line, col, ClojureSymbolKind.Macro);
                break;
            case "defmulti":
                ProcessDef(seq, symbols, nsName, line, col, ClojureSymbolKind.MultiMethod);
                break;
            case "defprotocol":
                ProcessDef(seq, symbols, nsName, line, col, ClojureSymbolKind.Protocol);
                break;
            case "defrecord":
                ProcessDef(seq, symbols, nsName, line, col, ClojureSymbolKind.Record);
                break;
            case "deftype":
                ProcessDef(seq, symbols, nsName, line, col, ClojureSymbolKind.Type);
                break;
        }
    }

    private static void ProcessNs(ISeq seq, List<SymbolInfo> symbols, List<NamespaceRequire> requires,
        ref string? nsName, int line, int col)
    {
        var second = seq.next()?.first();
        if (second is Symbol nsSym)
        {
            nsName = nsSym.ToString();
            string? doc = null;
            var rest = seq.next()?.next();

            // Check if third element is a docstring
            if (rest != null)
            {
                var third = rest.first();
                if (third is string docStr)
                {
                    doc = docStr;
                    rest = rest.next();
                }
            }

            symbols.Add(new SymbolInfo(nsSym.ToString(), null, ClojureSymbolKind.Namespace, line, col, doc, null));

            // Parse (:require ...), (:use ...) clauses
            while (rest != null)
            {
                var clause = rest.first();
                rest = rest.next();

                var clauseSeq = RT.seq(clause);
                if (clauseSeq == null) continue;

                var head = clauseSeq.first();
                if (head is Keyword kw && kw.Name == "require")
                {
                    ParseRequireClauses(clauseSeq.next(), requires);
                }
            }
        }
    }

    private static void ParseRequireClauses(ISeq? clauses, List<NamespaceRequire> requires)
    {
        while (clauses != null)
        {
            var item = clauses.first();
            clauses = clauses.next();

            if (item is Symbol reqSym)
            {
                // (:require some.namespace)
                requires.Add(new NamespaceRequire(reqSym.ToString(), null, Array.Empty<string>()));
            }
            else if (item is IPersistentVector vec && vec.count() >= 1)
            {
                // (:require [some.namespace ...options...])
                ParseRequireVector(vec, requires);
            }
        }
    }

    private static void ParseRequireVector(IPersistentVector vec, List<NamespaceRequire> requires)
    {
        if (vec.count() < 1) return;
        var first = vec.nth(0);
        if (first is not Symbol nsSym) return;

        string nsName = nsSym.ToString();
        string? alias = null;
        var refers = new List<string>();

        int i = 1;
        while (i < vec.count())
        {
            var element = vec.nth(i);
            if (element is Keyword kw)
            {
                if (kw.Name == "as" && i + 1 < vec.count())
                {
                    var aliasSym = vec.nth(i + 1);
                    if (aliasSym is Symbol a)
                        alias = a.Name;
                    i += 2;
                }
                else if (kw.Name == "refer" && i + 1 < vec.count())
                {
                    var referVal = vec.nth(i + 1);
                    if (referVal is Keyword refKw && refKw.Name == "all")
                    {
                        // :refer :all — represented as empty refers with a special marker
                        // We'll use a single "*" to indicate :refer :all
                        refers.Add("*");
                    }
                    else if (referVal is IPersistentVector referVec)
                    {
                        for (int j = 0; j < referVec.count(); j++)
                        {
                            if (referVec.nth(j) is Symbol s)
                                refers.Add(s.Name);
                        }
                    }
                    i += 2;
                }
                else
                {
                    i++;
                }
            }
            else
            {
                i++;
            }
        }

        requires.Add(new NamespaceRequire(nsName, alias, refers));
    }

    private static void ProcessDef(ISeq seq, List<SymbolInfo> symbols, string? nsName,
        int line, int col, ClojureSymbolKind kind)
    {
        var nameForm = seq.next()?.first();
        if (nameForm is not Symbol nameSym) return;

        string? docstring = null;
        string? arglists = null;

        var rest = seq.next()?.next();
        if (rest != null)
        {
            var third = rest.first();
            if (third is string doc)
            {
                docstring = doc;
                var fourth = rest.next()?.first();
                if (fourth is IPersistentVector v)
                    arglists = v.ToString();
            }
            else if (third is IPersistentVector v)
            {
                arglists = v.ToString();
            }
        }

        if (nameForm is IMeta nameMeta)
        {
            var meta = nameMeta.meta();
            if (meta != null)
            {
                docstring ??= meta.valAt(Keyword.intern(null, "doc")) as string;
            }
        }

        symbols.Add(new SymbolInfo(nameSym.Name, nsName, kind, line, col, docstring, arglists));
    }

    public List<CoreSymbolInfo> GetCoreSymbols()
    {
        var results = new List<CoreSymbolInfo>();

        try
        {
            var nsPublics = Clojure.var("clojure.core", "ns-publics");
            var theNs = Clojure.var("clojure.core", "the-ns");
            var coreNs = theNs.invoke(Symbol.intern("clojure.core"));
            var publics = nsPublics.invoke(coreNs);

            for (var s = RT.seq(publics); s != null; s = s.next())
            {
                if (s.first() is not IMapEntry entry) continue;

                var entrySym = entry.key() as Symbol;
                var v = entry.val() as Var;
                if (entrySym == null || v == null) continue;

                string? doc = null;
                string? arglistStr = null;
                bool isMacro = false;

                var meta = v.meta();
                if (meta != null)
                {
                    doc = meta.valAt(Keyword.intern(null, "doc")) as string;
                    var arglistsVal = meta.valAt(Keyword.intern(null, "arglists"));
                    if (arglistsVal != null) arglistStr = arglistsVal.ToString();
                    var macroVal = meta.valAt(Keyword.intern(null, "macro"));
                    if (macroVal != null) isMacro = RT.booleanCast(macroVal);
                }

                results.Add(new CoreSymbolInfo(entrySym.Name, doc, arglistStr, isMacro));
            }
        }
        catch
        {
            // If core symbol loading fails, return empty list
        }

        return results;
    }

    private static string CleanMessage(string message)
    {
        var idx = message.IndexOf(" at clojure.", StringComparison.Ordinal);
        return idx > 0 ? message[..idx] : message;
    }

    public static string? GetSymbolAtPosition(string text, int line, int character)
    {
        var lines = text.Split('\n');
        if (line < 0 || line >= lines.Length) return null;

        var lineText = lines[line].TrimEnd('\r');
        if (character < 0 || character >= lineText.Length) return null;

        if (!IsSymbolChar(lineText[character])) return null;

        int start = character;
        int end = character;

        while (start > 0 && IsSymbolChar(lineText[start - 1]))
            start--;
        while (end < lineText.Length && IsSymbolChar(lineText[end]))
            end++;

        if (start == end) return null;
        return lineText[start..end];
    }

    private static bool IsSymbolChar(char c) =>
        char.IsLetterOrDigit(c) || c is '-' or '_' or '!' or '?' or '*' or '+' or '/'
            or '.' or '<' or '>' or '=' or '\'' or '&' or '#';
}
