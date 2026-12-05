// Author: AAmistAI
using MistCore.Localisation;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace MistModules.Crafts.Services;

public enum CraftItemRelation { Any, Produces, Uses }
public sealed record CraftRow(long Id, string Title, string Enabled, long? ActabilityLimit = null, string? IconFilename = null);
public sealed record CraftActabilityLevel(long? Id, string Name, long Count = 0);
public sealed record CraftPage(List<CraftRow> Rows, long Total);
public sealed record CraftColumn(string Name, string Type, bool NotNull, bool PrimaryKey, string? Default);
public sealed record CraftRecord(string Key, string Table, string Title, List<CraftColumn> Columns,
    Dictionary<string, object?> Values, bool Exists = true)
{
    public bool IsSkillInfo => Table == "skills" || Key.StartsWith("skill-localized:", StringComparison.Ordinal);
}
public sealed record CraftDetail(long Id, string Title, List<CraftRecord> Records, bool IsNew = false);

public sealed class CraftField : INotifyPropertyChanged
{
    public required CraftColumn Column { get; init; }
    public required string Table { get; init; }
    public object? Original { get; init; }
    public string Name => Column.Name;
    public string? DisplayLabel { get; set; }
    public string DisplayName => DisplayLabel ?? (Name switch
    {
        "consume_lp" => UiText.Get("Crafts.RecipeLaborPointsField"), "actability_group_id" => UiText.Get("Crafts.RecipeActabilityIdField"),
        "desc" when Table == "skills" => UiText.Get("Common.Description"),
        "name" => UiText.Get("Common.Name"),
        "title" => UiText.Get("Crafts.RecipeTitleHeading"),
        "id" => UiText.Get("Crafts.RecipeFieldId"),
        "cast_delay" => UiText.Get("Crafts.RecipeFieldCastDelay"),
        "skill_id" => UiText.Get("Crafts.RecipeFieldSkillId"),
        "wi_id" => UiText.Get("Crafts.RecipeFieldWorldInteractionId"),
        "desc" => UiText.Get("Crafts.RecipeFieldDesc"),
        "milestone_id" => UiText.Get("Crafts.RecipeFieldMilestoneId"),
        "req_doodad_id" => UiText.Get("Crafts.RecipeFieldRequiredWorkbenchId"),
        "actability_limit" => UiText.Get("Crafts.RecipeFieldProficiencyRequired"),
        "recommend_level" => UiText.Get("Crafts.RecipeFieldRecommendedLevel"),
        "visible_order" => UiText.Get("Crafts.RecipeFieldDisplayOrder"),
        "translate" => UiText.Get("Crafts.RecipeFieldTranslate"),
        "enable" => UiText.Get("Crafts.RecipeFieldEnabled"),
        "products_pack_id" => UiText.Get("Crafts.RecipeFieldProductsPackId"),
        "use_only_actability" => UiText.Get("Crafts.RecipeFieldUseOnlyProficiency"),
        "craft_c_category_id" => UiText.Get("Crafts.RecipeFieldCategoryCId"),
        "craft_d_category_id" => UiText.Get("Crafts.RecipeFieldCategoryDId"),
        "orderable" => UiText.Get("Crafts.RecipeFieldOrderable"),
        "cost" => UiText.Get("Crafts.RecipeFieldCost"),
        "craft_id" => UiText.Get("Crafts.RecipeFieldCraftId"),
        "item_id" => UiText.Get("Crafts.RecipeFieldItemId"),
        "amount" => UiText.Get("Crafts.RecipeFieldAmount"),
        "main_grade" => UiText.Get("Crafts.RecipeFieldPrimaryGrade"),
        "require_grade" => UiText.Get("Crafts.RecipeFieldRequiredGrade"),
        "upper_grade" => UiText.Get("Crafts.RecipeFieldAllowHigherGrade"),
        "rate" => UiText.Get("Crafts.RecipeFieldRate"),
        "use_grade" => UiText.Get("Crafts.RecipeFieldUseGrade"),
        "item_grade_id" => UiText.Get("Crafts.RecipeFieldItemGradeId"),
        "ko" => UiText.Get("Crafts.RecipeFieldLocaleKorean"),
        "en_us" => UiText.Get("Crafts.RecipeFieldLocaleEnglish"),
        "zh_cn" => UiText.Get("Crafts.RecipeFieldLocaleChineseSimplified"),
        "ja" => UiText.Get("Crafts.RecipeFieldLocaleJapanese"),
        "ru" => UiText.Get("Crafts.RecipeFieldLocaleRussian"),
        "zh_tw" => UiText.Get("Crafts.RecipeFieldLocaleChineseTraditional"),
        "de" => UiText.Get("Crafts.RecipeFieldLocaleGerman"),
        "fr" => UiText.Get("Crafts.RecipeFieldLocaleFrench"),
        "th" => UiText.Get("Crafts.RecipeFieldLocaleThai"),
        "ind" => UiText.Get("Crafts.RecipeFieldLocaleIndonesian"),
        "en_sg" => UiText.Get("Crafts.RecipeFieldLocaleSingaporeEnglish"),
        "pt" => UiText.Get("Crafts.RecipeFieldLocalePortuguese"),
        "es" => UiText.Get("Crafts.RecipeFieldLocaleSpanish"),
        _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Name.Replace('_', ' '))
    });
    public bool IsReadOnly => Column.PrimaryKey || Name == "craft_id"
        || (Table == "localized_texts" && Name is "idx" or "tbl_name" or "tbl_column_name");
    public bool CanSetNull => !IsReadOnly && !Column.NotNull;
    private string _value = "";
    private bool _isNull;
    public string Value { get => _value; set { _value = value; Changed(); Changed(nameof(IsDirty)); Changed(nameof(DisplayValue)); } }
    public bool IsNull { get => _isNull; set { _isNull = value; Changed(); Changed(nameof(IsDirty)); Changed(nameof(DisplayValue)); } }
    public string DisplayValue => IsNull ? "NULL" : Value;
    public bool IsDirty => IsNull != (Original is null) || (!IsNull && Value != Format(Original));
    public static string Format(object? value) => value is JsonElement json
        ? json.ValueKind == JsonValueKind.Null ? "" : json.ToString()
        : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

public sealed class CraftRecordEditor : INotifyPropertyChanged
{
    public CraftRecord Record { get; }
    private readonly Func<long, string>? _itemName;
    private string _resolvedItemName = UiText.Get("Crafts.RecipeItemMissing");
    public string Title => CanRemove && _itemName is not null
        ? UiText.Format("Crafts.RecipeComponentTitleWithItemAndAmount", (Record.Table == "craft_materials" ? UiText.Get("Crafts.RecipeMaterialColumn") : UiText.Get("Crafts.RecipeProductLabel")), _resolvedItemName, (Fields.FirstOrDefault(f => f.Name == "amount")?.DisplayValue))
        : Record.Title;
    public event PropertyChangedEventHandler? PropertyChanged;
    private void RefreshTitle(bool resolveName)
    {
        if (!CanRemove) return;
        if (resolveName)
        {
            var item = Fields.FirstOrDefault(f => f.Name == "item_id");
            _resolvedItemName = item is { IsNull: false } && long.TryParse(item.Value, out var id)
                ? _itemName?.Invoke(id) ?? UiText.Get("Crafts.RecipeItemMissing") : UiText.Get("Crafts.RecipeItemMissing");
        }
        PropertyChanged?.Invoke(this, new(nameof(Title)));
    }
    public bool CanRemove => Record.Table is "craft_materials" or "craft_products";
    public int DisplayOrder => Record.Table switch { "craft_products" => 0, "craft_materials" => 1, "crafts" => 2, _ => 3 };
    public long RowId => long.TryParse(CraftField.Format(Record.Values.GetValueOrDefault("id")), out var id) ? id : 0;
    public List<CraftField> Fields { get; }
    public bool IsDirty => Fields.Any(f => f.IsDirty) || (!Record.Exists && Record.Table != "localized_texts");
    public CraftRecordEditor(CraftRecord record, Func<long, string>? itemName = null, string editLanguage = "en_us")
    {
        Record = record;
        _itemName = itemName;
        Fields = record.Columns.Where(c => record.Table != "localized_texts" || c.Name == editLanguage)
            .Select(c => new CraftField { Table = record.Table, Column = c, Original = record.Values[c.Name],
                Value = CraftField.Format(record.Values[c.Name]), IsNull = record.Values[c.Name] is null }).ToList();
        foreach (var field in Fields)
            field.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(CraftField.Value) or nameof(CraftField.IsNull))
                    RefreshTitle(field.Name == "item_id");
            };
        RefreshTitle(true);
    }
    public CraftRecord Capture()
    {
        var values = new Dictionary<string, object?>(Record.Values);
        foreach (var field in Fields) values[field.Name] = field.IsNull ? null : field.Value;
        return Record with { Values = values };
    }
}
