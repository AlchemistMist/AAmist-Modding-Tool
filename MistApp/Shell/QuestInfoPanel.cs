// Author: AAmistAI
using MistCore.Localisation;
using System.Windows;
using System.Windows.Controls;
using MistCore.Data.Imaging;
using MistModules.Quests.Services;
using MistCore.DataWindow;
using MistCore.Db.Game.Editing;
using MistUi.Information;
using System.Windows.Documents;
using System.Windows.Media;

namespace MistApp.Shell;

/// <summary>A scrolling quest reference with stages, acts and named targets.</summary>
public sealed class QuestInfoPanel : ScrollViewer
{
    private readonly StackPanel _sections = new();
    private readonly Action<PinnedReference>? _open;
    private readonly IconLoader? _icons;
    public QuestInfoPanel(Action<PinnedReference>? open = null, IconLoader? icons = null)
    {
        _open = open; _icons = icons;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Content = _sections;
    }
    public void Clear(string? message = null)
    {
        _sections.Children.Clear(); _sections.Children.Add(Text(message ?? UiText.Get("Quests.SelectQuestInfoHint"))); ScrollToTop();
    }
    public void Show(QuestInfo info, IReadOnlyDictionary<string, System.Windows.Media.ImageSource?> icons)
    {
        _sections.Children.Clear();
        if (info.Diagnostics is { Count: > 0 })
        {
            var findings = new StackPanel();
            foreach (var finding in info.Diagnostics)
            {
                var text = Text(finding.DisplayText);
                if (finding.Severity is "Broken" or "Disabled") text.SetResourceReference(TextBlock.ForegroundProperty,
                    finding.Severity == "Broken" ? "Theme.Error" : "Theme.QuestDisabled");
                findings.Children.Add(text);
            }
            AddSection(UiText.Get("Quests.QuestIssuesHeading"), findings);
        }
        _sections.Children.Add(Fields(info.Overview.Where(f => f.FieldKey is "detail_id" or "level" or "category_id"), icons));
        AddSection(UiText.Get("Quests.QuestDetailsHeading"), Fields(info.Overview, icons), false);
        if (info.Texts.Count > 0)
        {
            var story = new StackPanel();
            AddTexts(story, info.FormattedTexts, info.Texts);
            AddSection(UiText.Get("Quests.QuestTextHeading"), story);
        }
        AddSection(UiText.Get("Quests.RequiredQuestsHeading"), info.RequiredQuests.Count == 0 ? Text(UiText.Get("Quests.NoRequiredQuests")) : Fields(info.RequiredQuests, icons));
        AddSection(UiText.Get("Quests.RewardsAndXpHeading"), Fields(info.Rewards, icons));
        _sections.Children.Add(new TextBlock { Text = UiText.Get("Quests.QuestStepsHeading"), FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 6) });
        foreach (var step in info.Steps)
        {
            var body = new StackPanel();
            AddTexts(body, step.FormattedTexts, step.Texts);
            if (step.Fields.Count > 0)
            {
                body.Children.Add(Fields(step.Fields.Where(f => f.FieldKey is "npc_id" or "skill_id" && f.Entity is not null), icons));
                body.Children.Add(new Expander { Header = UiText.Get("Quests.QuestComponentDetailsHeading"), Content = Fields(step.Fields, icons), Margin = new Thickness(6, 4, 6, 4) });
            }
            if (step.Requirements.Count > 0)
            {
                body.Children.Add(Text(UiText.Get("Quests.QuestRequirementsHeading"), true));
                body.Children.Add(Fields(step.Requirements, icons));
            }
            for (var index = 0; index < step.Acts.Count; index++)
            {
                var act = step.Acts[index];
                body.Children.Add(Text(UiText.Format("Quests.QuestActHeading", index + 1, act.Name, act.Id, act.Enabled ? "" : UiText.Get("Quests.DisabledHeadingSuffix")), true));
                var visible = act.Fields.Where(f => f.FieldKey is not ("id" or "use_alias" or "quest_act_obj_alias_id" or "grade_id")
                    && (!f.IsTrivial || f.FieldKey is "count" or "exp" or "amount" or "definition" or "point"));
                body.Children.Add(Fields(visible, icons));
                body.Children.Add(new Expander { Header = UiText.Get("Quests.QuestActDetailsHeading"), Content = Fields(act.Fields, icons), Margin = new Thickness(6, 2, 6, 6) });
            }
            if (step.Acts.Count == 0) body.Children.Add(Text(UiText.Get("Quests.NoActsForQuestStep")));
            AddSection(UiText.Format("Quests.QuestStepHeading", step.Name, step.Id), body);
        }
        if (info.Steps.Count == 0) _sections.Children.Add(Text(UiText.Get("Quests.NoQuestSteps")));
        var notes = new StackPanel();
        foreach (var note in info.Notes) notes.Children.Add(Text(note));
        AddSection(UiText.Get("Quests.QuestDefinitionNotesHeading"), notes, false);
        ScrollToTop();
    }
    private void AddSection(string title, FrameworkElement body, bool expanded = true)
        => _sections.Children.Add(new Expander { Header = title, Content = body, IsExpanded = expanded, Margin = new Thickness(0, 0, 8, 12) });
    private static TextBlock Text(string value, bool bold = false) => new()
    {
        Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, bold ? 10 : 4, 6, 4),
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
    };
    private ImageSource? Icon(string? filename) => _icons?.Load(filename) is { } image ? MistUi.MapViewport.DdsBitmap.Create(image) : null;
    private void AddTexts(StackPanel panel, List<FormattedGameText>? formatted, List<string> fallback)
    {
        if (formatted is null) { foreach (var text in fallback) panel.Children.Add(Text(text)); return; }
        foreach (var text in formatted)
        {
            var display = EntityLink.Text(text, _open, Icon); display.Margin = new Thickness(6, 4, 6, 4); panel.Children.Add(display);
        }
        if (formatted.Any(t => t.PlainText != t.Raw))
        {
            var raw = new StackPanel(); foreach (var text in formatted) raw.Children.Add(Text(text.Raw));
            panel.Children.Add(new Expander { Header = UiText.Get("Quests.OriginalGameTextHeading"), Content = raw, Margin = new Thickness(6, 2, 6, 6) });
        }
    }
    private StackPanel Fields(IEnumerable<QuestInfoField> fields, IReadOnlyDictionary<string, System.Windows.Media.ImageSource?> icons)
    {
        var panel = new StackPanel();
        foreach (var field in fields)
        {
            var row = new DockPanel { Margin = new Thickness(6, 3, 6, 3) };
            if (field.Icon is { } filename)
            {
                var image = new Image { Source = icons.GetValueOrDefault(filename), Width = 32, Height = 32, Margin = new Thickness(0, 0, 8, 0), ToolTip = field.Value };
                DockPanel.SetDock(image, Dock.Left); row.Children.Add(image);
            }
            var display = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            display.Inlines.Add(new Run(UiText.Format("Quests.QuestFieldLabelPrefix", field.Label)));
            if (field.Entity is { } entity) display.Inlines.Add(EntityLink.Create(entity, _open, Icon, field.Value));
            else display.Inlines.Add(new Run(field.Value));
            FieldHelp.Apply(display, field.Help);
            row.Children.Add(display);
            panel.Children.Add(row);
        }
        return panel;
    }
    public static IReadOnlyDictionary<string, System.Windows.Media.ImageSource?> LoadIcons(QuestInfo info, IconLoader? loader)
    {
        var fields = info.Overview.Concat(info.RequiredQuests).Concat(info.Rewards)
            .Concat(info.Steps.SelectMany(s => s.Fields.Concat(s.Requirements).Concat(s.Acts.SelectMany(a => a.Fields))));
        return fields.Select(f => f.Icon).OfType<string>().Distinct().ToDictionary(filename => filename,
            filename => loader?.Load(filename) is { } image ? (System.Windows.Media.ImageSource?)MistUi.MapViewport.DdsBitmap.Create(image) : null);
    }
}
