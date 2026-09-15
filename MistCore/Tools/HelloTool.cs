// HelloTool.cs - Author: AAmistAI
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
        new LabelElement("Sample tool proving the tool pipeline."),
        new TextInput("name", "Your name", Required: true),
        new PathInput("output_folder", "Output folder", PathKind.Folder, Required: true),
        new ButtonElement("run", "Run"),
    };

    public async Task<ToolResult> OnButtonAsync(
        string buttonId,
        IReadOnlyDictionary<string, string> values,
        IProgress<string> log)
    {
        if (buttonId != "run")
            return ToolResult.Fail($"Unknown button: \"{buttonId}\"");

        // Belt-and-braces validation even though the shell checks Required.
        if (!values.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name))
            return ToolResult.Fail("Missing required input: name");

        if (!values.TryGetValue("output_folder", out var outputFolder) || string.IsNullOrWhiteSpace(outputFolder))
            return ToolResult.Fail("Missing required input: output_folder");

        var startTime = DateTime.Now;
        log.Report($"[{startTime:HH:mm:ss}] HelloTool started");
        log.Report($"[{DateTime.Now:HH:mm:ss}] Hello, {name}!");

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

        log.Report($"[{DateTime.Now:HH:mm:ss}] Log written to {logFilePath}");
        log.Report($"[{DateTime.Now:HH:mm:ss}] Done");

        return ToolResult.Ok($"Log file: {logFilePath}");
    }
}
