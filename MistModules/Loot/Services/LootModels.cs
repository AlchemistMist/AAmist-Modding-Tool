// Author: AAmistAI
using MistCore.Localisation;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace MistModules.Loot.Services;

public sealed record LootColumn(string Name, string Type, bool NotNull, bool PrimaryKey, string? Default);
public sealed record LootRecord(string Key, string Table, string Title, List<LootColumn> Columns,
    Dictionary<string, object?> Values, bool Exists = true);
public sealed record LootDetail(long Id, string Title, List<LootRecord> Records, bool IsNew = false, bool SelectItems = false);

public sealed class LootField : INotifyPropertyChanged
{
    public required LootColumn Column { get; init; }
    public required string Table { get; init; }
    public object? Original { get; init; }
    public string Name => Column.Name;
    public string DisplayName => Name switch
    {
        "id" => UiText.Get("Common.Id"),
        "name" => UiText.Get("Common.Name"),
        "desc" => UiText.Get("Common.Description"),
        "loot_pack_id" => UiText.Get("Loot.FieldLootPackId"),
        "pack_id" => UiText.Get("Loot.FieldPackId"),
        "selective_item_effect_id" => UiText.Get("Loot.FieldSelectionId"),
        "item_id" => UiText.Get("Loot.FieldItemId"),
        "group" => UiText.Get("Loot.GroupHeading"),
        "group_no" => UiText.Get("Loot.FieldGroupNumber"),
        "loot_group_id" => UiText.Get("Loot.FieldLootGroupId"),
        "min_amount" => UiText.Get("Loot.FieldMinimumAmount"),
        "max_amount" => UiText.Get("Loot.FieldMaximumAmount"),
        "drop_rate" => UiText.Get("Loot.FieldDropRate"),
        "always_drop" => UiText.Get("Loot.FieldAlwaysDrop"),
        "grade_id" => UiText.Get("Loot.FieldGradeId"),
        "item_grade_distribution_id" => UiText.Get("Loot.FieldGradeDistributionId"),
        "min_dice" => UiText.Get("Loot.FieldMinimumProficiencyDice"),
        "max_dice" => UiText.Get("Loot.FieldMaximumProficiencyDice"),
        "skill_id" => UiText.Get("Loot.FieldSkillId"),
        "select_count" => UiText.Get("Loot.FieldSelectCount"),
        "count" => UiText.Get("Loot.FieldCount"),
        _ => Name
    };
    public bool IsReadOnly => Column.PrimaryKey || Name is "loot_pack_id" or "pack_id" or "selective_item_effect_id"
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

