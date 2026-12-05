// Author: AAmistAI
using MistCore.Localisation;

namespace MistModules.Items.Services;

/// <summary>Display text for known schema fields and CSV columns; never changes the underlying keys.</summary>
internal static class ItemDisplayText
{
    public static string AhBotColumnHeading(string column)
        => UiText.GetOrDefault("Items.AhBotColumn" + column, column);

    public static string ItemTypeLabel(string type)
        => UiText.GetOrDefault("Items.Type" + KeySuffix(type), type);

    public static string FieldLabel(string column) => column switch
    {
        "id" => UiText.Get("Common.Id"),
        "name" => UiText.Get("Common.Name"),
        "description" or "desc" => UiText.Get("Common.Description"),
        "level" => UiText.Get("Common.Level"),
        "useAsStat" => UiText.Get("Items.FieldUseAsStat"),
        _ => UiText.GetOrDefault("Items.Field" + KeySuffix(column), column)
    };

    public static string RelationshipLabel(string sourceField, string englishFallback)
        => UiText.GetOrDefault("Items.Relationship" + KeySuffix(sourceField), englishFallback);

    public static string PropertyGroupLabel(string recordKey) => recordKey switch
    {
        "localized:name" => UiText.Get("Items.LocalizedItemNamePropertyGroup"),
        "localized:description" => UiText.Get("Items.LocalizedItemDescriptionPropertyGroup"),
        _ => UiText.GetOrDefault("Items.PropertyGroup" + KeySuffix(recordKey),
            UiText.Format("Items.ItemPropertiesGroupFallback", recordKey))
    };

    private static string KeySuffix(string id) => string.Concat(id.Split('_', StringSplitOptions.RemoveEmptyEntries)
        .Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
}
