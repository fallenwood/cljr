using System.Reflection;
using System.Xml.Linq;

namespace ClojureLspClr.Services;

public class XmlDocProvider
{
    private readonly Dictionary<string, XDocument?> _cache = new();

    public string? GetTypeSummary(Type type)
    {
        var doc = LoadDoc(type.Assembly);
        return doc != null ? GetMemberDoc(doc, $"T:{type.FullName}") : null;
    }

    public string? GetMethodSummary(MethodBase method)
    {
        var doc = LoadDoc(method.DeclaringType!.Assembly);
        return doc != null ? GetMemberDoc(doc, GetMethodXmlName(method)) : null;
    }

    public string? GetPropertySummary(PropertyInfo property)
    {
        var doc = LoadDoc(property.DeclaringType!.Assembly);
        return doc != null ? GetMemberDoc(doc, $"P:{property.DeclaringType.FullName}.{property.Name}") : null;
    }

    public string? GetFieldSummary(FieldInfo field)
    {
        var doc = LoadDoc(field.DeclaringType!.Assembly);
        return doc != null ? GetMemberDoc(doc, $"F:{field.DeclaringType.FullName}.{field.Name}") : null;
    }

    private static string? GetMemberDoc(XDocument doc, string memberName)
    {
        var member = doc.Descendants("member")
            .FirstOrDefault(m => m.Attribute("name")?.Value == memberName);
        if (member == null) return null;

        var summary = member.Element("summary");
        if (summary == null) return null;

        return CleanXmlText(summary);
    }

    private static string CleanXmlText(XElement element)
    {
        // Handle <see cref="T:System.String"/> and similar inline elements
        var parts = new List<string>();
        foreach (var node in element.Nodes())
        {
            if (node is XText text)
            {
                parts.Add(text.Value);
            }
            else if (node is XElement el)
            {
                var cref = el.Attribute("cref")?.Value;
                if (cref != null)
                {
                    // Strip prefix (T:, M:, P:, etc.) and namespace for readability
                    var name = cref.Length > 2 ? cref[2..] : cref;
                    var lastDot = name.LastIndexOf('.');
                    parts.Add(lastDot > 0 ? $"`{name[(lastDot + 1)..]}`" : $"`{name}`");
                }
                else
                {
                    parts.Add(el.Value);
                }
            }
        }

        return string.Join("", parts)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .Aggregate("", (a, b) => a.Length == 0 ? b : $"{a} {b}");
    }

    private static string GetMethodXmlName(MethodBase method)
    {
        var typeName = method.DeclaringType!.FullName?.Replace('+', '.');
        var methodName = method is ConstructorInfo ? "#ctor" : method.Name;

        var @params = method.GetParameters();
        if (@params.Length == 0)
            return $"M:{typeName}.{methodName}";

        var paramTypes = string.Join(",", @params.Select(p => FormatXmlTypeName(p.ParameterType)));
        return $"M:{typeName}.{methodName}({paramTypes})";
    }

    private static string FormatXmlTypeName(Type type)
    {
        if (type.IsByRef)
            return FormatXmlTypeName(type.GetElementType()!) + "@";
        if (type.IsArray)
            return FormatXmlTypeName(type.GetElementType()!) + "[]";
        if (type.IsGenericType)
        {
            var name = type.GetGenericTypeDefinition().FullName?.Replace('+', '.');
            var tick = name?.IndexOf('`') ?? -1;
            if (tick > 0) name = name![..tick];
            var args = string.Join(",", type.GetGenericArguments().Select(FormatXmlTypeName));
            return $"{name}{{{args}}}";
        }
        return (type.FullName ?? type.Name).Replace('+', '.');
    }

    private XDocument? LoadDoc(Assembly assembly)
    {
        var location = assembly.Location;
        if (string.IsNullOrEmpty(location)) return null;

        if (_cache.TryGetValue(location, out var cached))
            return cached;

        XDocument? doc = null;

        // Try next to the assembly
        var xmlPath = Path.ChangeExtension(location, ".xml");
        if (File.Exists(xmlPath))
        {
            doc = TryLoad(xmlPath);
        }

        // Try the ref pack (for .NET runtime assemblies)
        if (doc == null)
        {
            doc = TryLoadFromRefPack(assembly);
        }

        _cache[location] = doc;
        return doc;
    }

    private static XDocument? TryLoadFromRefPack(Assembly assembly)
    {
        try
        {
            // Derive the ref pack path from the runtime version
            var dotnetRoot = Path.GetDirectoryName(Path.GetDirectoryName(
                Path.GetDirectoryName(typeof(object).Assembly.Location)));
            if (dotnetRoot == null) return null;

            // Go up from shared/Microsoft.NETCore.App/<ver>/ to dotnet root
            var packsRoot = Path.Combine(dotnetRoot, "..", "..", "packs");
            if (!Directory.Exists(packsRoot)) return null;

            var appRefDir = Path.Combine(packsRoot, "Microsoft.NETCore.App.Ref");
            if (!Directory.Exists(appRefDir)) return null;

            var asmName = assembly.GetName().Name + ".xml";
            foreach (var versionDir in Directory.GetDirectories(appRefDir).OrderDescending())
            {
                foreach (var refDir in Directory.GetDirectories(versionDir, "ref"))
                {
                    foreach (var tfmDir in Directory.GetDirectories(refDir))
                    {
                        var candidate = Path.Combine(tfmDir, asmName);
                        if (File.Exists(candidate))
                            return TryLoad(candidate);
                    }
                }
            }
        }
        catch { /* ignore ref pack search errors */ }

        return null;
    }

    private static XDocument? TryLoad(string path)
    {
        try { return XDocument.Load(path); }
        catch { return null; }
    }
}
