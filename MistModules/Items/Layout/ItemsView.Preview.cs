// Author: AAmistAI
using MistCore.Localisation;
using System.Windows;
using MistCore.Data.Assets;
using MistModules.Items.Services;

namespace MistModules.Items.Layout;

public partial class ItemsView
{
    private List<string> _previewAssets = [];
    private int _previewIndex;
    private AssetRelationsWindow? _followingRelationsWindow;
    private void SetPreview(ItemDetail? detail)
    {
        var armor = ItemField.Format(detail?.Records.FirstOrDefault(r => r.Table == "items")?.Values.GetValueOrDefault("impl_id")) == "2";
        _previewAssets = armor ? detail?.Assets?.Assets.Select(a => a.Path ?? a.Filename)
            .Select(p => p.Replace('\\', '/')).Where(p => new[] { ".cdf", ".chr", ".cgf" }.Contains(System.IO.Path.GetExtension(p), StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? [] : [];
        _previewIndex = 0;
        PreviewBox.Visibility = armor ? Visibility.Visible : Visibility.Collapsed;
        RefreshPreview();
        UpdateRelations();
    }
    private void RefreshPreview()
    {
        var female = PreviewFemale.IsChecked == true;
        var assets = _previewAssets.Where(p => !p.Contains("/male/", StringComparison.OrdinalIgnoreCase) && !p.Contains("/female/", StringComparison.OrdinalIgnoreCase)
            ? !System.Text.RegularExpressions.Regex.IsMatch(p, female ? @"_m_" : @"_f_", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            : p.Contains(female ? "/female/" : "/male/", StringComparison.OrdinalIgnoreCase))
            .GroupBy(AssetRelations.AssetName, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        if (_previewIndex >= assets.Count) _previewIndex = 0;
        var asset = assets.ElementAtOrDefault(_previewIndex);
        PreviewFront.Source = asset is null ? null : EquipmentImages.Default.Load(asset, female, false);
        PreviewBack.Source = asset is null ? null : EquipmentImages.Default.Load(asset, female, true);
        PreviewLabel.Text = asset is null ? UiText.Get("Items.NoPreviewAssetForGenderStatus") : UiText.Format("Items.PreviewAssetWithPageCount", AssetRelations.AssetName(asset), _previewIndex + 1, assets.Count);
        PreviewMissing.Text = PreviewFront.Source is null && PreviewBack.Source is null ? UiText.Get("Items.PreviewImagesUnavailableStatus") : "";
        PreviewPrevious.IsEnabled = PreviewNext.IsEnabled = assets.Count > 1;
        PreviewBox.Tag = assets.Count;
    }
    private void PreviewGender_Click(object sender, RoutedEventArgs e) { _previewIndex = 0; RefreshPreview(); }
    private void PreviewPrevious_Click(object sender, RoutedEventArgs e)
    {
        var count = PreviewBox.Tag is int n ? n : 0;
        if (count > 0) _previewIndex = (_previewIndex + count - 1) % count;
        RefreshPreview();
    }
    private void PreviewNext_Click(object sender, RoutedEventArgs e) { _previewIndex++; RefreshPreview(); }
    private void ShowRelated_Click(object sender, RoutedEventArgs e)
    {
        // Only the newest window follows selection. Earlier windows keep their
        // current item/search so different assets can be compared side by side.
        var window = new AssetRelationsWindow();
        _followingRelationsWindow = window;
        var mainWindow = Window.GetWindow(this);
        EventHandler closeWithMain = (_, _) => window.Close();
        if (mainWindow is not null) mainWindow.Closed += closeWithMain;
        window.Closed += (_, _) =>
        {
            if (_followingRelationsWindow == window) _followingRelationsWindow = null;
            if (mainWindow is not null) mainWindow.Closed -= closeWithMain;
        };
        // No Owner: owned WPF windows are always above their owner.
        UpdateRelations();
        window.Show();
    }
    private void UpdateRelations() => _followingRelationsWindow?.SetItem(_detail?.Name,
        _detail?.Assets?.Assets.Select(a => a.Path ?? a.Filename).ToArray() ?? [], _detail is null && _assetLookup ? _query : "");
}
