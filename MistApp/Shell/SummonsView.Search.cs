// Author: AAmistAI
using MistCore.Localisation;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MistModules.Npcs.Services;

namespace MistApp.Shell;

public sealed partial class SummonsView
{
    private void MakeList()
    {
        list.ItemsSource = rows;
        VirtualizingPanel.SetIsVirtualizing(list, true);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(list, true);
        AddColumn(UiText.Get("Common.Name"), nameof(ModelRow.Label), new(2, DataGridLengthUnitType.Star), 100);
        AddColumn(UiText.Get("Npcs.SummonsModelIdentifierColumn"), nameof(ModelRow.ModelId), new(66), 59);
        AddColumn(UiText.Get("Npcs.SummonsGroupColumn"), nameof(ModelRow.GroupLabel), new(1, DataGridLengthUnitType.Star), 72);
        AddColumn(UiText.Get("Npcs.SummonsFamilyColumn"), nameof(ModelRow.FamilyLabel), new(1, DataGridLengthUnitType.Star), 64);
        list.LoadingRow += (_, e) =>
        {
            e.Row.SetBinding(ToolTipProperty, new Binding(nameof(ModelRow.Hover)));
            ToolTipService.SetShowDuration(e.Row, 30000);
        };
        list.Sorting += (_, e) =>
        {
            e.Handled = true;
            var column = (ResultColumn)e.Column.DisplayIndex;
            sortDescending = column == sortColumn && !sortDescending;
            sortColumn = column;
            Refresh();
        };
    }

    private void AddColumn(string header, string property, DataGridLength width, double minimum)
    {
        var text = new Style(typeof(TextBlock));
        text.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        list.Columns.Add(new DataGridTextColumn { Header = header, Binding = new Binding(property), SortMemberPath = property,
            ElementStyle = text, Width = width, MinWidth = minimum });
    }

    private async Task InitializeAsync()
    {
        initialized = true;
        count.Text = UiText.Get("Npcs.SummonsLoadingModels");
        try
        {
            models = await Task.Run(catalogue.ReadModels);
            foreach (var pair in appDb.ReadSummonModelAnnotations()) annotations.Add(pair.Key, pair.Value);
            ApplyState(pendingState ?? new("", "Mounts", null, null, null));
            pendingState = null;
        }
        catch (Exception error)
        {
            count.Text = UiText.Get("Npcs.SummonsModelLoadFailed");
            previewStatus.Text = error.Message;
        }
    }

    private void SetChoices()
    {
        var oldFamily = (family.SelectedItem as FilterChoice)?.Value;
        var oldGroup = (groups.SelectedItem as FilterChoice)?.Value;
        family.ItemsSource = new[] { new FilterChoice(UiText.Get("Npcs.SummonsAllFamiliesFilter"), null) }.Concat(models.SelectMany(m => m.Families)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).Select(s => new FilterChoice(s, s))).ToArray();
        groups.ItemsSource = new[] { new FilterChoice(UiText.Get("Npcs.SummonsAllGroupsFilter"), null), new FilterChoice(UiText.Get("Npcs.SummonsUngroupedModelLabel"), "") }
            .Concat(models.Select(m => Annotation(m.Id).Group).Where(s => s.Length != 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
                .Select(s => new FilterChoice(s == "Ungrouped" ? UiText.Get("Npcs.SummonsNamedUngroupedChoice") : s, s))).ToArray();
        PickChoice(family, oldFamily);
        PickChoice(groups, oldGroup);
    }

    private void Refresh(long? keepId = null)
    {
        if (changing) return;
        keepId ??= selected?.Id;
        changing = true;
        try
        {
            var kind = type.SelectedIndex switch { 1 => SummonKind.Mount, 2 => SummonKind.BattlePet, 3 => SummonKind.Npc, _ => (SummonKind)0 };
            var group = (groups.SelectedItem as FilterChoice)?.Value;
            var familyName = (family.SelectedItem as FilterChoice)?.Value;
            var query = search.Text.Trim();
            var filtered = models.Where(m => (kind == 0 || (m.Kinds & kind) != 0) &&
                    (familyName == null || m.Families.Contains(familyName, StringComparer.OrdinalIgnoreCase)))
                .Select(m => new ModelRow(m, Annotation(m.Id).Group))
                .Where(r => (group == null || r.Group.Equals(group, StringComparison.OrdinalIgnoreCase)) &&
                    r.Matches(query, Annotation(r.Model.Id).Notes));
            IOrderedEnumerable<ModelRow> SortText(Func<ModelRow, string> key) => sortDescending
                ? filtered.OrderByDescending(key, StringComparer.OrdinalIgnoreCase)
                : filtered.OrderBy(key, StringComparer.OrdinalIgnoreCase);
            var sorted = sortColumn switch
            {
                ResultColumn.ModelId => sortDescending ? filtered.OrderByDescending(r => r.ModelId) : filtered.OrderBy(r => r.ModelId),
                ResultColumn.Group => SortText(r => r.GroupLabel),
                ResultColumn.Family => SortText(r => r.FamilyLabel),
                _ => SortText(r => r.Label)
            };
            matches = sorted.ThenBy(r => r.Label, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.ModelId).ToArray();
            foreach (var column in list.Columns)
                column.SortDirection = column.DisplayIndex == (int)sortColumn
                    ? sortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending : null;
            list.SelectedIndex = -1;
            rows.Clear();
            AppendBatch();
            var index = keepId == null ? -1 : Array.FindIndex(matches, r => r.Model.Id == keepId);
            while (index >= rows.Count) AppendBatch();
            if (index >= 0)
            {
                list.SelectedIndex = index;
                list.ScrollIntoView(rows[index]);
            }
            else if (rows.Count > 0) list.ScrollIntoView(rows[0]);
        }
        finally { changing = false; }
        var next = (list.SelectedItem as ModelRow)?.Model;
        if (next?.Id != selected?.Id) _ = SelectAsync(next);
    }

    private void AppendBatch()
    {
        filling = true;
        try
        {
            var end = Math.Min(rows.Count + BatchSize, matches.Length);
            while (rows.Count < end) rows.Add(matches[rows.Count]);
            count.Text = rows.Count < matches.Length ? UiText.Format("Npcs.SummonsPartialModelResultCount", rows.Count,matches.Length) : UiText.Format("Npcs.SummonsModelResultCount", matches.Length);
        }
        finally { filling = false; }
    }

    private static void PickChoice(ComboBox combo, string? value)
        => combo.SelectedItem = combo.Items.OfType<FilterChoice>().FirstOrDefault(c => string.Equals(c.Value, value, StringComparison.OrdinalIgnoreCase)) ?? combo.Items[0];

    private sealed record FilterChoice(string Label, string? Value) { public override string ToString() => Label; }
    private enum ResultColumn { Name, ModelId, Group, Family }

    private sealed record ModelRow(SummonModel Model, string Group)
    {
        public string Label => Model.Name;
        public long ModelId => Model.Id;
        public string GroupLabel => Group.Length == 0 ? UiText.Get("Npcs.SummonsUngroupedModelLabel") : Group;
        public string FamilyLabel => string.Join(", ", Model.Families);
        public string Hover => UiText.Format("Npcs.SummonsModelTooltipHeading", Model.ModelName,Model.Id) + (Model.Items.Count == 0
            ? UiText.Get("Npcs.SummonsNoLinkedItems") : UiText.Format("Npcs.SummonsLinkedItemsTooltip", string.Join("\n", Model.Items.Select(i => i.Label))));
        public bool Matches(string query, string notes)
        {
            bool Contains(string value) => value.Contains(query, StringComparison.OrdinalIgnoreCase);
            return query.Length == 0 ||
                new[] { Model.Name, Model.ModelName, Model.Path, Group, notes, Model.Id.ToString() }.Any(Contains) ||
                Model.NpcNames.Any(Contains) || Model.Families.Any(Contains) || Model.Items.Any(i => Contains(i.Label));
        }
    }
}
