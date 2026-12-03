using System.Collections.Concurrent;
using System.Text.Json;

namespace EmbroidererSim.Core;

// A bounded event queue applies backpressure; only replaceable state snapshots are coalesced.
public sealed class FirmwareInbox(int capacity = 4096) : IDisposable
{
    private readonly BlockingCollection<(int Generation, JsonElement Message)> events = new(capacity);
    private readonly CancellationTokenSource stop = new();
    private readonly object stateLock = new();
    private (int Generation, JsonElement Message)? state;
    public int Count => events.Count;
    public void Add(int generation, JsonElement message)
    {
        if (stop.IsCancellationRequested) return;
        if (message.GetProperty("type").GetString() == "state") { lock (stateLock) state = (generation,message); return; }
        try { events.Add((generation,message),stop.Token); }
        catch (OperationCanceledException) { }
    }
    public bool TryTake(out (int Generation, JsonElement Message) item) => events.TryTake(out item);
    public (int Generation, JsonElement Message)? TakeState()
    { lock (stateLock) { var value = state; state = null; return value; } }
    public void Dispose() { stop.Cancel(); lock (stateLock) state = null; while (events.TryTake(out _)) { } }
}
