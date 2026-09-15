// ToolElement.cs - Author: AAmistAI
namespace MistCore.Tools;

/// <summary>
/// Base type for declarative UI elements a tool exposes.
/// The WPF shell maps each concrete type to a control. No WPF types here.
/// </summary>
public abstract record ToolElement;

/// <summary>Read-only label text.</summary>
public sealed record LabelElement(string Text) : ToolElement;

/// <summary>Single-line text input.</summary>
public sealed record TextInput(string Id, string Label, bool Required = false, string? Default = null) : ToolElement;

/// <summary>File or folder path input with a browse button on the shell side.</summary>
public sealed record PathInput(string Id, string Label, PathKind Kind, bool Required = false, string? Default = null) : ToolElement;

/// <summary>Static image displayed from a file path.</summary>
public sealed record ImageElement(string ImagePath) : ToolElement;

/// <summary>Clickable button that triggers <see cref="ITool.OnButtonAsync"/>.</summary>
public sealed record ButtonElement(string Id, string Text) : ToolElement;

/// <summary>Whether a <see cref="PathInput"/> picks a file or a folder.</summary>
public enum PathKind
{
    File,
    Folder,

    /// <summary>
    /// Save target - the file may not exist yet. The shell maps this to a
    /// SaveFileDialog instead of an OpenFileDialog.
    /// </summary>
    SaveFile,
}
