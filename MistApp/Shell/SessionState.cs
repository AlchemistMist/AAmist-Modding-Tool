// Author: AAmistAI
using System.IO;
using System.Text.Json;
using System.Xml.Serialization;
using AvalonDock.Core;
using AvalonDock.Core.Serialization.Dto;
using MistCore.DataWindow;

namespace MistApp.Shell;

public sealed record SessionState(
    string LayoutXml, List<InstanceInfo> Instances,
    double Left, double Top, double Width, double Height, bool Maximized,
    Dictionary<string, string>? ContentStates = null)
{
    public static SessionState? Load(string path)
        => File.Exists(path)
            ? JsonSerializer.Deserialize<SessionState>(File.ReadAllText(path))
            : null;

    public void Save(string path)
    {
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this));
        File.Move(temporary, path, overwrite: true);
    }
}

// AvalonDock v5 exposes a DTO serializer base rather than XmlLayoutSerializer.
public sealed class SessionLayoutSerializer : LayoutSerializerBase
{
    private static readonly XmlSerializer Serializer = new(typeof(LayoutRootDto));

    public SessionLayoutSerializer(IDockingManager manager) : base(manager) { }

    protected override void SerializeCore(Stream stream, LayoutRootDto dto)
        => Serializer.Serialize(stream, dto);

    protected override LayoutRootDto? DeserializeCore(Stream stream)
        => Serializer.Deserialize(stream) as LayoutRootDto;
}
