namespace EmbroidererSim.Core;

public sealed class BoundedJournal(int capacity = 1500, int maxCharacters = 180000)
{
    private readonly Queue<string> lines = new();
    private int characters;
    public int Count => lines.Count;
    public int Revision { get; private set; }
    public void Add(string text)
    {
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            var bounded = line.Length > 1024 ? line[..1024] + "…" : line;
            lines.Enqueue(bounded); characters += bounded.Length + Environment.NewLine.Length;
            while (lines.Count > capacity || characters > maxCharacters)
                characters -= lines.Dequeue().Length + Environment.NewLine.Length;
        }
        Revision++;
    }
    public string Text => string.Join(Environment.NewLine,lines);
}
