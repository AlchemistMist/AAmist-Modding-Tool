// Author: AAmistAI
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace MistApp.Equipment;

/// <summary>One exact planned change, not a count or a truncated example.</summary>
public sealed record EquipmentApplyReviewChange(string Action, string Subject, string Before, string After, string Details);

/// <summary>
/// A detached review snapshot. The executor must apply this plan's identity,
/// not silently generate a different plan after confirmation.
/// </summary>
public sealed class EquipmentApplyReviewPlan
{
    public string PlanId { get; }
    public string SourceRevision { get; }
    public string GameRoot { get; }
    public string CompactPath { get; }
    public string BackupDirectory { get; }
    public bool IsComplete { get; }
    public ReadOnlyCollection<EquipmentApplyReviewChange> Changes { get; }
    public ReadOnlyCollection<string> Blockers { get; }

    public EquipmentApplyReviewPlan(string planId, string sourceRevision, string gameRoot,
        string compactPath, string backupDirectory, bool isComplete,
        IEnumerable<EquipmentApplyReviewChange> changes, IEnumerable<string> blockers)
    {
        PlanId = planId;
        SourceRevision = sourceRevision;
        GameRoot = gameRoot;
        CompactPath = compactPath;
        BackupDirectory = backupDirectory;
        IsComplete = isComplete;
        Changes = Array.AsReadOnly(changes.ToArray());
        Blockers = Array.AsReadOnly(blockers.ToArray());
    }
}

/// <summary>
/// Review only. This window never writes assets or databases. Its read-only
/// validator checks for a stale plan on confirmation. The eventual executor
/// must recheck under its write lock before changing anything.
/// </summary>
public sealed class EquipmentApplyReviewWindow : Window
{
    private readonly EquipmentApplyReviewPlan plan;
    private readonly Func<Task<IReadOnlyList<string>>>? revalidate;
    private readonly Button confirm = new() { Content = "Confirm Apply", Padding = new Thickness(18, 7, 18, 7), Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly ListBox blockers = new() { MaxHeight = 150, Margin = new Thickness(0, 0, 0, 8) };
    private bool validating;

    public EquipmentApplyReviewPlan ReviewedPlan => plan;

    public EquipmentApplyReviewWindow(EquipmentApplyReviewPlan plan,
        Func<Task<IReadOnlyList<string>>>? revalidate = null)
    {
        this.plan = plan;
        this.revalidate = revalidate;
        Title = "Review changes - Apply to game assets";
        Width = 1200;
        Height = 780;
        MinWidth = 800;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new Thickness(16) };
        var blockerText = new FrameworkElementFactory(typeof(TextBlock));
        blockerText.SetBinding(TextBlock.TextProperty, new Binding("."));
        blockerText.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        blockers.ItemTemplate = new DataTemplate { VisualTree = blockerText };
        ScrollViewer.SetHorizontalScrollBarVisibility(blockers, ScrollBarVisibility.Disabled);
        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top);
        header.Children.Add(new TextBlock { Text = "Review all planned changes", FontSize = 20, FontWeight = FontWeights.SemiBold });
        header.Children.Add(Line("Game assets: " + plan.GameRoot));
        header.Children.Add(Line("Compact DB: " + plan.CompactPath));
        header.Children.Add(Line("Backup location: " + plan.BackupDirectory));
        header.Children.Add(Line($"{plan.Changes.Count:N0} changes. Select rows and press Ctrl+C to copy their values."));
        header.Children.Add(status);
        header.Children.Add(blockers);
        root.Children.Add(header);

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(18, 7, 18, 7) };
        cancel.Click += (_, _) => DialogResult = false;
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(Line("Nothing is applied until you confirm. Cancel leaves game assets and databases unchanged."));
        root.Children.Add(footer);

        var grid = new DataGrid
        {
            ItemsSource = plan.Changes,
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            EnableRowVirtualization = true,
            EnableColumnVirtualization = true,
            SelectionMode = DataGridSelectionMode.Extended,
            ClipboardCopyMode = DataGridClipboardCopyMode.IncludeHeader,
            HeadersVisibility = DataGridHeadersVisibility.Column
        };
        VirtualizingPanel.SetScrollUnit(grid, ScrollUnit.Pixel);
        // One scrolling list containing the complete snapshot. Virtualization
        // reduces visual work; it does not remove or paginate review entries.
        AddColumn("Action", nameof(EquipmentApplyReviewChange.Action), 140);
        AddColumn("File / DB record", nameof(EquipmentApplyReviewChange.Subject), 250);
        AddColumn("Before", nameof(EquipmentApplyReviewChange.Before), 330);
        AddColumn("After", nameof(EquipmentApplyReviewChange.After), 330);
        AddColumn("Details", nameof(EquipmentApplyReviewChange.Details), 280);
        root.Children.Add(grid);
        Content = root;

        var problems = plan.Blockers.ToList();
        if (!plan.IsComplete) problems.Add("This plan is incomplete. Apply is not available.");
        if (revalidate == null) problems.Add("Apply is not connected. This window is review-only.");
        if (plan.Changes.Count == 0) problems.Add("There are no changes to apply.");
        ShowProblems(problems);
        confirm.Click += Confirm;
        Closing += (_, e) => { if (validating) e.Cancel = true; };

        void AddColumn(string title, string property, double width)
        {
            var textStyle = new Style(typeof(TextBlock));
            textStyle.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
            textStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(property)));
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = title,
                Binding = new Binding(property),
                Width = new DataGridLength(width),
                ElementStyle = textStyle
            });
        }
    }

    private static TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 8, 0) };

    private void ShowProblems(IReadOnlyList<string> problems)
    {
        blockers.ItemsSource = problems;
        blockers.Visibility = problems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        confirm.IsEnabled = problems.Count == 0;
        status.Text = problems.Count > 0
            ? "Apply is blocked. Resolve the issues and generate a fresh review."
            : "Review the full list below. File paths and DB values are shown before and after each change.";
    }

    private async void Confirm(object sender, RoutedEventArgs e)
    {
        if (!confirm.IsEnabled || revalidate == null || validating) return;
        validating = true;
        confirm.IsEnabled = false;
        status.Text = "Checking that the reviewed plan is still current...";
        try
        {
            var problems = await revalidate();
            if (problems.Count > 0)
            {
                ShowProblems(problems);
                return;
            }
            validating = false;
            DialogResult = true;
        }
        catch (Exception error)
        {
            ShowProblems(new[] { "Could not validate the reviewed plan: " + error.Message });
        }
        finally
        {
            validating = false;
        }
    }
}
