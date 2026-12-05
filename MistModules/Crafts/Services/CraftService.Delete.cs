// Author: AAmistAI
using MistCore.Localisation;
using MistCore.Db.Game.Editing;

namespace MistModules.Crafts.Services;

public sealed partial class CraftService
{
    /// <summary>Removes one recipe and its owned rows, never shared definitions or items.</summary>
    public void DeleteRecipe(CraftDetail original)
    {
        if(original.IsNew)throw new ArgumentException(UiText.Get("Crafts.UnsavedRecipeHasNoRowsToDelete"));
        using var c=database.OpenConnection(false);using var tx=c.BeginTransaction();
        var current=Load(c,tx,original.Id);
        if(!SameSnapshot(original,current))throw new InvalidOperationException(UiText.Get("Crafts.ConcurrentRecipeDeletionRequiresReload"));
        foreach(var table in new[]{"butler_specialty_trades","craft_line_components","items","item_recipes","quest_act_obj_crafts"})
        {
            if(!ReadColumns(c,tx,table).Any(col=>col.Name=="craft_id"))continue;
            using var check=c.CreateCommand();check.Transaction=tx;check.CommandText=$"SELECT COUNT(*) FROM {Quote(table)} WHERE craft_id=$id";check.Parameters.AddWithValue("$id",original.Id);
            var count=Convert.ToInt64(check.ExecuteScalar());
            if(count>0)throw new InvalidOperationException(UiText.Format("Crafts.CannotDeleteRecipeWithReferences", original.Id, table, count));
        }
        foreach(var table in new[]{"craft_materials","craft_products","craft_pack_crafts","doodad_func_craft_start_crafts"})
        {
            if(!ReadColumns(c,tx,table).Any(col=>col.Name=="craft_id"))continue;
            using var delete=c.CreateCommand();delete.Transaction=tx;delete.CommandText=$"DELETE FROM {Quote(table)} WHERE craft_id=$id";delete.Parameters.AddWithValue("$id",original.Id);delete.ExecuteNonQuery();
        }
        if (LocalisedTextWriter.DeleteRecord(c, tx, "crafts", original.Id) != 1)
            throw new InvalidOperationException(UiText.Get("Crafts.RecipeCouldNotBeDeleted"));
        tx.Commit();
    }
}
