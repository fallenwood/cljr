using System.Reflection;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.TypeSystem;

namespace ClojureLspClr.Services;

public record DecompiledSource(string FilePath, string Source);

public class DecompilationService
{
    private readonly string _cacheDir;
    private readonly Dictionary<string, CSharpDecompiler> _decompilers = new();

    public DecompilationService()
    {
        _cacheDir = Path.Combine(Path.GetTempPath(), "clojure-lsp-clr", "decompiled");
        Directory.CreateDirectory(_cacheDir);
    }

    public DecompiledSource? DecompileType(Type type)
    {
        var assemblyPath = type.Assembly.Location;
        if (string.IsNullOrEmpty(assemblyPath)) return null;

        var typeName = type.FullName;
        if (typeName == null) return null;

        var safeTypeName = typeName.Replace('.', '_').Replace('+', '_').Replace('`', '_');
        var cacheKey = $"{Path.GetFileNameWithoutExtension(assemblyPath)}_{safeTypeName}";
        var filePath = Path.Combine(_cacheDir, $"{cacheKey}.cs");

        if (!File.Exists(filePath))
        {
            try
            {
                var decompiler = GetDecompiler(assemblyPath);
                var fullTypeName = new FullTypeName(typeName);
                var source = decompiler.DecompileTypeAsString(fullTypeName);
                File.WriteAllText(filePath, source);
            }
            catch
            {
                return null;
            }
        }

        return new DecompiledSource(filePath, File.ReadAllText(filePath));
    }

    /// <summary>
    /// Finds the 0-based line number of a member declaration in decompiled source.
    /// </summary>
    public static int FindMemberLine(string source, string memberName)
    {
        var lines = source.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].TrimStart();
            // Match method/constructor/property declarations
            if (trimmed.Contains($" {memberName}(") ||
                trimmed.Contains($" {memberName}<") ||
                trimmed.Contains($" {memberName} ") ||
                trimmed.Contains($" {memberName};") ||
                trimmed.Contains($" {memberName} {{"))
                return i;
        }
        return 0;
    }

    private CSharpDecompiler GetDecompiler(string assemblyPath)
    {
        if (!_decompilers.TryGetValue(assemblyPath, out var decompiler))
        {
            decompiler = new CSharpDecompiler(assemblyPath, new DecompilerSettings
            {
                ThrowOnAssemblyResolveErrors = false
            });
            _decompilers[assemblyPath] = decompiler;
        }
        return decompiler;
    }
}
