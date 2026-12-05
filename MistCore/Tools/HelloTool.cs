// HelloTool.cs - Author: AAmistAI
using MistCore.Localisation;

namespace MistCore.Tools;

/// <summary>
/// Sample tool proving the tool pipeline end to end.
/// Greets the user and writes a timestamped log file.
/// </summary>
public class HelloTool : ITool
{
    public string MenuPath => "Sample/Hello";

    public IReadOnlyList<ToolElement> Elements { get; } = new ToolElement[]
    {
        new LabelElement(UiText.Get("Tooling.HelloToolDescription")),
        new TextInput("name", UiText.Get("Tooling.HelloNameFieldLabel"), Required: true),
        new PathInput("output_folder", UiText.Get("Tooling.HelloOutputFolderFieldLabel"), PathKind.Folder, Required: true),
        new ButtonElement("run", UiText.Get("Tooling.HelloRunButton")),
    };

    public async Task<ToolResult> OnButtonAsync(
        string buttonId,
        IReadOnlyDictionary<string, string> values,
        IProgress<string> log)
    {
        if (buttonId != "run")
            return ToolResult.Fail(UiText.Format("Tooling.UnknownToolButton", buttonId));

        // Belt-and-braces validation even though the shell checks Required.
        if (!values.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name))
            return ToolResult.Fail(UiText.Format("Tooling.MissingRequiredToolInput", "name"));

        if (!values.TryGetValue("output_folder", out var outputFolder) || string.IsNullOrWhiteSpace(outputFolder))
            return ToolResult.Fail(UiText.Format("Tooling.MissingRequiredToolInput", "output_folder"));

        var startTime = DateTime.Now;
        log.Report(UiText.Format("Tooling.HelloProgressStarted", startTime));
        log.Report(UiText.Format("Tooling.HelloProgressGreeting", DateTime.Now, name));

        // Write timestamped log file (team convention: logs record time + inputs).
        Directory.CreateDirectory(outputFolder);

        var logFileName = $"hello-tool_{startTime:yyyyMMdd_HHmmss}.log";
        var logFilePath = Path.Combine(outputFolder, logFileName);

        var endTime = DateTime.Now;
        var lines = new[]
        {
            $"[{startTime:yyyy-MM-dd HH:mm:ss}] HelloTool started",
            $"[{startTime:yyyy-MM-dd HH:mm:ss}] Inputs: name=\"{name}\", output_folder=\"{outputFolder}\"",
            $"[{endTime:yyyy-MM-dd HH:mm:ss}] Hello, {name}!",
            $"[{endTime:yyyy-MM-dd HH:mm:ss}] Done",
        };
        await File.WriteAllLinesAsync(logFilePath, lines);

        log.Report(UiText.Format("Tooling.HelloProgressLogWritten", DateTime.Now, logFilePath));
        log.Report(UiText.Format("Tooling.HelloProgressDone", DateTime.Now));

        return ToolResult.Ok(UiText.Format("Tooling.HelloSuccessLogPath", logFilePath));
    }
}
