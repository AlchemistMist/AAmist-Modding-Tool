// Author: AAmistAI
using MistCore.Localisation;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace MistApp.Equipment;

public sealed record PreparedEquipmentApply(string PlanFile, string Seal, EquipmentApplyReviewPlan Review, string[] Warnings);

/// <summary>Runs the shared, tested migration engine without building the app.</summary>
public sealed class EquipmentApplyService
{
    private string? python;
    private bool pythonLauncher;
    private readonly string script;
    public event Action<string>? Progress;

    public EquipmentApplyService()
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "EquipmentMigration", "equipment_apply.py");
        var checkout = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "scripts", "equipment_apply.py"));
        script = File.Exists(bundled) ? bundled : checkout;
    }

    public static string? FindInterrupted(string gameRoot)
    {
        var history = Path.Combine(gameRoot, ".mist-equipment-migrations");
        if (!Directory.Exists(history)) return null;
        foreach (var folder in Directory.EnumerateDirectories(history).Order(StringComparer.Ordinal))
        {
            var journal = Path.Combine(folder, "journal.json");
            if (!File.Exists(journal)) continue;
            using var json = JsonDocument.Parse(File.ReadAllText(journal));
            var state = json.RootElement.GetProperty("status").GetString();
            if (state is not ("complete" or "prepared" or "rolled-back")) return folder;
        }
        return null;
    }

    public async Task<PreparedEquipmentApply> PrepareAsync(string request)
    {
        var directory = Path.Combine(Path.GetTempPath(), "MistModdingTool", "EquipmentApply", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var input = Path.Combine(directory, "request.json");
        var output = Path.Combine(directory, "plan.json");
        await File.WriteAllTextAsync(input, request, new UTF8Encoding(false));
        _ = await RunAsync("--prepare", input, "--plan", output);
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(output));
        var root = document.RootElement;
        var changes = root.GetProperty("changes").Deserialize<EquipmentApplyReviewChange[]>() ?? [];
        var warnings = root.GetProperty("warnings").Deserialize<string[]>() ?? [];
        var problems = (root.GetProperty("blockers").Deserialize<string[]>() ?? []).ToList();
        if (changes.Length == 0) problems.Add(UiText.Get("Equipment.ApplyReview.NoChangesToApply"));
        var reviewChanges = changes.Concat(warnings.Select(w => new EquipmentApplyReviewChange(UiText.Get("Equipment.ApplyReview.ExistingIssueAction"),
            UiText.Get("Equipment.ApplyReview.PreflightWarningSubject"), w, UiText.Get("Equipment.ApplyReview.UnchangedResult"),
            UiText.Get("Equipment.ApplyReview.PreExistingIssueNotRepairedHint"))));
        var review = new EquipmentApplyReviewPlan(
            root.GetProperty("planId").GetString()!, root.GetProperty("sourceRevision").GetString()!,
            root.GetProperty("root").GetString()!, root.GetProperty("compact").GetString()!,
            root.GetProperty("backupDirectory").GetString()!, true, reviewChanges,
            problems);
        return new PreparedEquipmentApply(output, root.GetProperty("seal").GetString()!, review, warnings);
    }

    public async Task<IReadOnlyList<string>> ValidateAsync(PreparedEquipmentApply prepared)
    {
        using var document = JsonDocument.Parse(await RunAsync("--validate", prepared.PlanFile, "--expected-plan-id", prepared.Review.PlanId, "--expected-seal", prepared.Seal));
        return document.RootElement.GetProperty("blockers").Deserialize<string[]>() ?? [];
    }

    public async Task<string> ApplyAsync(PreparedEquipmentApply prepared)
    {
        using var document = JsonDocument.Parse(await RunAsync("--apply", prepared.PlanFile, "--expected-plan-id", prepared.Review.PlanId, "--expected-seal", prepared.Seal));
        if (document.RootElement.GetProperty("status").GetString() != "complete")
            throw new InvalidOperationException(UiText.Get("Equipment.ApplyEngine.MissingCompletionStatusError"));
        return document.RootElement.GetProperty("backupDirectory").GetString()!;
    }

    public async Task RecoverAsync(string directory)
    {
        using var document = JsonDocument.Parse(await RunAsync("--recover", directory));
        if (document.RootElement.GetProperty("status").GetString() != "rolled-back")
            throw new InvalidOperationException(UiText.Get("Equipment.ApplyEngine.MissingRollbackStatusError"));
    }

    private async Task<string> RunAsync(params string[] arguments)
    {
        if (!File.Exists(script)) throw new FileNotFoundException(UiText.Get("Equipment.ApplyEngine.EngineNotInstalledError"), script);
        await EnsurePythonAsync();
        var start = StartInfo(python!);
        if (pythonLauncher) start.ArgumentList.Add("-3");
        start.ArgumentList.Add(script);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException(UiText.Get("Equipment.ApplyEngine.EngineStartError"));
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = ReadErrorsAsync(process);
        await process.WaitForExitAsync();
        var text = await output;
        var error = await errors;
        if (process.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? text : error.Trim());
        return text;
    }

    private async Task<string> ReadErrorsAsync(Process process)
    {
        var errors = new StringBuilder();
        while (await process.StandardError.ReadLineAsync() is { } line)
        {
            const string prefix = "MIST_APPLY_PROGRESS\t";
            if (line.StartsWith(prefix, StringComparison.Ordinal)) Progress?.Invoke(line[prefix.Length..]);
            else errors.AppendLine(line);
        }
        return errors.ToString();
    }

    private async Task EnsurePythonAsync()
    {
        if (python != null) return;
        foreach (var candidate in new[] { "py", "python" })
        {
            try
            {
                var start = StartInfo(candidate);
                if (candidate == "py") start.ArgumentList.Add("-3");
                start.ArgumentList.Add("-c");
                start.ArgumentList.Add("import sys;sys.exit(0 if sys.version_info >= (3,11) else 1)");
                using var process = Process.Start(start);
                if (process == null) continue;
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                _ = await output;
                _ = await error;
                if (process.ExitCode != 0) continue;
                python = candidate;
                pythonLauncher = candidate == "py";
                return;
            }
            catch (Win32Exception) { }
        }
        throw new InvalidOperationException(UiText.Get("Equipment.ApplyEngine.PythonVersionNotFoundError"));
    }

    private ProcessStartInfo StartInfo(string executable)
    {
        var result = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(script)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        result.Environment["PYTHONUTF8"] = "1";
        result.Environment["PYTHONIOENCODING"] = "utf-8";
        result.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
        result.Environment["MIST_APPLY_PROGRESS"] = "1";
        return result;
    }
}
