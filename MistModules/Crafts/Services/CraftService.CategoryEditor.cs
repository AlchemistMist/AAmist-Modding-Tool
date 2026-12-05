// Author: AAmistAI
using MistCore.Localisation;
using Microsoft.Data.Sqlite;
using MistCore.Db.Game;
using MistCore.Db.Game.Editing;

namespace MistModules.Crafts.Services;

public sealed record RecipeCategoryNode(int Level,long Id,long? ParentId,string Name,long Order,bool IsNew=false);
public sealed record RecipeCategoryAssignment(long? C=null,long? D=null);
public sealed record RecipeCategoryCraft(long Id,string Name,long ProfessionId,CraftCategoryFilter Path,string? IconFilename);
public sealed record RecipeCategoryEditorCatalog(List<RecipeCategoryNode> Nodes,List<RecipeCategoryCraft> Crafts,List<WorkbenchProfession> Professions)
{
    public List<RecipeCategoryNode> Family(RecipeCategoryNode node)
    {
        var result=new List<RecipeCategoryNode>{node};var current=node;
        while(current.Level>0 && Nodes.FirstOrDefault(n=>n.Level==current.Level-1&&n.Id==current.ParentId) is { } parent){result.Add(parent);current=parent;}
        result.Reverse();return result;
    }
    public bool Related(RecipeCategoryNode first,RecipeCategoryNode second)
        =>Family(first).Any(n=>n.Level==second.Level&&n.Id==second.Id)||Family(second).Any(n=>n.Level==first.Level&&n.Id==first.Id);
}
public sealed record RecipeCategorySave(RecipeCategoryAssignment Assignment,Dictionary<long,long> NewIds);
public sealed partial class CraftService
{
    public RecipeCategoryEditorCatalog GetRecipeCategoryEditorCatalog()
    {
        using var c=database.OpenConnection();using var tx=c.BeginTransaction(deferred:true);
        var namesForEdit = CategoryNameExpression(c, tx);
        var nodes=new List<RecipeCategoryNode>();
        for(int level=0;level<4;level++)
        {
            var table=$"craft_{"abcd"[level]}_categories";using var q=c.CreateCommand();q.Transaction=tx;
            q.CommandText=$"""
                WITH names AS (SELECT idx,{namesForEdit} name FROM localized_texts WHERE tbl_name=$table AND tbl_column_name='name' GROUP BY idx)
                SELECT a.id,COALESCE(n.name,a.name,''),COALESCE(a.ui_order,0),
                """+(level==0?"NULL":$"a.craft_{"abcd"[level-1]}_category_id")+$" FROM {table} a LEFT JOIN names n ON n.idx=a.id ORDER BY a.ui_order,a.id";
            q.Parameters.AddWithValue("$table",table);using var r=q.ExecuteReader();while(r.Read())nodes.Add(new(level,r.GetInt64(0),r.IsDBNull(3)?null:r.GetInt64(3),r.GetString(1),r.GetInt64(2)));
        }
        var crafts=new List<RecipeCategoryCraft>();
        using(var q=c.CreateCommand())
        {
            q.Transaction=tx;q.CommandText="""
                WITH names AS (SELECT idx,MAX(NULLIF(en_us,'')) name FROM localized_texts WHERE tbl_name='crafts' AND tbl_column_name='title' GROUP BY idx),
                item_names AS (SELECT idx,MAX(NULLIF(en_us,'')) name FROM localized_texts WHERE tbl_name='items' AND tbl_column_name='name' GROUP BY idx),
                products AS (SELECT craft_id,MIN(item_id) item_id FROM craft_products GROUP BY craft_id)
                SELECT c.id,COALESCE(iname.name,i.name,n.name,c.title,''),COALESCE(s.actability_group_id,0),cat_a.id,cat_b.id,cat_c.id,cat_d.id,ic.filename
                FROM crafts c
                """+" "+CategoryJoins+" LEFT JOIN names n ON n.idx=c.id LEFT JOIN skills s ON s.id=c.skill_id LEFT JOIN products p ON p.craft_id=c.id LEFT JOIN items i ON i.id=p.item_id LEFT JOIN item_names iname ON iname.idx=i.id LEFT JOIN icons ic ON ic.id=i.icon_id ORDER BY c.id";
            using var r=q.ExecuteReader();while(r.Read())crafts.Add(new(r.GetInt64(0),r.GetString(1),r.GetInt64(2),new(r.IsDBNull(3)?null:r.GetInt64(3),r.IsDBNull(4)?null:r.GetInt64(4),r.IsDBNull(5)?null:r.GetInt64(5),r.IsDBNull(6)?null:r.GetInt64(6)),r.IsDBNull(7)?null:r.GetString(7)));
        }
        var professions=new List<WorkbenchProfession>();
        using(var q=c.CreateCommand())
        {
            q.Transaction=tx;bool icons=ReadColumns(c,tx,"actability_groups").Any(col=>col.Name=="icon_id");
            q.CommandText="""
                WITH names AS (SELECT idx,MAX(NULLIF(en_us,'')) name FROM localized_texts WHERE tbl_name='actability_groups' AND tbl_column_name='name' GROUP BY idx)
                SELECT a.id,COALESCE(n.name,a.name,'')
                """+(icons?",i.filename":",NULL")+" FROM actability_groups a LEFT JOIN names n ON n.idx=a.id "+(icons?"LEFT JOIN icons i ON i.id=a.icon_id":"")+" ORDER BY a.id";
            using var r=q.ExecuteReader();while(r.Read())professions.Add(new(r.GetInt64(0),r.GetString(1),r.IsDBNull(2)?null:r.GetString(2)));
        }
        var used=crafts.Select(r=>r.ProfessionId).ToHashSet();professions=professions.Where(p=>used.Contains(p.Id)).ToList();
        foreach(var id in used.Where(id=>id!=0&&professions.All(p=>p.Id!=id)))professions.Add(new(id,UiText.Format("Crafts.RecipeProfessionNumberLabel", id),null));
        professions.Add(new(0,UiText.Get("Crafts.NoRecipeProfession"),null));tx.Commit();return new(nodes,crafts,professions);
    }
    private string CategoryNameExpression(SqliteConnection c, SqliteTransaction tx)
    {
        var language = database.Localisation.PreferredColumn;
        return GameLocalisation.AvailableColumns(c, tx).Contains(language) ? $"MAX(NULLIF({Quote(language)},''))" : "NULL";
    }

    public RecipeCategoryAssignment GetRecipeCategoryAssignment(long craftId)
    {
        using var c=database.OpenConnection();using var q=c.CreateCommand();q.CommandText="SELECT craft_c_category_id,craft_d_category_id FROM crafts WHERE id=$id";q.Parameters.AddWithValue("$id",craftId);
        using var r=q.ExecuteReader();if(!r.Read())throw new InvalidOperationException(UiText.Get("Crafts.RecipeNoLongerExists"));
        return new(r.IsDBNull(0)||r.GetInt64(0)<=0?null:r.GetInt64(0),r.IsDBNull(1)||r.GetInt64(1)<=0?null:r.GetInt64(1));
    }
    public RecipeCategorySave ApplyRecipeCategories(long? craftId,RecipeCategoryAssignment original,RecipeCategoryAssignment assignment,IReadOnlyList<RecipeCategoryNode> added, IReadOnlyList<RecipeCategoryNode>? folioOriginal=null, IReadOnlyList<RecipeCategoryNode>? folioNodes=null)
    {
        using var c=database.OpenCreationConnection();using var tx=c.BeginTransaction();var ids=new Dictionary<long,long>();
        if(folioOriginal is not null)
        {
            if(folioNodes is null)throw new ArgumentException(UiText.Get("Crafts.FolioDraftMissing"));
            var namesForEdit = CategoryNameExpression(c, tx);
            foreach(var old in folioOriginal)
            {
                var table=$"craft_{"abcd"[old.Level]}_categories";
                using var check=c.CreateCommand();check.Transaction=tx;
                check.CommandText=$"SELECT COALESCE((SELECT {namesForEdit} FROM localized_texts WHERE tbl_name='{table}' AND tbl_column_name='name' AND idx=a.id),a.name,''),COALESCE(ui_order,0) FROM {table} a WHERE id=$id";check.Parameters.AddWithValue("$id",old.Id);
                using var reader=check.ExecuteReader();
                if(!reader.Read() || reader.GetString(0)!=old.Name || Convert.ToInt64(reader[1])!=old.Order)throw new InvalidOperationException(UiText.Get("Crafts.ConcurrentRecipeCategoryChanges"));
            }
        }
        if(added.Any(n=>n.Id>=0||!n.IsNew)||added.Select(n=>n.Id).Distinct().Count()!=added.Count)throw new ArgumentException(UiText.Get("Crafts.RecipeCategoriesRequireUniqueTemporaryIds"));
        if(craftId is { } craft)
        {
            using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="SELECT craft_c_category_id,craft_d_category_id FROM crafts WHERE id=$id";q.Parameters.AddWithValue("$id",craft);
            using var r=q.ExecuteReader();if(!r.Read())throw new InvalidOperationException(UiText.Get("Crafts.RecipeNoLongerExists"));
            var now=new RecipeCategoryAssignment(r.IsDBNull(0)||r.GetInt64(0)<=0?null:r.GetInt64(0),r.IsDBNull(1)||r.GetInt64(1)<=0?null:r.GetInt64(1));
            if(now!=original)throw new InvalidOperationException(UiText.Get("Crafts.ConcurrentRecipeCategoryAssignmentChanges"));
        }
        void Check(int level,long id)
        {
            using var q=c.CreateCommand();q.Transaction=tx;q.CommandText=$"SELECT COUNT(*) FROM craft_{"abcd"[level]}_categories WHERE id=$id";q.Parameters.AddWithValue("$id",id);
            if(Convert.ToInt64(q.ExecuteScalar())!=1)throw new InvalidOperationException(UiText.Format("Crafts.RecipeCategoryNoLongerExists", "ABCD"[level], id));
        }
        foreach(var node in added.OrderBy(n=>n.Level))
        {
            if(node.Level is <0 or >3||string.IsNullOrWhiteSpace(node.Name)||node.Name.Trim().Length>255)throw new ArgumentException(UiText.Get("Crafts.RecipeCategoryNameLengthValidation"));
            var parent=node.ParentId is { } p?ids.GetValueOrDefault(p,p):(long?)null;
            if(node.Level>0){if(parent is null)throw new ArgumentException(UiText.Get("Crafts.ChooseParentRecipeCategory"));Check(node.Level-1,parent.Value);}
            var table=$"craft_{"abcd"[node.Level]}_categories";using var next=c.CreateCommand();next.Transaction=tx;next.CommandText=$"SELECT COALESCE(MAX(id),0)+1 FROM {table}";var id=Convert.ToInt64(next.ExecuteScalar());
            var columns=ReadColumns(c,tx,table);var values=columns.ToDictionary(col=>col.Name,col=>DefaultValue(c,tx,col));
            values["id"]=id;values["name"]=node.Name.Trim();values["ui_order"]=node.Order;
            if(node.Level>0)values[$"craft_{"abcd"[node.Level-1]}_category_id"]=parent;
            database.Text.InsertRecord(c, tx, table, values);
            ids[node.Id]=id;
        }
        long? Resolve(long? id)=>id is { } value?ids.GetValueOrDefault(value,value):null;
        assignment=new(Resolve(assignment.C),Resolve(assignment.D));
        if(assignment.C is { } categoryC)Check(2,categoryC);
        if(assignment.D is { } categoryD)
        {
            Check(3,categoryD);using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="SELECT craft_c_category_id FROM craft_d_categories WHERE id=$id";q.Parameters.AddWithValue("$id",categoryD);
            var parentC=Convert.ToInt64(q.ExecuteScalar());Check(2,parentC);
            if(assignment.C is { } cId&&parentC!=cId)throw new ArgumentException(UiText.Get("Crafts.RecipeCategoryDParentMustMatchC"));
        }
        if(craftId is { } idCraft && assignment != original)
        {
            using var q=c.CreateCommand();q.Transaction=tx;q.CommandText="UPDATE crafts SET craft_c_category_id=$c,craft_d_category_id=$d WHERE id=$id";
            q.Parameters.AddWithValue("$id",idCraft);q.Parameters.AddWithValue("$c",(object?)assignment.C??DBNull.Value);q.Parameters.AddWithValue("$d",(object?)assignment.D??DBNull.Value);q.ExecuteNonQuery();
        }
        if(folioOriginal is not null && folioNodes is not null)
        {
            foreach(var old in folioOriginal.OrderByDescending(n=>n.Level))
            {
                var current=folioNodes.FirstOrDefault(n=>n.Level==old.Level&&n.Id==old.Id);
                var table=$"craft_{"abcd"[old.Level]}_categories";
                using var q=c.CreateCommand();q.Transaction=tx;q.Parameters.AddWithValue("$id",old.Id);
                if(current is null)
                {
                    if(old.Level<3)
                    {
                        using var children=c.CreateCommand();children.Transaction=tx;
                        children.CommandText=$"SELECT COUNT(*) FROM craft_{"abcd"[old.Level+1]}_categories WHERE craft_{"abcd"[old.Level]}_category_id=$id";children.Parameters.AddWithValue("$id",old.Id);
                        if(Convert.ToInt64(children.ExecuteScalar())>0)throw new InvalidOperationException(UiText.Get("Crafts.RemoveChildRecipeCategoriesBeforeParent"));
                    }
                    if(old.Level>=2)
                    {
                        using var used=c.CreateCommand();used.Transaction=tx;used.CommandText=$"SELECT COUNT(*) FROM crafts WHERE craft_{"abcd"[old.Level]}_category_id=$id";used.Parameters.AddWithValue("$id",old.Id);
                        if(Convert.ToInt64(used.ExecuteScalar())>0)throw new InvalidOperationException(UiText.Get("Crafts.CannotRemoveCategoryUsedByRecipes"));
                    }
                    LocalisedTextWriter.DeleteRecord(c, tx, table, old.Id);
                }
                else
                {
                    if(string.IsNullOrWhiteSpace(current.Name)||current.Name.Length>255)throw new ArgumentException(UiText.Get("Crafts.RecipeCategoryNameLengthValidation"));
                    if (current.Order != old.Order)
                    {
                        q.CommandText=$"UPDATE {table} SET ui_order=$order WHERE id=$id";q.Parameters.AddWithValue("$order",current.Order);q.ExecuteNonQuery();
                    }
                    if (current.Name != old.Name)
                    {
                        var text = database.Text.BeginBatch(c, tx);
                        text.SetDisplayText(table, old.Id, "name", current.Name);
                        text.Apply();
                    }
                }
            }
        }
        tx.Commit();return new(assignment,ids);
    }
}
