// Author: AAmistAI
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows;
using MistCore.DataWindow;
using MistCore.Db.Game.Editing;
using MistCore.Localisation;

namespace MistUi.Information;

public static class EntityLink
{
    public static Hyperlink Create(EntityInformation entity, Action<PinnedReference>? open,
        Func<string?, ImageSource?>? icon = null, string? text = null)
    {
        var link = new Hyperlink(new Run(text ?? UiText.Format("Entities.DefinitionNameWithId", entity.Name, entity.Reference.Id)));
        link.Tag = entity.Reference;
        link.SetResourceReference(TextElement.ForegroundProperty, "Theme.Link");
        link.IsEnabled = open is not null && entity.Exists;
        link.Click += (_, _) => open?.Invoke(entity.Reference);
        var preview = new StackPanel { MaxWidth = 340 };
        if (entity.Icon is { } filename && icon?.Invoke(filename) is { } image)
            preview.Children.Add(new Image { Source = image, Width = 40, Height = 40, HorizontalAlignment = HorizontalAlignment.Left });
        preview.Children.Add(new TextBlock { Text = UiText.Format("Entities.InspectorEntityPreviewTitle", entity.Name, entity.Reference.Table, entity.Reference.Id), TextWrapping = TextWrapping.Wrap });
        foreach (var key in new[] { "level", "description", "desc" })
            if (entity.Values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(EntityValue.Format(value)))
                preview.Children.Add(new TextBlock { Text = UiText.Format("Entities.InspectorFieldWithValue", GameInformationReader.FieldCaption(key), EntityValue.Format(value)), TextWrapping = TextWrapping.Wrap, MaxHeight = 100 });
        preview.Children.Add(new TextBlock { Text = UiText.Get(entity.Exists ? "Entities.InspectDefinitionLinkHint" : "Entities.UnavailableDefinitionLinkHint"), Margin = new Thickness(0, 5, 0, 0) });
        link.ToolTip = preview;
        ToolTipService.SetShowOnDisabled(link, true);
        return link;
    }
    public static TextBlock Text(FormattedGameText text, Action<PinnedReference>? open, Func<string?, ImageSource?>? icon = null)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap };
        foreach (var part in text.Parts)
            block.Inlines.Add(part.Entity is { } entity ? (Inline)Create(entity, open, icon, part.Text) : new Run(part.Text));
        return block;
    }
}
