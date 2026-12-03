using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace EmbroidererSim.Core;

public sealed class FirmwareSession : IDisposable
{
    private Process? process;
    private readonly SemaphoreSlim sendGate = new(1);
    private bool disposed;
    public event Action<JsonElement>? Message;
    public event Action<string>? Diagnostic;
    public bool IsConnected => process is { HasExited: false };

    public void Start(string root, string variant)
    {
        if (process is not null) throw new InvalidOperationException("Симулятор уже запущен");
        var python = PythonRuntime.Resolve(root);
        var start = new ProcessStartInfo(python)
        {
            WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        start.Environment["PYTHONUTF8"] = "1";
        start.ArgumentList.Add("-u");
        start.ArgumentList.Add(Path.Combine(root, "engine", "worker.py"));
        start.ArgumentList.Add("--root"); start.ArgumentList.Add(root);
        start.ArgumentList.Add("--variant"); start.ArgumentList.Add(variant);
        process = new Process { StartInfo = start, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null || disposed) return;
            try { using var doc = JsonDocument.Parse(e.Data); Message?.Invoke(doc.RootElement.Clone()); }
            catch (JsonException) { Diagnostic?.Invoke(e.Data); }
        };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null && !disposed) Diagnostic?.Invoke(e.Data); };
        process.Exited += (_, _) => { if (!disposed) Diagnostic?.Invoke("Процесс симуляции завершён"); };
        process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine();
    }

    public async Task Send(object command)
    {
        await sendGate.WaitAsync();
        try
        {
            if (!IsConnected || disposed) throw new IOException("Процесс симуляции не запущен");
            await process!.StandardInput.WriteLineAsync(JsonSerializer.Serialize(command));
            await process.StandardInput.FlushAsync();
        }
        finally { sendGate.Release(); }
    }

    public void Dispose()
    {
        disposed = true;
        if (process is null) return;
        try
        {
            if (!process.HasExited)
            {
                process.StandardInput.WriteLine("{\"op\":\"quit\"}");
                process.StandardInput.Flush();
                if (!process.WaitForExit(1500)) process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        process.Dispose();
    }
}
