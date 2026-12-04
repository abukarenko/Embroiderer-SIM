using System.Text.Json;
using System.Text.Json.Serialization;

namespace EmbroidererSim.Core;

public sealed record EmbroideryProject(VectorArtwork Artwork, ImportOptions Options, string SourcePath, string Units = "auto", string? Gcode = null, int Version = 1)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public static EmbroideryProject Load(string path)
    {
        var project = JsonSerializer.Deserialize<EmbroideryProject>(File.ReadAllText(path), Json) ?? throw new ArgumentException("Пустой проект");
        if (project.Version != 1 || project.Artwork is null || project.Options is null || project.Artwork.Contours is null || project.Artwork.Contours.Count == 0 || string.IsNullOrWhiteSpace(project.SourcePath))
            throw new ArgumentException("Неподдерживаемый или повреждённый проект");
        return project;
    }
    public void Save(string path)
    {
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, Json));
        File.Move(temporary, path, true);
    }
}
