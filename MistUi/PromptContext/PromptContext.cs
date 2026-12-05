// Author: AAmistAI
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace MistUi.PromptContext;

// Providers run only when the context menu opens. A nearer provider can replace the module's game data
// without changing UI identification or another module.
public delegate void PromptProvider(PromptTarget target, PromptFields fields);
public sealed record PromptTarget(FrameworkElement Element, object? Data, DataGridRow? Row, Point? PointerPosition = null)
{
    public T? FindData<T>() where T : class => Data as T ??
        PromptContext.Ancestors(Element).OfType<FrameworkElement>()
            .Select(element => element.DataContext).OfType<T>().FirstOrDefault();
}

public static class PromptContext
{
    public static readonly DependencyProperty ProviderProperty = DependencyProperty.RegisterAttached(
        "Provider", typeof(PromptProvider), typeof(PromptContext));
    public static void SetProvider(DependencyObject element, PromptProvider? value) => element.SetValue(ProviderProperty, value);
    public static PromptProvider? GetProvider(DependencyObject element) => (PromptProvider?)element.GetValue(ProviderProperty);

    // Use this on sensitive UI. It removes the action for this subtree, not its normal menu.
    public static readonly DependencyProperty ExcludeProperty = DependencyProperty.RegisterAttached(
        "Exclude", typeof(bool), typeof(PromptContext));
    public static void SetExclude(DependencyObject element, bool value) => element.SetValue(ExcludeProperty, value);
    public static bool GetExclude(DependencyObject element) => (bool)element.GetValue(ExcludeProperty);

    internal static IEnumerable<DependencyObject> Ancestors(DependencyObject? node)
    {
        for (var depth = 0; node is not null && depth < 128; depth++, node = Parent(node))
            yield return node;
    }

    private static DependencyObject? Parent(DependencyObject node) =>
        (node is Visual or Visual3D ? VisualTreeHelper.GetParent(node) : null) ??
        (node as FrameworkElement)?.Parent ?? (node as FrameworkContentElement)?.Parent ??
        (node as FrameworkElement)?.TemplatedParent ??
        (node is Popup popup ? popup.PlacementTarget : null);

    internal static bool IsExcluded(IEnumerable<DependencyObject> path) =>
        path.Any(e => e is PasswordBox || GetExclude(e));

    public static string Describe(DependencyObject source, Point? pointerPosition = null)
    {
        var path = Ancestors(source).ToArray();
        var fields = new PromptFields();
        if (IsExcluded(path)) return fields.ToString();
        var elements = path.OfType<FrameworkElement>().ToArray();
        if (elements.Length == 0) return fields.ToString();

        var row = elements.OfType<DataGridRow>().FirstOrDefault();
        var cell = elements.OfType<DataGridCell>().FirstOrDefault();
        var element = elements.FirstOrDefault(e => IsNamedAppElement(e) ||
            e is Control && (e.TemplatedParent is null || e is DataGridCell or DataGridRow
                or ListBoxItem or TreeViewItem or DataGridColumnHeader)) ?? elements[0];
        var leaf = elements[0];
        if (!ReferenceEquals(leaf, element) && leaf.TemplatedParent is null &&
            (leaf is Panel or Border || leaf is TextBlock &&
                element is not (ButtonBase or DataGridCell or DataGridColumnHeader or ListBoxItem or TreeViewItem or HeaderedContentControl)))
            element = leaf;
        fields.Add("Window", elements.OfType<Window>().FirstOrDefault()?.Title);
        var view = elements.FirstOrDefault(e => e is UserControl && e.GetType() != typeof(UserControl));
        fields.Add("View", view?.GetType().FullName);
        fields.Add("Control", Identify(element));
        fields.Add("Label", Label(element) ?? (leaf as TextBlock)?.Text);
        fields.Add("Hint", element.ToolTip as string);
        fields.Add("Size (WPF units)", FormattableString.Invariant($"{element.ActualWidth:0.#} × {element.ActualHeight:0.#}"));
        fields.Add("Location", string.Join(" > ", elements.Where(e => IsNamedAppElement(e) || e is UserControl or DataGrid)
            .Take(8).Reverse().Select(Identify)));
        fields.Add("Column", cell?.Column?.Header as string);
        if (!element.IsEnabled) fields.AddValue("Control enabled", false);
        switch (element)
        {
            case ComboBox combo:
                // WPF resolves this from DisplayMemberPath/TextSearch, so use the
                // visible label rather than a record's ToString or its internal ID.
                fields.Add("Selected option", combo.SelectedIndex < 0 ? "(none)" :
                    !string.IsNullOrWhiteSpace(combo.Text) ? combo.Text :
                    combo.SelectionBoxItem as string ?? $"Option {combo.SelectedIndex + 1}");
                break;
            case ToggleButton toggle:
                fields.AddValue("Checked", toggle.IsChecked);
                break;
            case Expander expander:
                fields.AddValue("Expanded", expander.IsExpanded);
                break;
            case Slider slider:
                fields.AddValue("Value", slider.Value);
                break;
        }

        var data = elements.Select(e => e.DataContext).FirstOrDefault(d => d is not null && d != DependencyProperty.UnsetValue);
        if (row is not null && (data is null || ReferenceEquals(data, row.DataContext))) data = row.Item;
        else if (elements.FirstOrDefault(e => e is ListViewItem or ListBoxItem or TreeViewItem) is ContentControl container
                 && (data is null || ReferenceEquals(data, container.DataContext))) data = container.Content;
        if (data is ISearchResultSlot slot) data = slot.Value;
        var provider = elements.Select(GetProvider).FirstOrDefault(p => p is not null);
        if (provider is not null)
        {
            try { var pointer = pointerPosition;
                if (pointer is not null && source is Visual origin && !ReferenceEquals(source, element))
                    pointer = origin.TransformToAncestor(element).Transform(pointer.Value);
                provider(new PromptTarget(element, data, row, pointer), fields); }
            catch (Exception error) { Trace.TraceWarning($"Copy for Prompt provider failed: {error.GetType().Name}"); }
        }
        else
        {
            if (data is not null and not DependencyObject) fields.Add("Data type", data.GetType().FullName);
            if (row is not null) AddVisibleCells(fields, row);
            else
            {
                if (data is not null) fields.AddValue("Bound value", data);
                if (elements.OfType<ListBoxItem>().FirstOrDefault() is { } listItem)
                {
                    var owner = ItemsControl.ItemsControlFromItemContainer(listItem);
                    if (owner is not null) fields.AddValue("Row index (zero-based)", owner.ItemContainerGenerator.IndexFromContainer(listItem));
                    var visited = 0;
                    AddVisibleListText(listItem, fields, ref visited);
                }
            }
        }
        return fields.ToString();
    }

    private static void AddVisibleListText(DependencyObject node, PromptFields fields, ref int visited)
    {
        if (++visited > 100 || GetExclude(node) || node is PasswordBox ||
            node is UIElement { Visibility: not Visibility.Visible }) return;
        if (node is TextBlock text) { fields.Add("Row text", text.Text); return; }
        if (node is TextBox { IsReadOnly: true } box) { fields.Add("Row text", box.Text); return; }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node) && visited < 100; i++)
            AddVisibleListText(VisualTreeHelper.GetChild(node, i), fields, ref visited);
    }

    private static bool IsNamedAppElement(FrameworkElement e) =>
        e.TemplatedParent is null && (!string.IsNullOrEmpty(e.Name) || !string.IsNullOrEmpty(AutomationProperties.GetAutomationId(e)));

    private static string Identify(FrameworkElement e)
    {
        var id = AutomationProperties.GetAutomationId(e);
        var name = e.TemplatedParent is null ? e.Name : "";
        return e.GetType().Name + (name.Length == 0 ? "" : " #" + name)
            + (id.Length == 0 || id == name ? "" : " [automation: " + id + "]");
    }

    private static string? Label(FrameworkElement e)
    {
        var name = AutomationProperties.GetName(e);
        return !string.IsNullOrWhiteSpace(name) ? name : e switch
        {
            HeaderedContentControl { Header: string header } => header,
            HeaderedItemsControl { Header: string header } => header,
            ContentControl { Content: string content } => content,
            TextBlock text => text.Text,
            _ => null
        };
    }

    // Only inspect realized visuals. Never enumerate ItemsSource or evaluate model properties.
    private static void AddVisibleCells(PromptFields fields, DataGridRow row)
    {
        var visited = 0;
        var count = 0;
        Walk(row);
        void Walk(Visual node)
        {
            if (++visited > 180 || count >= 16 || !CanRead(node) || node is DataGrid) return;
            if (node is DataGridCell cell)
            {
                count++;
                var content = cell.Content;
                var value = FindText(content as Visual, 0);
                fields.Add("Cell " + (cell.Column?.Header as string ?? (cell.Column?.DisplayIndex + 1)?.ToString()), value);
                return;
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node) && visited < 180 && count < 16; i++)
                if (VisualTreeHelper.GetChild(node, i) is Visual child) Walk(child);
        }
        string? FindText(Visual? node, int depth)
        {
            if (node is null || depth > 8 || ++visited > 180 || !CanRead(node)) return null;
            if (node is TextBlock text) return text.Text;
            if (node is TextBox { IsReadOnly: true } box) return box.Text;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node) && visited < 180; i++)
                if (VisualTreeHelper.GetChild(node, i) is Visual child && FindText(child, depth + 1) is { } value) return value;
            return null;
        }
        static bool CanRead(Visual node) => node is not PasswordBox &&
            node is not UIElement { Visibility: not Visibility.Visible } && !GetExclude(node);
    }
}
