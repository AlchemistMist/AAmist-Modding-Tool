// Author: AAmistAI
namespace MistModules.Crafts.Services;

public sealed partial class CraftService
{
    private readonly object _detailIndexLock = new();
    private bool _detailIndexesReady;

    // SQL dumps contain primary keys but no indexes for the detail lookups.
    // Prepare these once per service, normally during background category loading.
    // Indexes contain no game-data changes and stay current after edits.
    private void EnsureDetailIndexes()
    {
        if (!database.CanEditSource) return;
        lock (_detailIndexLock)
        {
            if (_detailIndexesReady) return;
            using var connection = database.OpenConnection(readOnly: false);
            using var transaction = connection.BeginTransaction();
            foreach (var (table, columns) in new (string Table, string[] Columns)[]
            {
                ("localized_texts", ["tbl_name", "tbl_column_name", "idx"]),
                ("craft_materials", ["craft_id"]),
                ("craft_products", ["craft_id"]),
                ("craft_pack_crafts", ["craft_id", "craft_pack_id"]),
                ("doodad_func_craft_packs", ["craft_pack_id"]),
                ("doodad_func_craft_start_crafts", ["craft_id", "doodad_func_craft_start_id"]),
                ("doodad_funcs", ["actual_func_type", "actual_func_id", "doodad_func_group_id"])
            })
            {
                var schema = ReadColumns(connection, transaction, table);
                if (columns.Any(column => schema.All(c => c.Name != column))) continue;
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"CREATE INDEX IF NOT EXISTS {Quote("mist_craft_detail_" + table)} "
                    + $"ON {Quote(table)} ({string.Join(',', columns.Select(Quote))})";
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            _detailIndexesReady = true;
        }
    }
}
