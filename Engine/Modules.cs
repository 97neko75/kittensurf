using System.Text.Json;
namespace Kit;
static class PageModuleLoader
{
    internal const int MaxModule = 4_000_000;
    internal const int MaxGraph = 8_000_000;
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
                using var vm = new QuickEngine();
                string graph = vm.Evaluate(code,key,2).ToString();
                result[key] = JsonSerializer.Deserialize<Dictionary<string,bool>>(graph)!.Keys.Take(128).ToArray();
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
