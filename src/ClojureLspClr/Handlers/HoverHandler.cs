using ClojureLspClr.Analysis;
using ClojureLspClr.Lsp;
using ClojureLspClr.Services;

namespace ClojureLspClr.Handlers;

public class HoverHandler
{
    private readonly AnalysisService _analysis;
    private readonly DocumentStore _store;
    private readonly InteropResolver _interop;
    private readonly XmlDocProvider _xmlDocs;

    public HoverHandler(AnalysisService analysis, DocumentStore store,
        InteropResolver interop, XmlDocProvider xmlDocs)
    {
        _analysis = analysis;
        _store = store;
        _interop = interop;
        _xmlDocs = xmlDocs;
    }

    public Hover? Handle(HoverParams request)
    {
        var uri = request.TextDocument.Uri;
        var text = _store.GetText(uri);
        if (text == null) return null;

        var symbol = ClojureParser.GetSymbolAtPosition(
            text, request.Position.Line, request.Position.Character);
        if (symbol == null) return null;

        // Check local symbols first
        var analysis = _analysis.GetAnalysis(uri);
        if (analysis != null)
        {
            var localSym = analysis.Symbols.FirstOrDefault(
                s => s.Name == symbol || s.Name == symbol.Split('/').Last());

            if (localSym != null)
            {
                return MakeHover(FormatLocalHover(localSym, analysis.Namespace));
            }
        }

        // Check core symbols
        var coreSym = _analysis.GetCoreSymbols()
            .FirstOrDefault(s => s.Name == symbol);
        if (coreSym != null)
        {
            return MakeHover(FormatCoreHover(coreSym));
        }

        // Check .NET interop
        var interopInfo = _interop.Resolve(symbol);
        if (interopInfo != null)
        {
            var formatted = FormatInteropHover(interopInfo);
            if (formatted != null)
                return MakeHover(formatted);
        }

        return null;
    }

    private static Hover MakeHover(string markdown) => new()
    {
        Contents = new MarkupContent { Kind = "markdown", Value = markdown }
    };

    private string FormatInteropHover(InteropInfo info)
    {
        var lines = new List<string>();

        switch (info.Kind)
        {
            case InteropKind.TypeReference:
            {
                var type = info.Type!;
                var kind = type.IsInterface ? "interface"
                    : type.IsEnum ? "enum"
                    : type.IsValueType ? "struct"
                    : type.IsAbstract && type.IsSealed ? "static class"
                    : type.IsAbstract ? "abstract class"
                    : "class";

                lines.Add($"**{type.FullName}**");
                lines.Add($"*{kind}* — `{type.Assembly.GetName().Name}`");

                var doc = _xmlDocs.GetTypeSummary(type);
                if (doc != null)
                    lines.Add(doc);
                break;
            }

            case InteropKind.StaticMethod or InteropKind.InstanceMethod:
            {
                var methods = info.Methods;
                if (methods == null || methods.Length == 0)
                {
                    lines.Add($"**.{info.MemberName}**");
                    lines.Add("*instance method* — type unknown");
                    break;
                }

                var type = info.Type ?? methods[0].DeclaringType;
                var header = info.Kind == InteropKind.StaticMethod
                    ? $"**{type?.FullName}/{info.MemberName}**"
                    : $"**.{info.MemberName}**";

                if (methods.Length > 1)
                    header += $" *({methods.Length} overloads)*";

                lines.Add(header);

                var signatures = methods.Take(8)
                    .Select(InteropResolver.FormatMethod)
                    .ToList();
                lines.Add($"```csharp\n{string.Join("\n", signatures)}\n```");

                if (methods.Length > 8)
                    lines.Add($"*... and {methods.Length - 8} more overloads*");

                var doc = _xmlDocs.GetMethodSummary(methods[0]);
                if (doc != null)
                    lines.Add(doc);
                break;
            }

            case InteropKind.Constructor:
            {
                var type = info.Type!;
                lines.Add($"**{type.FullName}.** *(constructor)*");

                if (info.Methods != null && info.Methods.Length > 0)
                {
                    var signatures = info.Methods.Take(8)
                        .Select(InteropResolver.FormatMethod)
                        .ToList();
                    lines.Add($"```csharp\n{string.Join("\n", signatures)}\n```");
                }

                var doc = _xmlDocs.GetTypeSummary(type);
                if (doc != null)
                    lines.Add(doc);
                break;
            }

            case InteropKind.StaticProperty:
            {
                var prop = info.Property!;
                var type = info.Type!;
                var accessors = new List<string>();
                if (prop.CanRead) accessors.Add("get");
                if (prop.CanWrite) accessors.Add("set");

                lines.Add($"**{type.FullName}/{info.MemberName}**");
                lines.Add($"```csharp\nstatic {InteropResolver.FormatTypeName(prop.PropertyType)} {prop.Name} {{ {string.Join("; ", accessors)}; }}\n```");

                var doc = _xmlDocs.GetPropertySummary(prop);
                if (doc != null)
                    lines.Add(doc);
                break;
            }

            case InteropKind.StaticField:
            {
                var field = info.Field!;
                var type = info.Type!;
                var modifier = field.IsLiteral ? "const" : "static readonly";

                lines.Add($"**{type.FullName}/{info.MemberName}**");
                lines.Add($"```csharp\n{modifier} {InteropResolver.FormatTypeName(field.FieldType)} {field.Name}\n```");

                var doc = _xmlDocs.GetFieldSummary(field);
                if (doc != null)
                    lines.Add(doc);
                break;
            }
        }

        return lines.Count > 0 ? string.Join("\n\n", lines) : null!;
    }

    private static string FormatLocalHover(SymbolInfo sym, string? ns)
    {
        var lines = new List<string>();

        var qualifiedName = ns != null ? $"{ns}/{sym.Name}" : sym.Name;
        lines.Add($"**{qualifiedName}**");
        lines.Add($"*{sym.Kind.ToString().ToLowerInvariant()}*");

        if (sym.Arglists != null)
            lines.Add($"```clojure\n{sym.Arglists}\n```");

        if (sym.Docstring != null)
            lines.Add(sym.Docstring);

        return string.Join("\n\n", lines);
    }

    private static string FormatCoreHover(CoreSymbolInfo sym)
    {
        var lines = new List<string>();

        lines.Add($"**clojure.core/{sym.Name}**");

        if (sym.IsMacro)
            lines.Add("*macro*");

        if (sym.Arglists != null)
            lines.Add($"```clojure\n{sym.Arglists}\n```");

        if (sym.Docstring != null)
            lines.Add(sym.Docstring);

        return string.Join("\n\n", lines);
    }
}
