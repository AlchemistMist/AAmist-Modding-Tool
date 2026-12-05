// Author: AAmistAI
using MistCore.Localisation;
using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MistCore.Combat;
using MistCore.Data.Imaging;
using MistCore.Db.Game.Editing;
using MistModules.Contracts;

namespace MistModules.Simulator.Layout;

public partial class SkillSimulatorView : UserControl, IDataWindowSessionContent
{
    private readonly ISkillSimulationSource _source;
    private readonly ObservableCollection<SkillSearchResult> _rows = [];
    private readonly IconLoader? _icons;
    private SimulationSkill? _skill;
    private bool _ready, _setting, _hasMore, _paging;
    private int _searchVersion, _selectionVersion, _operations;
    private long _total;
    private string _appliedQuery = "";
    private long? _appliedAbility;
    private bool _appliedNpc;
    private SimulatorState? _restore;
    public bool IsBusy => _operations > 0;
    private SimulatorNumber[] Inputs => [AbLevel, CharacterLevel, Melee, Ranged, Magic, Heal, Offhand, MeleeExtra, RangedExtra, MagicExtra, HealExtra, Spread, WeaponSpeed];

    public SkillSimulatorView(ISkillSimulationSource source, IconLoader? icons = null)
    {
        _source = source;
        _icons = icons;
        InitializeComponent();
        Skills.ItemsSource = _rows;
        Skills.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(Skills_ScrollChanged));
        Loaded += OnLoaded;
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_ready) return;
        _operations++;
        try
        {
            var abilities = await Task.Run(_source.GetSimulationAbilities);
            _setting = true;
            Ability.ItemsSource = abilities;
            Ability.SelectedItem = abilities.FirstOrDefault(a => a.Id == _restore?.AbilityId) ?? abilities.FirstOrDefault();
            if (_restore is { } saved)
            {
                Query.Text = saved.Query; NpcOnly.IsChecked = saved.NpcOnly;
                ApplyInputs(saved.Inputs);
            }
            _setting = false; _ready = true;
            var restore = _restore; _restore = null;
            await SearchAsync();
            if (restore?.SkillId is { } id) await SelectAsync(id);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { _setting = false; _operations--; }
    }
    private async void Filters_Changed(object sender, RoutedEventArgs e)
    { if (_ready && !_setting) await SearchAsync(); }
    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync();
    private async void Query_KeyDown(object sender, KeyEventArgs e)
    { if (e.Key == Key.Enter) { e.Handled = true; await SearchAsync(); } }

    private async Task SearchAsync()
    {
        if (!_ready) return;
        var version = ++_searchVersion;
        ++_selectionVersion;
        _appliedQuery = Query.Text.Trim();
        _appliedAbility = (Ability.SelectedItem as SimulationAbility)?.Id;
        _appliedNpc = NpcOnly.IsChecked == true;
        var query = _appliedQuery; var ability = _appliedAbility; var npc = _appliedNpc;
        _hasMore = false; _rows.Clear(); _skill = null;
        Title.Text = UiText.Get("Simulator.SkillDamageHealingHeading");
        Timing.Text = UiText.Get("Simulator.ChooseSkillPreviewHint");
        Hits.ItemsSource = null; Notes.ItemsSource = null; Rank.Text = "";
        BaseRankHint.Text = UiText.Get("Simulator.ChooseSkillForBaseRankHint");
        Count.Text = UiText.Get("Simulator.LoadingSkillsStatus"); _operations++;
        try
        {
            var (page, rows) = await Task.Run(() => SearchRows(query, ability, npc));
            if (version != _searchVersion) return;
            foreach (var row in rows) _rows.Add(row);
            _total = page.Total; _hasMore = _rows.Count < _total && page.Rows.Count > 0;
            UpdateCount(); Status.Text = UiText.Get("Simulator.SelectSkillInputsHint");
        }
        catch (Exception ex) { if (version == _searchVersion) { Status.Text = ex.Message; Count.Text = UiText.Get("Simulator.SearchUnavailableStatus"); } }
        finally { _operations--; }
    }
    private async void Skills_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!_hasMore || _paging || _rows.Count == 0 || e.VerticalChange <= 0
            || e.VerticalOffset + e.ViewportHeight < e.ExtentHeight - 10) return;
        var version = _searchVersion; var after = _rows[^1].Id;
        var query = _appliedQuery; var ability = _appliedAbility; var npc = _appliedNpc;
        _paging = true; _operations++;
        try
        {
            var (page, rows) = await Task.Run(() => SearchRows(query, ability, npc, after, false));
            if (version != _searchVersion) return;
            foreach (var row in rows) _rows.Add(row);
            _hasMore = page.Rows.Count > 0 && _rows.Count < _total;
            UpdateCount();
        }
        catch (Exception ex) { if (version == _searchVersion) Status.Text = ex.Message; }
        finally { _paging = false; _operations--; }
    }
    private void UpdateCount() => Count.Text = UiText.Format("Simulator.SkillResultsCountFormat", _rows.Count, _total);
    private async void Skill_Changed(object sender, SelectionChangedEventArgs e)
    { if (!_setting && Skills.SelectedItem is SkillSearchResult row) await SelectAsync(row.Id); }

    private (EntityPage Page, SkillSearchResult[] Rows) SearchRows(string query, long? ability, bool npc, long? after = null, bool total = true)
    {
        var page = _source.SearchSimulationSkills(query, ability, npc, after, total);
        var filenames = _icons is null ? new Dictionary<long, string?>() : _source.GetSimulationSkillIcons(page.Rows.Select(r => r.Id).ToArray());
        var rows = page.Rows.Select(row =>
        {
            ImageSource? icon = null;
            if (_icons?.Load(filenames.GetValueOrDefault(row.Id)) is { } image)
                icon = MistUi.MapViewport.DdsBitmap.Create(image);
            return new SkillSearchResult(row.Id, row.Name, icon);
        }).ToArray();
        return (page, rows);
    }
    private async Task SelectAsync(long id)
    {
        var version = ++_selectionVersion;
        _operations++; _skill = null;
        Hits.ItemsSource = null; Notes.ItemsSource = null; Rank.Text = "";
        Title.Text = UiText.Format("Simulator.LoadingSkillFormat", id); Timing.Text = "";
        try
        {
            var skill = await Task.Run(() => _source.LoadSimulationSkill(id));
            if (version != _selectionVersion) return;
            _skill = skill; Title.Text = $"{skill.Name} (#{skill.Id})";
            Timing.Text = UiText.Format(skill.AbilityId == 0 ? "Simulator.CasterUnlockTimingFormat" : "Simulator.ClassUnlockTimingFormat",
                skill.AbilityId, skill.RequiredAbilityLevel, skill.CastingMilliseconds == 0 ? UiText.Get("Simulator.InstantCastLabel") : UiText.Format("Simulator.CastSecondsFormat", skill.CastingMilliseconds / 1000d), skill.CooldownMilliseconds / 1000d);
            CharacterLevel.Label = UiText.Get("Simulator.CharacterLevelLabel");
            _setting = true; Skills.SelectedItem = _rows.FirstOrDefault(r => r.Id == id); _setting = false;
            Recalculate();
        }
        catch (Exception ex) { if (version == _selectionVersion) { Title.Text = UiText.Format("Simulator.UnavailableSkillFormat", id); Status.Text = ex.Message; } }
        finally { _setting = false; _operations--; }
    }
    private void Inputs_Changed(object sender, EventArgs e)
    { if (_ready && !_setting) Recalculate(); }
    private SkillSimulationInputs ReadInputs() => new()
    {
        AbilityLevel = (int)CharacterLevel.Value, BonusAbilityLevels = (int)AbLevel.Value, CharacterLevel = (int)CharacterLevel.Value,
        MeleePower = (float)Melee.Value, RangedPower = (float)Ranged.Value,
        MagicPower = (float)Magic.Value, HealPower = (float)Heal.Value,
        OffhandPower = (float)Offhand.Value, MeleeExtraPower = (float)MeleeExtra.Value,
        RangedExtraPower = (float)RangedExtra.Value, MagicExtraPower = (float)MagicExtra.Value,
        HealExtraPower = (float)HealExtra.Value, WeaponVariancePercent = (float)Spread.Value,
        WeaponSpeedMilliseconds = (int)WeaponSpeed.Value, SelfTarget = SelfTarget.IsChecked == true
    };
    private void Recalculate()
    {
        if (_skill is null) return;
        var invalid = Inputs.FirstOrDefault(i => !i.IsValid);
        if (invalid is not null || AbLevel.Value % 1 != 0 || CharacterLevel.Value % 1 != 0 || WeaponSpeed.Value % 1 != 0)
        {
            Hits.ItemsSource = null; Rank.Text = UiText.Get("Simulator.CorrectSkillInputHint"); BaseRankHint.Text = UiText.Get("Simulator.CorrectSkillLevelsHint");
            Status.Text = invalid is null ? UiText.Get("Simulator.WholeSkillLevelAndSpeedRequired") : UiText.Format("Simulator.InvalidSpecificInputFormat", invalid.Label, invalid.Minimum, invalid.Maximum);
            return;
        }
        var result = SkillSimulationCalculator.Calculate(_skill, ReadInputs());
        BaseRankHint.Text = result.BaseRank is { } baseRank
            ? UiText.Format("Simulator.RankAfterUnlockFormat", baseRank) + (_skill.AbilityId != 0 && _skill.LevelStep > 0
                ? UiText.Get("Simulator.EquipmentPassivesAddRanksHint") : _skill.LevelStep == 0
                    ? UiText.Get("Simulator.ZeroStepIgnoresBonusRanksHint") : UiText.Get("Simulator.GeneralSkillIgnoresBonusRanksHint"))
            : UiText.Get("Simulator.BaseRankUnavailableStatus");
        Rank.Text = result.Rank is { } rank
            ? UiText.Format("Simulator.SkillRankSummaryFormat", result.BaseRank, rank, result.FormulaLevel)
            : UiText.Get("Simulator.SkillRankUnavailableStatus");
        Hits.ItemsSource = result.Hits.OrderByDescending(h => h.Range is not null).ToArray(); Notes.ItemsSource = result.Notes;
        Status.Text = UiText.Format("Simulator.PerHitPreviewCountFormat", result.Hits.Count(h => h.Range is not null));
    }
    private void ApplyInputs(SkillSimulationInputs i)
    {
        AbLevel.Value = i.BonusAbilityLevels; CharacterLevel.Value = i.CharacterLevel;
        Melee.Value = i.MeleePower; Ranged.Value = i.RangedPower; Magic.Value = i.MagicPower; Heal.Value = i.HealPower;
        Offhand.Value = i.OffhandPower; MeleeExtra.Value = i.MeleeExtraPower; RangedExtra.Value = i.RangedExtraPower;
        MagicExtra.Value = i.MagicExtraPower; HealExtra.Value = i.HealExtraPower; Spread.Value = i.WeaponVariancePercent;
        WeaponSpeed.Value = i.WeaponSpeedMilliseconds; SelfTarget.IsChecked = i.SelfTarget;
    }
    public string CaptureState() => JsonSerializer.Serialize(_restore ?? new SimulatorState(Query.Text,
        (Ability.SelectedItem as SimulationAbility)?.Id, NpcOnly.IsChecked == true, _skill?.Id, ReadInputs()));
    public void RestoreState(string state)
    {
        _restore = JsonSerializer.Deserialize<SimulatorState>(state) ?? throw new ArgumentException(UiText.Get("Simulator.InvalidSavedSimulatorState"));
        _ready = false;
        if (IsLoaded) OnLoaded(this, new RoutedEventArgs());
    }
    public bool CanClose() => !IsBusy;
    public sealed record SimulatorState(string Query, long? AbilityId, bool NpcOnly, long? SkillId, SkillSimulationInputs Inputs);
    public sealed record SkillSearchResult(long Id, string Name, ImageSource? Icon);
}
