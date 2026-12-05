// Author: AAmistAI
using System.Globalization;
using System.Text.Json.Serialization;
using MistCore.Localisation;

namespace MistCore.Db.Game.Editing;

public sealed record EntityColumn(string Name, string Type, bool NotNull, bool PrimaryKey);
public sealed record EntityRecord(string Table, long Id, List<EntityColumn> Columns, Dictionary<string, object?> Values)
{
    public string Key => $"{Table}:{Id}";
    public string Label => $"{Table} #{Id}";
}
public sealed record EntityDetail(long Id, string Name, List<EntityRecord> Records, List<string> Notes)
{
    /// <summary>Missing or unmapped behavior notes, selected by the graph walker before localising the message.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> BehaviorNotes { get; init; } = [];
}
public sealed record EntitySearchRow(long Id, string Name, string DiagnosticState = "", string DiagnosticText = "");
public sealed record EntityPage(List<EntitySearchRow> Rows, long Total);
public sealed record EntityEdge(string Source, string SourceColumn, string Target, string TargetColumn,
    string? FilterColumn = null, string? FilterValue = null);
public sealed record EntityDispatch(string Source, string TypeColumn, string IdColumn, IReadOnlyDictionary<string, string> Tables);
public sealed record EntityUsage(string Table, string Column);
public sealed record EntityProfile(string Title, string Root, List<EntityEdge> Edges,
    List<EntityDispatch> Dispatches, List<EntityUsage> Usage);

public static class EntityValue
{
    public static string Format(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
    public static long Number(EntityRecord row, string column) => long.TryParse(Format(row.Values.GetValueOrDefault(column)), out var id) ? id : 0;
    public static object? Parse(EntityColumn column, string text, bool isNull, object? original)
    {
        if (isNull)
        {
            if (column.NotNull || column.PrimaryKey) throw new ArgumentException(UiText.Format("Entities.FieldCannotBeNullError", column.Name));
            return null;
        }
        var type = column.Type.ToLowerInvariant();
        if (type.Contains("bool"))
        {
            var flag = text.Trim().ToLowerInvariant() switch
            {
                "t" or "true" or "1" => true,
                "f" or "false" or "0" => false,
                _ => throw new ArgumentException(UiText.Format("Entities.FieldBooleanInputRequiredError", column.Name))
            };
            return original is long or int ? (flag ? 1L : 0L) : flag ? "t" : "f";
        }
        if (type.Contains("int"))
            return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer)
                ? integer : throw new ArgumentException(UiText.Format("Entities.FieldWholeNumberRequiredError", column.Name));
        if (type.Contains("real") || type.Contains("float") || type.Contains("double") || type.Contains("numeric") || type.Contains("decimal"))
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
                ? number : throw new ArgumentException(UiText.Format("Entities.FieldFiniteNumberRequiredError", column.Name));
        return text;
    }
}
