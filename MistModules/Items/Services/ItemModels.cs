// Author: AAmistAI
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace MistModules.Items.Services;

public sealed record ItemRow(long Id, string Name, long ImplId, long CategoryId, long Level,
    long? IconId = null, string? IconFilename = null);
public sealed record ItemPage(List<ItemRow> Rows, long Total);
public sealed record ItemCategory(long Id, string Name);
public sealed record ItemType(int Id, string Name, string? Table, string? JoinColumn);
public sealed record ItemColumn(string Name, string Type, bool NotNull, bool PrimaryKey);
public sealed record ItemRecord(string Key, string Table, List<ItemColumn> Columns,
    Dictionary<string, object?> Values, bool Exists = true);
public sealed record ItemDetail(long Id, string Name, List<ItemRecord> Records,
    List<ItemReference>? References = null, ItemAssetSummary? Assets = null);
public sealed record ItemAsset(long Id, string Filename, string? Path = null);
public sealed record ItemAssetSummary(List<long> ArmorAssetIds, List<ItemAsset> Assets);
public sealed record ReferenceValue(string Name, string Value);
public sealed record ItemReference(string Title, string Table, List<ReferenceValue> Fields);
public sealed record ItemChange(string RecordKey, string Column, object? Value);

public sealed class ItemField : INotifyPropertyChanged
{
    public required string Table { get; init; }
    public required string RecordKey { get; init; }
    public required ItemColumn Column { get; init; }
    public object? Original { get; init; }
    public string Name => Column.Name;
    public string DisplayName => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Name.Replace('_', ' '));
    public string Type => Column.Type;
    public string Group => RecordKey switch
    {
        "localized:name" => "Localized name",
        "localized:description" => "Localized description",
        "items" => "Item properties",
        _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(RecordKey.Replace("item_", "").Replace('_', ' ')) + " properties"
    };
    public bool IsReadOnly => Column.PrimaryKey || Name is "item_id" or "impl_id"
        || (Table == "localized_texts" && Name is "tbl_name" or "tbl_column_name" or "idx");
    private string _value = "";
    private bool _isNull;
    private bool _isEditing;
    public bool IsEditing { get => _isEditing; set { if (_isEditing == value) return; _isEditing = value; Changed(); Changed(nameof(IsLocked)); Changed(nameof(CanSetNull)); } }
    public bool IsLocked => !IsEditing || IsReadOnly;
    public bool CanSetNull => IsEditing && !IsReadOnly && !Column.NotNull;
    public string DisplayValue => IsNull ? "NULL" : Value;
    public string Value { get => _value; set { _value = value; Changed(); Changed(nameof(IsDirty)); Changed(nameof(DisplayValue)); } }
    public bool IsNull { get => _isNull; set { _isNull = value; Changed(); Changed(nameof(IsDirty)); Changed(nameof(DisplayValue)); } }
    public bool IsDirty => IsNull != (Original is null) || (!IsNull && Value != Format(Original));
    public static string Format(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
