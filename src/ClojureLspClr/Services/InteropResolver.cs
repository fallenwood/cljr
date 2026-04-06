using System.Reflection;

namespace ClojureLspClr.Services;

public enum InteropKind
{
    StaticMethod,
    InstanceMethod,
    StaticProperty,
    StaticField,
    Constructor,
    TypeReference
}

public class InteropInfo
{
    public Type? Type { get; }
    public string? MemberName { get; }
    public MethodBase[]? Methods { get; }
    public InteropKind Kind { get; }
    public PropertyInfo? Property { get; init; }
    public FieldInfo? Field { get; init; }

    public InteropInfo(Type? type, string? memberName, MethodBase[]? methods, InteropKind kind)
    {
        Type = type;
        MemberName = memberName;
        Methods = methods;
        Kind = kind;
    }
}

public class InteropResolver
{
    private static readonly string[] CommonNamespaces =
    [
        "System", "System.Collections.Generic", "System.Collections",
        "System.IO", "System.Text", "System.Linq",
        "System.Text.RegularExpressions",
        "System.Threading", "System.Threading.Tasks"
    ];

    private readonly Dictionary<string, Type?> _typeCache = new();

    public Type? ResolveType(string name)
    {
        if (name.EndsWith('.'))
            name = name[..^1];

        if (_typeCache.TryGetValue(name, out var cached))
            return cached;

        var type = ResolveTypeCore(name);
        _typeCache[name] = type;
        return type;
    }

    private static Type? ResolveTypeCore(string name)
    {
        var type = Type.GetType(name);
        if (type != null) return type;

        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (asm.IsDynamic) continue;
            try
            {
                type = asm.GetType(name, throwOnError: false);
                if (type != null) return type;
            }
            catch { /* ignore resolution errors */ }
        }

        foreach (var ns in CommonNamespaces)
        {
            var qualified = $"{ns}.{name}";
            type = Type.GetType(qualified);
            if (type != null) return type;

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.IsDynamic) continue;
                try
                {
                    type = asm.GetType(qualified, throwOnError: false);
                    if (type != null) return type;
                }
                catch { /* ignore resolution errors */ }
            }
        }

        return null;
    }

    public InteropInfo? Resolve(string symbol)
    {
        // Static member: Type/Member
        int slashIdx = symbol.IndexOf('/');
        if (slashIdx > 0)
        {
            var typeName = symbol[..slashIdx];
            var memberName = symbol[(slashIdx + 1)..];
            var type = ResolveType(typeName);
            if (type == null) return null;

            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                .Where(m => m.Name == memberName).Cast<MethodBase>().ToArray();
            if (methods.Length > 0)
                return new InteropInfo(type, memberName, methods, InteropKind.StaticMethod);

            var prop = type.GetProperty(memberName, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            if (prop != null)
                return new InteropInfo(type, memberName, null, InteropKind.StaticProperty) { Property = prop };

            var field = type.GetField(memberName, BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            if (field != null)
                return new InteropInfo(type, memberName, null, InteropKind.StaticField) { Field = field };

            return null;
        }

        // Instance method/property: .Member
        if (symbol.StartsWith('.') && symbol.Length > 1)
        {
            var memberName = symbol[1..];
            // Search common types for matching instance members
            var matchingMethods = new List<MethodBase>();
            Type? bestType = null;

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.IsDynamic) continue;
                try
                {
                    foreach (var type in asm.GetExportedTypes())
                    {
                        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                            .Where(m => m.Name == memberName).ToArray();
                        if (methods.Length > 0 && bestType == null)
                        {
                            bestType = type;
                            matchingMethods.AddRange(methods);
                            if (matchingMethods.Count >= 20) break;
                        }
                    }
                }
                catch { /* ignore */ }
                if (matchingMethods.Count >= 20) break;
            }

            if (matchingMethods.Count > 0)
                return new InteropInfo(bestType, memberName, matchingMethods.ToArray(), InteropKind.InstanceMethod);

            return new InteropInfo(null, memberName, null, InteropKind.InstanceMethod);
        }

        // Constructor: Type.
        if (symbol.EndsWith('.'))
        {
            var type = ResolveType(symbol[..^1]);
            if (type == null) return null;
            return new InteropInfo(type, ".ctor", type.GetConstructors(), InteropKind.Constructor);
        }

        // Type reference
        var resolved = ResolveType(symbol);
        if (resolved != null)
            return new InteropInfo(resolved, null, null, InteropKind.TypeReference);

        return null;
    }

    // --- Formatting helpers ---

    public static string FormatTypeName(Type type)
    {
        if (type == typeof(void)) return "void";
        if (type == typeof(bool)) return "bool";
        if (type == typeof(byte)) return "byte";
        if (type == typeof(sbyte)) return "sbyte";
        if (type == typeof(char)) return "char";
        if (type == typeof(short)) return "short";
        if (type == typeof(ushort)) return "ushort";
        if (type == typeof(int)) return "int";
        if (type == typeof(uint)) return "uint";
        if (type == typeof(long)) return "long";
        if (type == typeof(ulong)) return "ulong";
        if (type == typeof(float)) return "float";
        if (type == typeof(double)) return "double";
        if (type == typeof(decimal)) return "decimal";
        if (type == typeof(string)) return "string";
        if (type == typeof(object)) return "object";
        if (type.IsArray) return $"{FormatTypeName(type.GetElementType()!)}[]";
        if (type.IsByRef) return $"ref {FormatTypeName(type.GetElementType()!)}";
        if (type.IsGenericType)
        {
            var name = type.Name;
            var tick = name.IndexOf('`');
            if (tick > 0) name = name[..tick];
            var args = string.Join(", ", type.GetGenericArguments().Select(FormatTypeName));
            return $"{name}<{args}>";
        }
        return type.Name;
    }

    public static string FormatMethod(MethodBase method)
    {
        var sb = new System.Text.StringBuilder();

        if (method is MethodInfo mi)
        {
            if (mi.IsStatic) sb.Append("static ");
            sb.Append(FormatTypeName(mi.ReturnType));
            sb.Append(' ');
            sb.Append(mi.Name);
        }
        else if (method is ConstructorInfo ci)
        {
            sb.Append(ci.DeclaringType?.Name ?? "ctor");
        }

        if (method.IsGenericMethod)
        {
            var args = method.GetGenericArguments();
            sb.Append('<');
            sb.Append(string.Join(", ", args.Select(a => a.Name)));
            sb.Append('>');
        }

        sb.Append('(');
        var parameters = method.GetParameters();
        for (int i = 0; i < parameters.Length; i++)
        {
            if (i > 0) sb.Append(", ");
            var p = parameters[i];
            if (p.IsOut) sb.Append("out ");
            else if (p.ParameterType.IsByRef) sb.Append("ref ");
            if (p.IsDefined(typeof(ParamArrayAttribute))) sb.Append("params ");
            sb.Append(FormatTypeName(p.ParameterType));
            sb.Append(' ');
            sb.Append(p.Name);
        }
        sb.Append(')');

        return sb.ToString();
    }
}
