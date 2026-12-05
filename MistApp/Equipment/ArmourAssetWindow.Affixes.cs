// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using PromptTargetContext = MistUi.PromptContext.PromptContext;

namespace MistApp.Equipment;

public partial class ArmourAssetWindow
{
    private string[][] _affixGroups = [];
    private int _affixRequest;
    private readonly HashSet<string> _checkedAffixes = new(Paths);
    private WearableAffixFilterWindow? _affixFilterWindow;
    private bool HasAffixQuery => _affixGroups.Length > 0 || _checkedAffixes.Count > 0;

    private const int AffixColourCount = 12;

    public sealed record AffixLine(string[] Tokens, IReadOnlyDictionary<string, Brush?> Colours, string Prefix = "");

    public static readonly DependencyProperty AffixLineProperty = DependencyProperty.RegisterAttached(
        "AffixLine", typeof(AffixLine), typeof(ArmourAssetWindow),
        new PropertyMetadata(null, (target, change) => RenderAffixLine((TextBlock)target, (AffixLine?)change.NewValue)));

    public static AffixLine? GetAffixLine(TextBlock target) => (AffixLine?)target.GetValue(AffixLineProperty);
    public static void SetAffixLine(TextBlock target, AffixLine? value) => target.SetValue(AffixLineProperty, value);

    private static void RenderAffixLine(TextBlock target, AffixLine? line)
    {
        target.Inlines.Clear();
        if (line is null) return;
        if (line.Prefix.Length > 0) target.Inlines.Add(new Run(line.Prefix));
        for (var i = 0; i < line.Tokens.Length; i++)
        {
            if (i > 0) target.Inlines.Add(new Run(", "));
            var token = line.Tokens[i];
            var run = new Run(token);
            if (line.Colours.TryGetValue(token, out var colour) && colour is not null)
                run.Foreground = colour;
            target.Inlines.Add(run);
        }
    }

    private sealed record AffixResult(WearableAffixMatch Match, string Race, IReadOnlyDictionary<string, Brush?> Colours)
    {
        public string Title => $"{Match.Set.Name} | {Race} {(Match.Piece.Gender == "m" ? "M" : "F")}";
        public string CdfName => Path.GetFileName(Match.Piece.Path);
        public string Tokens => string.Join(", ", Match.Affixes);
        public AffixLine HighlightedTokens => new(Match.Affixes, Colours);
        public string Details => UiText.Format("Equipment.ArmourBrowser.AffixMatchEvidence", Title, Match.Set.FolderId, Match.Piece.Path, Match.Chr, string.Join(", ", Match.OriginalNames), Tokens);
    }

    private void SetAffixRaces(WearableBrowserRace[] options)
    {
        var prior = (AffixRace.SelectedItem as WearableBrowserRace)?.Code ?? DefaultRace;
        AffixRace.ItemsSource = options;
        AffixRace.SelectedItem = options.FirstOrDefault(option => option.Code == prior);
    }

    private async void AffixTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || !ReferenceEquals(e.OriginalSource, BrowserTabs) || BrowserTabs.SelectedItem != AffixTab) return;
        await PrepareAffixTabAsync();
    }

    private async Task PrepareAffixTabAsync()
    {
        if (_snapshot is not { } snapshot || _closed) return;
        if (HasAffixQuery) { await SearchAffixesAsync(); return; }
        var request = ++_affixRequest;
        AffixStatus.Text = UiText.Get("Equipment.AssetBrowser.IndexingOriginalChrNamesStatus");
        try
        {
            await _live.Affixes(snapshot);
            if (!_closed && request == _affixRequest) AffixStatus.Text = UiText.Get("Equipment.ArmourBrowser.EnterAffixesOrSearchSelectedHint");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!_closed && request == _affixRequest) AffixStatus.Text = ex.Message; }
    }

    private async void FindAffixes(object sender, RoutedEventArgs e) => await FindTypedAffixesAsync();
    private async void AffixQueryKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true; await FindTypedAffixesAsync();
    }
    private async Task FindTypedAffixesAsync(string? emptyMessage = null)
    {
        _affixGroups = AffixQuery.Text.Split(';').Select(ChrOriginalNames.Affixes)
            .Where(group => group.Length > 0).ToArray();
        if (!HasAffixQuery)
        {
            _affixRequest++; AffixResults.ItemsSource = null;
            AffixStatus.Text = emptyMessage ?? UiText.Get("Equipment.ArmourBrowser.EnterCompleteAffixHint");
            return;
        }
        await SearchAffixesAsync();
    }

    private async void FindSelectedAffixes(object sender, RoutedEventArgs e)
    {
        if (_focused is not { Blank: false } piece || _snapshot is not { } snapshot) return;
        var request = ++_affixRequest;
        AffixStatus.Text = UiText.Get("Equipment.ArmourBrowser.ReadingSelectedPieceAffixesStatus");
        try
        {
            var index = await _live.Affixes(snapshot);
            if (_closed || request != _affixRequest || !ReferenceEquals(snapshot, _snapshot)) return;
            // Keep separate mesh groups so the same text also works in Exact affix set mode.
            AffixQuery.Text = string.Join("; ", index.AffixesFor(piece.Path).Select(group => string.Join(", ", group)));
            await FindTypedAffixesAsync(UiText.Get("Equipment.ArmourBrowser.NoAffixesOnSelectedPiece"));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!_closed && request == _affixRequest) AffixStatus.Text = ex.Message; }
    }

    private async void AffixFiltersChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initializing && HasAffixQuery) await SearchAffixesAsync();
    }

    private async void AffixGenderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        UpdateAffixFilterButtons();
        await SearchAffixesAsync();
    }

    private async void OpenAffixFilters(object sender, RoutedEventArgs e)
    {
        if (_affixFilterWindow is not { } window)
        {
            window = _affixFilterWindow = new();
            window.Closed += (_, _) => _affixFilterWindow = null;
            window.FilterChanged += async (affix, enabled) =>
            {
                if (enabled) _checkedAffixes.Add(affix);
                else _checkedAffixes.Remove(affix);
                UpdateAffixFilterButtons();
                await SearchAffixesAsync();
            };
            window.Show();
            await LoadAffixFiltersAsync();
        }
        else
        {
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }
    }

    private async Task LoadAffixFiltersAsync()
    {
        if (_snapshot is not { } snapshot || _affixFilterWindow is not { } window) return;
        window.SetStatus(UiText.Get("Equipment.AssetBrowser.IndexingOriginalChrNamesStatus"));
        try
        {
            var index = await _live.Affixes(snapshot);
            if (ReferenceEquals(_snapshot, snapshot) && ReferenceEquals(_affixFilterWindow, window))
                window.SetAffixes(index.AvailableAffixes, _checkedAffixes);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (ReferenceEquals(_snapshot, snapshot) && ReferenceEquals(_affixFilterWindow, window))
                window.SetStatus(ex.Message);
        }
    }

    private void UpdateAffixFilterButtons()
    {
        AffixPopOutButton.Content = _checkedAffixes.Count == 0 ? UiText.Get("Equipment.ArmourBrowser.AffixFiltersWindowButton") : UiText.Format("Equipment.ArmourBrowser.AffixFiltersButtonWithCount", _checkedAffixes.Count);
        ClearAffixFiltersButton.IsEnabled = _checkedAffixes.Count > 0 || AffixGender.SelectedIndex > 0;
    }

    private async void ClearAffixFilters(object sender, RoutedEventArgs e)
    {
        _checkedAffixes.Clear();
        _affixFilterWindow?.ClearChecks();
        if (AffixGender.SelectedIndex != 0)
        {
            AffixGender.SelectedIndex = 0; // SelectionChanged updates the buttons and reruns the search.
            return;
        }
        UpdateAffixFilterButtons();
        await SearchAffixesAsync();
    }

    private async Task SearchAffixesAsync()
    {
        if (_snapshot is not { } snapshot || _closed) return;
        var request = ++_affixRequest;
        if (!HasAffixQuery)
        {
            AffixResults.ItemsSource = null;
            AffixStatus.Text = UiText.Get("Equipment.ArmourBrowser.EnterAffixesOrSearchSelectedHint");
            return;
        }
        var groups = _affixGroups;
        var filters = _checkedAffixes.ToArray();
        var gender = AffixGender.SelectedValue as string;
        var exact = AffixMatchMode.SelectedIndex == 1;
        var race = (AffixRace.SelectedItem as WearableBrowserRace)?.Code ?? DefaultRace;
        AffixStatus.Text = UiText.Get("Equipment.ArmourBrowser.FindingMatchingWearablesStatus");
        try
        {
            var index = await _live.Affixes(snapshot);
            if (_closed || request != _affixRequest) return;
            var rows = await Task.Run(() => index.Search(groups, exact, race == AllRaceCode ? null : race, gender, filters));
            if (_closed || request != _affixRequest) return;
            var terms = groups.SelectMany(group => group).Concat(filters).Distinct(Paths).ToArray();
            var colours = new Dictionary<string, Brush?>(Paths);
            for (var i = 0; i < terms.Length; i++)
                colours.Add(terms[i], TryFindResource($"Theme.AffixMatch.{i % AffixColourCount}") as Brush);
            RenderAffixLine(AffixStatus, new(terms, colours, UiText.Format("Equipment.ArmourBrowser.AffixMatchCountPrefix", rows.Length)));
            AffixResults.ItemsSource = rows.Select(row => new AffixResult(row, RaceName(row.Piece.Race), colours)).ToArray();
            FindScroll(AffixResults)?.ScrollToTop();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!_closed && request == _affixRequest) AffixStatus.Text = ex.Message; }
    }

    private async void AffixResultSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_closed || AffixResults.SelectedItem is not AffixResult result) return;
        var match = result.Match;
        if (_selected.Count != 1 || !IsSelected(match.Piece))
        {
            ClearSelection();
            ChoosePreviewPiece(match.Piece, toggle: false);
        }
        await FocusPieceAsync(match.Set, match.Piece);
    }

    private void InstallAffixPrompt()
    {
        PromptTargetContext.SetProvider(AffixResults, (target, fields) =>
        {
            if (target.FindData<AffixResult>() is not { } result) return;
            AddPiecePrompt(fields, result.Match.Set, result.Match.Piece);
            fields.Add("CHR", result.Match.Chr);
            fields.Add("Original CHR names", string.Join(", ", result.Match.OriginalNames));
            fields.Add("Affixes", result.Tokens);
        });
    }
}
