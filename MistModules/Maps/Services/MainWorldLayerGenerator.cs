// Author: AAmistAI
using MistCore.Localisation;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace MistModules.Maps.Services;

public sealed record MapLayerGenerationOptions(string SourceRoot, IReadOnlyList<string> Layers,
    int Brightness = 70, int Contrast = 52, string TiledOverlay = "both");

public sealed record MapLayerGenerationResult(string SourceRoot, IReadOnlyDictionary<string, int> Counts,
    IReadOnlyList<string> Warnings);

public sealed class MainWorldLayerGenerator(string outputRoot, string toolsRoot)
{
    private static readonly SemaphoreSlim GenerationLock = new(1);
    public static readonly IReadOnlySet<string> SupportedLayers = new HashSet<string>(StringComparer.Ordinal)
        { "ctc_cells", "heightmap", "material_cells", "contour_cells", "tiled_ready" };
    public string OutputRoot { get; } = Path.GetFullPath(outputRoot);
    private readonly string _toolsRoot = Path.GetFullPath(toolsRoot);

    public static string? ReadSavedSource(string outputRoot)
    {
        var path = Path.Combine(outputRoot, "generation_manifest.json");
        if (!File.Exists(path)) return null;
        try
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(path));
            if (!manifest.RootElement.GetProperty("completed").GetBoolean() ||
                manifest.RootElement.GetProperty("test_cells").ValueKind != JsonValueKind.Null) return null;
            var source = manifest.RootElement.GetProperty("source_root").GetString();
            return source is not null && Path.IsPathFullyQualified(source) ? source : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException) { return null; }
    }

    private static readonly string[] GeneratorUiKeys =
    [
        "GeneratorReadingMaterialCoverage",
        "GeneratorMaterialCoverageFormat",
        "GeneratorCellsFromSourceFormat",
        "GeneratorCellsProgressFormat",
        "GeneratorValidationComplete",
        "GeneratorInvalidCtcTile",
        "GeneratorInvalidDdsFormat",
        "GeneratorInvalidDdsDimensionsFormat",
        "GeneratorInvalidBc7Format",
        "GeneratorInvalidHeightDdsFormat",
        "GeneratorInvalidColourDdsFormat",
        "GeneratorTruncatedDdsFormat",
        "GeneratorWorldXmlRequired",
        "GeneratorWorldDimensionsInvalid",
        "GeneratorLayerRequired",
        "GeneratorStagingSeparate",
        "GeneratorStagingEmptyRequired",
        "GeneratorDuplicateCellFormat",
        "GeneratorNoCells",
        "GeneratorNoTestCells",
        "GeneratorMissingHeightSectorsFormat",
        "GeneratorMaterialSurfaceXmlRequired",
        "GeneratorMissingMaterialSectorsFormat",
        "GeneratorNoMaterialData",
        "GeneratorDdsConversionFailedFormat",
        "GeneratorDecodeFailedFormat",
        "GeneratorOverlayNeedsHeightmapFormat",
        "GeneratorColourSkippedFormat",
        "GeneratorHeightLayersSkippedFormat",
        "GeneratorNoDdsForLayerFormat",
        "GeneratorWorldXmlChanged",
        "GeneratorSourceFileChangedFormat",
        "GeneratorFailedFormat",
    ];

    public async Task<MapLayerGenerationResult> GenerateAsync(MapLayerGenerationOptions options,
        IProgress<string>? progress = null, CancellationToken token = default)
    {
        if (!await GenerationLock.WaitAsync(0, token)) throw new InvalidOperationException(UiText.Get("Maps.GenerationAlreadyRunning"));
        string? stage = null;
        var preserveStage = false;
        try
        {
            var source = Path.GetFullPath(options.SourceRoot);
            if (!File.Exists(Path.Combine(source, "worlds", "main_world", "world.xml")))
                throw new DirectoryNotFoundException(UiText.Get("Maps.GameFolderWithWorldXmlRequired"));
            if (options.Layers.Count == 0 || options.Layers.Any(l => !SupportedLayers.Contains(l)) ||
                options.Layers.Distinct().Count() != options.Layers.Count)
                throw new ArgumentException(UiText.Get("Maps.SupportedLayerRequired"));
            if (options.Brightness is < -100 or > 100 || options.Contrast is < -100 or > 100 ||
                options.TiledOverlay is not ("none" or "shadow" or "contour" or "both"))
                throw new ArgumentException(UiText.Get("Maps.InvalidTerrainOptions"));
            if (Within(OutputRoot, source) || Within(source, OutputRoot))
                throw new InvalidOperationException(UiText.Get("Maps.KeepGenerationOutputSeparate"));
            var script = Path.Combine(_toolsRoot, "generate_layers.py");
            if (!File.Exists(script) || !File.Exists(Path.Combine(_toolsRoot, "texconv.exe")))
                throw new FileNotFoundException(UiText.Get("Maps.MapGeneratorFilesMissing"));
            Directory.CreateDirectory(OutputRoot);
            stage = Path.Combine(OutputRoot, ".generation-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            var start = new ProcessStartInfo("python")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = _toolsRoot
            };
            start.Environment["PYTHONIOENCODING"] = "utf-8";
            start.Environment["MIST_MAP_GENERATOR_UI_TEXT"] = JsonSerializer.Serialize(
                GeneratorUiKeys.ToDictionary(key => key, key => UiText.Get("Maps." + key)));
            foreach (var argument in new[] { "-u", script, "--source", source, "--stage", stage,
                "--brightness", options.Brightness.ToString(), "--contrast", options.Contrast.ToString(),
                "--overlay", options.TiledOverlay, "--layers" }.Concat(options.Layers)) start.ArgumentList.Add(argument);
            using var process = new Process { StartInfo = start };
            try { process.Start(); }
            catch (System.ComponentModel.Win32Exception ex)
            {
                throw new InvalidOperationException(UiText.Get("Maps.PythonNotFound"), ex);
            }
            using var cancellation = token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            });
            var errors = process.StandardError.ReadToEndAsync();
            while (await process.StandardOutput.ReadLineAsync() is { } line) progress?.Report(line);
            await process.WaitForExitAsync();
            var error = await errors;
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new InvalidOperationException(error.Contains("ModuleNotFoundError", StringComparison.Ordinal)
                    ? UiText.Get("Maps.PythonDependenciesMissing")
                    : string.IsNullOrWhiteSpace(error) ? UiText.Get("Maps.MapGenerationFailedKeptLayers") : error.Trim());
            var result = ValidateStaged(stage, options);
            token.ThrowIfCancellationRequested();
            progress?.Report(UiText.Get("Maps.ReplacingSelectedDdsLayersStatus"));
            try { PublishStaged(stage, options.Layers); }
            catch (AggregateException) { preserveStage = true; throw; }
            return result;
        }
        finally
        {
            if (stage is not null && !preserveStage && Directory.Exists(stage))
            {
                // Only delete the uniquely-created staging directory under our output root.
                if (!Within(stage, OutputRoot) || Path.GetDirectoryName(stage) != OutputRoot)
                    throw new InvalidOperationException(UiText.Get("Maps.StagingCleanupOutsideOutput"));
                try { Directory.Delete(stage, recursive: true); }
                catch (IOException) { progress?.Report(UiText.Format("Maps.RemainingTemporaryFilesFormat", stage)); }
                catch (UnauthorizedAccessException) { progress?.Report(UiText.Format("Maps.RemainingTemporaryFilesFormat", stage)); }
            }
            GenerationLock.Release();
        }
    }

    private static bool Within(string path, string root) => path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static MapLayerGenerationResult ValidateStaged(string stage, MapLayerGenerationOptions options)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(stage, "generation_manifest.json")));
        var manifest = document.RootElement;
        if (!manifest.GetProperty("completed").GetBoolean() || manifest.GetProperty("test_cells").ValueKind != JsonValueKind.Null ||
            !Path.GetFullPath(manifest.GetProperty("source_root").GetString()!).Equals(Path.GetFullPath(options.SourceRoot), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(UiText.Get("Maps.IncompleteWorldGeneration"));
        var counts = manifest.GetProperty("counts").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
        if (!counts.Keys.ToHashSet().SetEquals(options.Layers) || counts.Any(p => p.Value <= 0 ||
            Directory.GetFiles(Path.Combine(stage, p.Key), "*.dds").Length != p.Value))
            throw new InvalidDataException(UiText.Get("Maps.GeneratedDdsCountMismatch"));
        using var world = File.OpenRead(Path.Combine(stage, "world.xml"));
        MainWorldDefinition.Read(world);
        return new(options.SourceRoot, counts, manifest.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()!).ToArray());
    }

    /// <summary>Replaces entire selected folders to remove stale cells; restores them all if any move fails.</summary>
    internal void PublishStaged(string stage, IReadOnlyList<string> layers)
    {
        stage = Path.GetFullPath(stage);
        if (!Within(stage, OutputRoot) || Path.GetDirectoryName(stage) != OutputRoot || layers.Any(l => !SupportedLayers.Contains(l)))
            throw new InvalidOperationException(UiText.Get("Maps.InvalidGenerationStagingPath"));
        var backup = Path.Combine(stage, ".previous");
        Directory.CreateDirectory(backup);
        var movedOld = new List<string>();
        var movedNew = new List<string>();
        var names = layers.Concat(["world.xml", "generation_manifest.json"]).ToArray();
        void Move(string from, string to)
        {
            if (Directory.Exists(from)) Directory.Move(from, to); else File.Move(from, to);
        }
        try
        {
            foreach (var name in names)
            {
                var target = Path.Combine(OutputRoot, name);
                if (Directory.Exists(target) || File.Exists(target))
                {
                    Move(target, Path.Combine(backup, name));
                    movedOld.Add(name);
                }
                Move(Path.Combine(stage, name), target);
                movedNew.Add(name);
            }
        }
        catch (Exception publishError)
        {
            try
            {
                foreach (var name in movedNew.AsEnumerable().Reverse()) Move(Path.Combine(OutputRoot, name), Path.Combine(stage, name));
                foreach (var name in movedOld.AsEnumerable().Reverse()) Move(Path.Combine(backup, name), Path.Combine(OutputRoot, name));
            }
            catch (Exception restoreError)
            {
                throw new AggregateException(UiText.Format("Maps.RestoreLayersFailedFormat", backup), publishError, restoreError);
            }
            throw;
        }
    }
}
