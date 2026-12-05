// Author: AAmistAI
namespace MistCore.Tools;

/// <summary>
/// Tees formatted log lines to an <see cref="IProgress{String}"/> (shell log
/// pane) and a timestamped disk file. Each line is prefixed with [HH:mm:ss]
/// and flushed immediately so the log survives mid-run crashes.
/// </summary>
public sealed class LogTee : IProgress<string>, IDisposable
{
    private readonly IProgress<string>? _inner;
    private readonly StreamWriter _writer;
    private bool _disposed;

    /// <summary>
    /// Create a LogTee that writes to <paramref name="inner"/> (if not null)
    /// and to <paramref name="logFilePath"/> on disk.
    /// Creates the log directory if it does not exist. Opens the file in
    /// overwrite mode (append false).
    /// </summary>
    public LogTee(IProgress<string>? inner, string logFilePath)
    {
        _inner = inner;

        var dir = Path.GetDirectoryName(logFilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        _writer = new StreamWriter(logFilePath, append: false) { AutoFlush = true };
    }

    /// <summary>
    /// Write a timestamped line to both the inner progress reporter and the
    /// disk log. The [HH:mm:ss] prefix is added here - callers pass raw text.
    /// </summary>
    public void Report(string value) => Report(value, value);

    /// <summary>
    /// Report localised text to the tool dialog while keeping on-disk logs stable for support and automation.
    /// </summary>
    public void Report(string diskMessage, string displayMessage)
    {
        if (_disposed) return;

        var timestamp = $"[{DateTime.Now:HH:mm:ss}] ";
        _inner?.Report(timestamp + displayMessage);
        _writer.WriteLine(timestamp + diskMessage);
    }

    /// <summary>
    /// Build a log file path following the team convention:
    /// {logsDir}\{toolName}_{yyyyMMdd_HHmmss}.log
    /// </summary>
    public static string CreateLogPath(string logsDir, string toolName)
    {
        return Path.Combine(logsDir, $"{toolName}_{DateTime.Now:yyyyMMdd_HHmmss}.log");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _writer.Dispose();
    }
}
