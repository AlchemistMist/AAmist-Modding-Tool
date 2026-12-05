// Author: AAmistAI
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using MistApp.Equipment;
using MistCore.Blender;
using MistModules.Contracts;
using static MistTests.AssetGalleryScrollTests;

namespace MistTests;

public sealed class WearableAffixTests
{
    private const string Folder = "objects/characters/wearables/sets/plate/pt/";
    private const string NuianCdf = Folder + "nu_m_pt_plate01.cdf";
    private const string HaraniCdf = Folder + "ha_m_pt_plate01.cdf";
    private const string MetalCdf = Folder + "nu_m_pt_plate02.cdf";

    [Fact]
    public void IndexFindsExactSetsAndSharedAffixesThroughCdfModelAndAttachmentLinks() => OnSta(root =>
    {
        Seed(root);
        var catalogue = new LiveWearableCatalogue(root, root);
        var snapshot = catalogue.BrowserSnapshot();
        var first = catalogue.Affixes(snapshot);
        Assert.Same(first, catalogue.Affixes(snapshot));
        var index = first.GetAwaiter().GetResult();
        Assert.Equal(new[] { "2pt001", "2th001" }, Assert.Single(index.AffixesFor(NuianCdf)));
        Assert.Equal("nu_m_2pt001_2th001.max", Assert.Single(catalogue.OriginalChrNames(Folder + "renamed_plate.chr")));
        var exact = index.Search([["2TH001", "2PT001"]], exact: true, race: null);
        Assert.Equal(new[] { HaraniCdf, NuianCdf }, exact.Select(row => row.Piece.Path));
        var any = index.Search(index.AffixesFor(NuianCdf), exact: false, race: "nu");
        Assert.Equal(new[] { NuianCdf, MetalCdf }, any.Select(row => row.Piece.Path));
        var attached = Assert.Single(index.Search([["metal012"]], exact: false, race: "nu"));
        Assert.Equal(MetalCdf, attached.Piece.Path);
        Assert.EndsWith("metal_attachment.chr", attached.Chr);
        Assert.Contains("nu_m_metal012_2pt001.obj", catalogue.OriginalNamesForCdf(MetalCdf, Folder + "no_affix.chr"));
        Assert.Empty(index.Search([["2pt001"]], exact: true, race: null));

        WriteChr(root, "renamed_plate.chr", "nu_m_3pt999.max", early: true);
        catalogue.Refresh();
        var refreshed = catalogue.Affixes(catalogue.BrowserSnapshot()).GetAwaiter().GetResult();
        Assert.Equal(NuianCdf, Assert.Single(refreshed.Search([["3pt999"]], exact: true, race: "nu")).Piece.Path);
        Assert.Equal(new[] { "nu_m_3pt999.max" }, catalogue.OriginalChrNames(Folder + "renamed_plate.chr"));
    });

    [Fact]
    public void AffixRankingBeatsNameOrderAndCombinesWithGenderAndCheckedFilters() => OnSta(root =>
    {
        Seed(root);
        const string femaleCdf = Folder + "nu_f_pt_plate00.cdf";
        File.WriteAllText(Path.Combine(root, femaleCdf), "<CharacterDefinition><Model File='female.chr'/></CharacterDefinition>");
        WriteChr(root, "female.chr", "nu_f_2pt001_cloth012.max");
        var catalogue = new LiveWearableCatalogue(root, root);
        var index = catalogue.Affixes(catalogue.BrowserSnapshot()).GetAwaiter().GetResult();
        string[][] query = [["2PT001", "2th001", "2pt001"]];

        Assert.Equal(new[] { NuianCdf, femaleCdf, MetalCdf }, index.Search(query, false, "nu").Select(row => row.Piece.Path));
        Assert.Equal(femaleCdf, Assert.Single(index.Search(query, false, "nu", "f")).Piece.Path);
        Assert.Equal(MetalCdf, Assert.Single(index.Search(query, false, "nu", "m", ["metal012", "cloth012"])).Piece.Path);
        Assert.Equal(femaleCdf, Assert.Single(index.Search([], false, "nu", filters: ["cloth012"])).Piece.Path);
        Assert.Equal(NuianCdf, Assert.Single(index.Search(query, true, "nu", "m")).Piece.Path);
    });

    [Fact]
    public void IndexFindsEmbeddedMaterialAffixesAcrossFamiliesOutsideObjFolders() => OnSta(root =>
    {
        const string chest = "objects/characters/wearables/unsorted/ar/";
        var cloth = chest + "nu_m_ar_cloth050.cdf"; // On-disk name differs from the embedded affix.
        var leather = chest + "nu_m_ar_second.cdf";
        var legs = Folder + "nu_m_pt_shared.cdf";
        Directory.CreateDirectory(Path.Combine(root, chest));
        Directory.CreateDirectory(Path.Combine(root, Folder));
        WriteChr(root, "renamed.chr", "nu_m_cloth183_2pt001.max", sourceFolder: @"parts\all\cloth\cloth183");
        WriteChr(root, "second.chr", "nu_m_leather012_metal012.max", early: true, sourceFolder: @"parts\all\leather");
        var model = $"<CharacterDefinition><Model File='{Folder}renamed.chr'/></CharacterDefinition>";
        foreach (var path in new[] { cloth, legs }) File.WriteAllText(Path.Combine(root, path), model);
        File.WriteAllText(Path.Combine(root, leather), $"<CharacterDefinition><Model File='{Folder}second.chr'/></CharacterDefinition>");
        var catalogue = new LiveWearableCatalogue(root, root);
        var index = catalogue.Affixes(catalogue.BrowserSnapshot()).GetAwaiter().GetResult();

        Assert.Empty(index.Search([["cloth050"]], false, "nu"));
        Assert.Equal(new[] { cloth, legs }.Order(), index.Search([["cloth183"]], false, "nu").Select(row => row.Piece.Path).Order());
        Assert.Equal(leather, Assert.Single(index.Search([["leather012"]], false, "nu")).Piece.Path);
        Assert.Equal(leather, Assert.Single(index.Search([["metal012"]], false, "nu")).Piece.Path);
        Assert.Equal(new[] { "2pt001", "cloth183" }, Assert.Single(index.AffixesFor(cloth)));
        Assert.Equal(new[] { "ar", "pt" }, index.AvailableAffixes.Single(option => option.Name == "cloth183").Slots.Order());
    });

    [Fact]
    public void AffixPickerUsesColumnsAndShowsOnlyAffixesOnTheCheckedSlots() => OnSta(_ =>
    {
        var picker = new WearableAffixFilterWindow();
        picker.SetAffixes([new("2arm001", ["ar"]), new("1ar008", ["ar"]), new("1ar009", ["ar"]),
            new("2pt001", ["pt"]), new("2bl009", ["ar"]), new("cloth012", ["ar"]),
            new("leather003", ["pt"]), new("metal011", ["ar", "pt"]), new("2sh001", ["sh"])],
            new(StringComparer.OrdinalIgnoreCase) { "metal011" });
        Show(picker, () =>
        {
            Assert.False(picker.Topmost);
            Assert.Null(picker.Owner);
            var types = (ListBox)picker.FindName("Types");
            var headings = new[] { "AR", "ARM", "BL", "PT", "SH" };
            foreach (var heading in headings)
                Assert.NotNull(Find<TextBlock>(types, text => text.IsVisible && text.Text == heading));
            CheckBox Affix(string name) => Find<CheckBox>(types, check => Equals(check.Content, name))!;
            var first = Affix("1ar008").TranslatePoint(new Point(), types);
            var second = Affix("1ar009").TranslatePoint(new Point(), types);
            Assert.Equal(first.Y, second.Y);
            Assert.True(first.X < second.X);
            var cloth = (ListBox)picker.FindName("Cloth");
            var leather = (ListBox)picker.FindName("Leather");
            var metal = (ListBox)picker.FindName("Metal");
            Assert.NotNull(Find<CheckBox>(cloth, check => Equals(check.Content, "cloth012")));
            Assert.NotNull(Find<CheckBox>(leather, check => Equals(check.Content, "leather003")));
            var metalCheck = Find<CheckBox>(metal, check => Equals(check.Content, "metal011"))!;
            Assert.True(metalCheck.IsChecked);
            var all = (CheckBox)picker.FindName("AllSlots");
            all.IsChecked = false;
            all.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var chest = Find<CheckBox>(picker, check => Equals(check.Content, "Chest"))!;
            chest.IsChecked = true;
            picker.UpdateLayout();
            Assert.Empty(leather.Items);
            Assert.NotNull(Affix("2arm001"));
            Assert.Null(Affix("2pt001"));
            Assert.Null(Affix("2sh001"));
            metalCheck = Find<CheckBox>(metal, check => Equals(check.Content, "metal011"))!;
            Assert.True(metalCheck.IsChecked);
            picker.ClearChecks();
            Assert.False(metalCheck.IsChecked);
            ((Expander)picker.FindName("ClothGroup")).IsExpanded = false;
            Assert.True(((Expander)picker.FindName("LeatherGroup")).IsExpanded);
            Assert.True(((Expander)picker.FindName("MetalGroup")).IsExpanded);
        });
    });

    [Fact]
    public void LargeAffixResultsFollowTheThumbAndReachTheLastCdfInOneJump() => OnSta(root =>
    {
        Directory.CreateDirectory(Path.Combine(root, Folder));
        WriteChr(root, "shared.chr", "nu_m_metal012.max");
        for (var i = 1; i <= 1200; i++)
            File.WriteAllText(Path.Combine(root, Folder, $"nu_m_pt_shared{i:D4}.cdf"),
                "<CharacterDefinition><Model File='shared.chr'/></CharacterDefinition>");
        using var sessions = new BlenderSessionPool();
        var window = new ArmourAssetWindow(new(root, root), new Router(), 1, sessions);
        Show(window, () =>
        {
            var tabs = (TabControl)window.FindName("BrowserTabs");
            var results = (ListBox)window.FindName("AffixResults");
            var race = (ComboBox)window.FindName("AffixRace");
            PumpUntil(() => race.SelectedItem is not null);
            tabs.SelectedItem = window.FindName("AffixTab");
            ((TextBox)window.FindName("AffixQuery")).Text = "metal012";
            ((Button)window.FindName("AffixFindButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AssertOneJump(results, _ => Assert.NotNull(Find<TextBlock>(results, text => text.Text == "nu_m_pt_shared1200.cdf")));
            var viewer = Find<ScrollViewer>(results)!;
            Assert.False(viewer.IsDeferredScrollingEnabled);
            viewer.ScrollToTop();
            PumpUntil(() => viewer.VerticalOffset == 0);
            var bar = Find<ScrollBar>(viewer, scroll => scroll.Orientation == Orientation.Vertical)!;
            var track = (Track)bar.Template.FindName("PART_Track", bar);
            var thumb = track.Thumb;
            thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            var distance = track.ActualHeight / 2;
            thumb.RaiseEvent(new DragDeltaEventArgs(0, distance) { RoutedEvent = Thumb.DragDeltaEvent });
            PumpUntil(() => viewer.VerticalOffset > 0);
            Assert.True(viewer.VerticalOffset < viewer.ScrollableHeight);
            thumb.RaiseEvent(new DragCompletedEventArgs(0, distance, false) { RoutedEvent = Thumb.DragCompletedEvent });
        });
    });

    [Fact]
    public void AffixTabSearchesSelectedPieceAndPreviewsAResult() => OnSta(root =>
    {
        Seed(root);
        var catalogue = new LiveWearableCatalogue(root, root);
        using var sessions = new BlenderSessionPool();
        var window = new ArmourAssetWindow(catalogue, new Router(), 1, sessions, blender: Path.Combine(root, "unused.exe"));
        window.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/MistApp;component/Themes/DarkTheme.xaml")
        });
        Show(window, () =>
        {
            var race = (ComboBox)window.FindName("AffixRace");
            var gender = (ComboBox)window.FindName("AffixGender");
            var mode = (ComboBox)window.FindName("AffixMatchMode");
            var results = (ListBox)window.FindName("AffixResults");
            var tabs = (TabControl)window.FindName("BrowserTabs");
            var query = (TextBox)window.FindName("AffixQuery");
            var status = (TextBlock)window.FindName("AffixStatus");
            Button? Piece() => Find<Button>(window, b => b.ToolTip is TextBlock details && details.Text.Contains(NuianCdf));
            PumpUntil(() => Piece()?.ToolTip is TextBlock { Text: var hover } && hover.Contains("Original CHR name: nu_m_2pt001_2th001.max"));
            var piece = Piece()!;
            ((MenuItem)piece.ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            var info = (TextBlock)window.FindName("PieceInfo");
            PumpUntil(() => info.Text.Contains("Original CHR name: nu_m_2pt001_2th001.max"));
            tabs.SelectedItem = window.FindName("AffixTab");
            Assert.Equal("Nuian", Assert.IsType<WearableBrowserRace>(race.SelectedItem).Name);
            mode.SelectedIndex = 1;
            var selected = (Button)window.FindName("SearchSelectedAffixes");
            Assert.True(selected.IsEnabled);
            selected.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => results.Items.Count == 1);
            Assert.Equal("2pt001, 2th001", query.Text);
            var legend = status.Inlines.OfType<Run>().Where(run => run.Text is "2pt001" or "2th001")
                .ToDictionary(run => run.Text, run => Assert.IsType<SolidColorBrush>(run.Foreground).Color);
            Assert.NotEqual(legend["2pt001"], legend["2th001"]);
            var exactRow = WaitForAffixRow(query.Text);
            foreach (var (token, colour) in legend)
                Assert.Equal(colour, Assert.IsType<SolidColorBrush>(exactRow.Inlines.OfType<Run>().Single(run => run.Text == token).Foreground).Color);
            race.SelectedIndex = 0;
            PumpUntil(() => results.Items.Count == 2);
            gender.SelectedIndex = 2;
            PumpUntil(() => results.Items.Count == 0);
            ((Button)window.FindName("ClearAffixFiltersButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => results.Items.Count == 2);
            Assert.Equal(0, gender.SelectedIndex);
            mode.SelectedIndex = 0;
            query.Text = "metal012";
            ((Button)window.FindName("AffixFindButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => results.Items.Count == 1);
            var partialRow = WaitForAffixRow("2pt001, metal012");
            var unmatched = partialRow.Inlines.OfType<Run>().Single(run => run.Text == "2pt001");
            Assert.Same(DependencyProperty.UnsetValue, unmatched.ReadLocalValue(Run.ForegroundProperty));
            Assert.Same(status.Inlines.OfType<Run>().Single(run => run.Text == "metal012").Foreground,
                partialRow.Inlines.OfType<Run>().Single(run => run.Text == "metal012").Foreground);
            results.SelectedIndex = 0;
            var metal = catalogue.BrowserSnapshot().Entries.SelectMany(e => e.Pieces).Single(p => p.Path == MetalCdf);
            Assert.True(window.IsSelected(metal)); // Same assembled-preview selection used by the wearable grid.

            TextBlock WaitForAffixRow(string text)
            {
                results.UpdateLayout();
                return Assert.IsType<TextBlock>(Find<TextBlock>(results, block =>
                    string.Concat(block.Inlines.OfType<Run>().Select(run => run.Text)) == text));
            }
        });
    });

    private static void Seed(string root)
    {
        Directory.CreateDirectory(Path.Combine(root, Folder));
        File.WriteAllText(Path.Combine(root, NuianCdf), "<CharacterDefinition><Model File='renamed_plate.chr'/></CharacterDefinition>");
        File.WriteAllText(Path.Combine(root, HaraniCdf), "<CharacterDefinition><Model File='renamed_harani.chr'/></CharacterDefinition>");
        File.WriteAllText(Path.Combine(root, MetalCdf), "<CharacterDefinition><Model File='no_affix.chr'/><Attachment Binding='metal_attachment.chr'/></CharacterDefinition>");
        WriteChr(root, "renamed_plate.chr", "nu_m_2pt001_2th001.max", early: true);
        WriteChr(root, "renamed_harani.chr", "ha_m_2TH001_2PT001.max");
        WriteChr(root, "no_affix.chr", "nu_m_module_all.max");
        WriteChr(root, "metal_attachment.chr", "nu_m_metal012_2pt001.obj");
    }

    private static void WriteChr(string root, string filename, string original, bool early = false, string sourceFolder = @"parts\pt\obj")
    {
        const uint table = 20, offset = 64;
        var kind = early ? 0xCCCC000Bu : 0xCCCC0013u;
        var payload = Encoding.ASCII.GetBytes($@"D:\work\setup\{sourceFolder}\{original}" + "\0");
        using var target = new BinaryWriter(File.Create(Path.Combine(root, Folder, filename)));
        target.Write("CryTek\0\0"u8);
        target.Write(0u); target.Write(early ? 0x744u : 0x745u); target.Write(table);
        target.Write(1u); target.Write(kind); target.Write(early ? 0x823u : 0u); target.Write(offset); target.Write(1u);
        if (!early) target.Write((uint)payload.Length);
        target.BaseStream.Position = offset;
        target.Write(payload);
    }
}
