// Author: AAmistAI
using System.Globalization;
using MistCore.Db.App;

namespace MistApp.Settings;

internal static class BlenderPreferences
{
    internal const string ExecutableKey = "blender_executable";
    private const string WorkersKey = "blender_equipment_thumbnail_workers";

    public static IReadOnlyList<int> WorkerChoices { get; } = Array.AsReadOnly(new[] { 1, 2, 4, 6, 8 });
    public static int DefaultWorkers => Environment.ProcessorCount >= 16 ? 4 : Environment.ProcessorCount >= 8 ? 2 : 1;

    public static string ReadExecutable(AppDatabase database) => database.ReadMeta(ExecutableKey) ?? "";

    public static int ReadWorkers(AppDatabase database) => SavedWorkers(database) ?? DefaultWorkers;

    public static void SaveWorkers(AppDatabase database, int workers) =>
        database.WriteMeta(WorkersKey, workers.ToString(CultureInfo.InvariantCulture));

    public static void ImportLegacyWorkers(AppDatabase database, int workers)
    {
        if (WorkerChoices.Contains(workers) && SavedWorkers(database) is null)
            SaveWorkers(database, workers);
    }

    private static int? SavedWorkers(AppDatabase database) =>
        int.TryParse(database.ReadMeta(WorkersKey), CultureInfo.InvariantCulture, out var workers)
        && WorkerChoices.Contains(workers) ? workers : null;
}
