using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace EmbroidererSim.Core;

public static class PythonRuntime
{
    public static string Resolve(string root)
    {
        var environment = Environment.GetEnvironmentVariable("EMBROIDERER_PYTHON");
        if (!string.IsNullOrWhiteSpace(environment)) return environment;
        var bundled = Path.Combine(root, "runtime", "python.exe");
        if (File.Exists(bundled)) return bundled;
        var config = Path.Combine(root, "runtime.json");
        if (File.Exists(config))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(config));
            var value = document.RootElement.GetProperty("python").GetString();
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        var local = Path.Combine(root, ".venv", "Scripts", "python.exe");
        return File.Exists(local) ? local : "python";
    }
}

public static class DxfReader
{
    public static async Task<VectorArtwork> Read(string root, string file, string units = "auto", double tolerance = 0.01, CancellationToken cancellation = default)
    {
        var start = new ProcessStartInfo(PythonRuntime.Resolve(root))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = root
        };
        start.Environment["PYTHONUTF8"] = "1";
        foreach (var argument in new[] { "-u", Path.Combine(root, "engine", "dxf_reader.py"), file,
                     "--units", units, "--tolerance", tolerance.ToString("G17", CultureInfo.InvariantCulture) }) start.ArgumentList.Add(argument);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        using var process = Process.Start(start) ?? throw new IOException("Не удалось запустить чтение DXF");
        var outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var errorsTask = process.StandardError.ReadToEndAsync(timeout.Token);
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw new IOException("Чтение DXF отменено или превысило 90 секунд");
        }
        var output = await outputTask; var errors = await errorsTask;
        if (string.IsNullOrWhiteSpace(output)) throw new IOException("Не удалось прочитать DXF. " + errors.Trim());
        using var json = JsonDocument.Parse(output);
        var data = json.RootElement;
        if (data.TryGetProperty("error", out var error)) throw new IOException(error.GetString());
        if (process.ExitCode != 0) throw new IOException("Ошибка импорта DXF: " + errors.Trim());
        var contours = data.GetProperty("paths").EnumerateArray().Select(path => new VectorContour(
            path.GetProperty("points").EnumerateArray().Select(p => new PointMm(p[0].GetDouble(), p[1].GetDouble())).ToList(),
            path.GetProperty("layer").GetString() ?? "0", path.GetProperty("closed").GetBoolean(),
            path.TryGetProperty("fillRgb", out var fill) && fill.ValueKind == JsonValueKind.Number ? fill.GetInt32() : null,
            path.TryGetProperty("outlineRgb", out var outline) && outline.ValueKind == JsonValueKind.Number ? outline.GetInt32() : null)).ToList();
        var warnings = data.GetProperty("warnings").EnumerateArray().Select(w => w.GetString() ?? "").ToList();
        return new(contours, warnings, data.GetProperty("unitsName").GetString() ?? "");
    }
}
