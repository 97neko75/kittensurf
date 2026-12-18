using System.Text.Json;
using Acornima;
using Acornima.Ast;
using Jint.Runtime.Modules;

namespace Kit;

// The script process can only read modules already supplied by the broker.
sealed class PageModuleLoader(Dictionary<string, string> sources) : ModuleLoader
{
    internal const int MaxModule = 4_000_000;
    internal const int MaxGraph = 8_000_000;
    const string MissingPrefix = "kit-missing:///";
    public override ResolvedSpecifier Resolve(string? referencingModuleLocation, ModuleRequest request)
    {
        string spec = request.Specifier;
        Uri? uri;
        if (spec.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(spec, UriKind.Absolute, out uri) ||
            (spec.StartsWith("./", StringComparison.Ordinal) || spec.StartsWith("../", StringComparison.Ordinal) || spec.StartsWith('/')) &&
            Uri.TryCreate(referencingModuleLocation, UriKind.Absolute, out var parent) && Uri.TryCreate(parent, spec, out uri))
            return new(request, uri!.AbsoluteUri, uri, SpecifierType.RelativeOrAbsolute);
        // Resolve an unmapped bare specifier to a module that fails in JS.
        // Dynamic import then rejects its promise and execution can continue.
        var missing = new Uri(MissingPrefix + Uri.EscapeDataString(spec));
        return new(request, missing.AbsoluteUri, missing, SpecifierType.RelativeOrAbsolute);
    }
    protected override string LoadModuleContents(Jint.Engine engine, ResolvedSpecifier resolved) =>
        sources.TryGetValue(resolved.Key, out var code) ? code : resolved.Key.StartsWith(MissingPrefix, StringComparison.Ordinal)
            ? "throw new TypeError('Unresolved module specifier');" : "throw new TypeError('Module not loaded');";
}

public static class ModuleScan
{
    // Parsing untrusted module source takes place in the parser worker.
    public static byte[] Scan(byte[] input)
    {
        var sources = JsonSerializer.Deserialize<Dictionary<string, string>>(input) ?? [];
        Dictionary<string, string[]> result = [];
        foreach (var (key, code) in sources.Take(48))
        {
            if (code.Length > PageModuleLoader.MaxModule) continue;
            try
            {
                var ast = new Parser().ParseModule(code, key);
                result[key] = ast.Body.Select(statement => statement switch
                {
                    ImportDeclaration i => i.Source.Value as string,
                    ExportNamedDeclaration e => e.Source?.Value as string,
                    ExportAllDeclaration e => e.Source.Value as string,
                    _ => null
                }).Where(s => s != null).Select(s => s!).Distinct().Take(128).ToArray();
            }
            catch (Exception) { result[key] = []; }
        }
        return JsonSerializer.SerializeToUtf8Bytes(result);
    }
}
public static partial class Worker
{
    public static async Task<Dictionary<string, string[]>> ScanModules(Dictionary<string, string> sources, CancellationToken ct)
    {
        byte[] input = JsonSerializer.SerializeToUtf8Bytes(sources, new JsonSerializerOptions
        { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        if (input.Length > 12000000) throw new InvalidDataException("模块过大");
        byte[] output = await Exchange(input, "--module-scan-worker", ct);
        return JsonSerializer.Deserialize<Dictionary<string, string[]>>(output) ?? [];
    }
}
