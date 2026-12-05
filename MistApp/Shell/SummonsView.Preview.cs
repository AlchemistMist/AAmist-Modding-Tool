// Author: AAmistAI
using MistCore.Localisation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MistCore.Blender;
using MistCore.Data.Imaging;
using MistCore.Db.App;
using MistModules.Items.Layout;
using MistModules.Npcs.Services;
using MistUi.Blender;

namespace MistApp.Shell;

public sealed partial class SummonsView
{
    private async Task SelectAsync(SummonModel? model)
    {
        var request = ++selectionVersion;
        var hadSelection = selected != null;
        selected = model;
        var value = model == null ? SummonModelAnnotation.Empty : Annotation(model.Id);
        changing = true;
        groupName.IsEnabled = notes.IsEnabled = model != null;
        groupName.Text = value.Group;
        notes.Text = value.Notes;
        changing = false;
        save.IsEnabled = drafts.Count > 0;
        title.Text = model == null ? "" : UiText.Format("Npcs.SummonsPreviewModelHeading", model.Name, model.Id);
        title.ToolTip = model?.Path;
        openPreview.IsEnabled = !string.IsNullOrEmpty(model?.Path);
        equipped.Clear();
        armourButtons.Clear();
        armour.Children.Clear();
        bare.IsEnabled = false;
        armourStatus.Text = model == null ? UiText.Get("Npcs.SummonsSelectModelForArmour") : UiText.Get("Npcs.SummonsLoadingArmour");
        if (executable != null) QueuePreview();
        else if (model != null || hadSelection) previewStatus.Text = PreviewPrompt();
        if (model == null) return;
        try
        {
            var pieces = await Task.Run(() => catalogue.ReadArmour(model.Id));
            if (request != selectionVersion) return;
            armourStatus.Text = pieces.Count == 0 ? UiText.Get("Npcs.SummonsNoCompatiblePetArmour") :
                UiText.Get("Npcs.SummonsPetArmourEquipmentHint");
            BuildArmourSlots(armour, pieces);
        }
        catch (Exception error)
        {
            if (request == selectionVersion) armourStatus.Text = UiText.Format("Npcs.SummonsArmourLoadFailed", error.Message);
        }
    }

    private void BuildArmourSlots(Panel panel, IEnumerable<SummonArmour> pieces)
    {
        foreach (var slot in pieces.GroupBy(p => (p.Slot, p.SlotName)))
        {
            panel.Children.Add(new TextBlock { Text = Capitalize(slot.Key.SlotName), Margin = new Thickness(0, 7, 0, 2) });
            var options = new WrapPanel();
            panel.Children.Add(options);
            foreach (var piece in slot) AddArmourButton(options, piece);
        }
    }

    private void AddArmourButton(Panel options, SummonArmour piece)
    {
        var tooltip = UiText.Format("Npcs.SummonsArmourAssetItemsTooltip", piece.AssetId, string.Join("\n", piece.Items.Select(i => i.Label)));
        var button = new ToggleButton { Content = $"#{piece.AssetId}", ToolTip = tooltip,
            MinWidth = 38, MinHeight = 38, Padding = new Thickness(3), Margin = new Thickness(0, 0, 4, 4) };
        button.SetResourceReference(StyleProperty, "Theme.CompactFilterToggle");
        ToolTipService.SetShowDuration(button, 30000);
        System.Windows.Automation.AutomationProperties.SetName(button, UiText.Format("Npcs.SummonsArmourAssetAccessibleName", piece.AssetId, piece.Items[0].Name));
        if (icons.Load(piece.Icon) is { } icon)
        {
            try { button.Content = new Image { Source = DdsBitmap.Create(icon), Width = 32, Height = 32 }; }
            catch (NotSupportedException) { /* Keep the asset ID when the icon cannot be rendered. */ }
        }
        button.Click += (_, _) =>
        {
            if (syncingArmour) return;
            if (equipped.GetValueOrDefault(piece.Slot) == piece) equipped.Remove(piece.Slot);
            else equipped[piece.Slot] = piece;
            SyncArmourButtons();
            if (executable != null) QueuePreview();
        };
        armourButtons.Add(piece, button);
        options.Children.Add(button);
    }

    private void SyncArmourButtons()
    {
        syncingArmour = true;
        foreach (var (piece, button) in armourButtons) button.IsChecked = equipped.GetValueOrDefault(piece.Slot) == piece;
        syncingArmour = false;
        bare.IsEnabled = equipped.Count > 0;
    }

    private void ClearArmour()
    {
        if (equipped.Count == 0) return;
        equipped.Clear();
        SyncArmourButtons();
        if (executable != null) QueuePreview();
    }

    private string PreviewPrompt() => selected == null ? UiText.Get("Npcs.SummonsSelectModelForPreview") :
        selected.Path.Length == 0 ? UiText.Get("Npcs.SummonsModelCannotBePreviewedInBlender") : UiText.Get("Npcs.SummonsOpenBlenderToPreviewModel");

    private void QueuePreview(bool forceFit = false)
    {
        if (forceFit) lastRenderedModel = null;
        ++renderVersion;
        if (IsLoaded && !rendering) _ = RenderAsync();
    }

    private async Task RenderAsync()
    {
        rendering = true;
        try
        {
            int request;
            do
            {
                request = renderVersion;
                var model = selected;
                var hasBody = !string.IsNullOrEmpty(model?.Path);
                if (!hasBody)
                {
                    viewport.Visibility = Visibility.Hidden;
                    previewStatus.Text = PreviewPrompt();
                    if (native == null || !native.IsOpen) continue;
                }
                if (native == null)
                {
                    native = new();
                    viewport.Attach(native.Frames);
                }
                var session = native;
                List<BlenderAsset> parts = [];
                if (hasBody)
                {
                    parts.Add(new(model!.Path, "body"));
                    foreach (var piece in equipped.Values)
                        parts.AddRange(piece.Paths.Select(path => new BlenderAsset(path, piece.SlotName)));
                    previewStatus.Text = UiText.Get("Npcs.SummonsUpdatingBlenderPreview");
                }
                var fit = model?.Id != lastRenderedModel;
                if (fit) viewport.Visibility = Visibility.Hidden;
                viewport.PrepareFrame();
                try
                {
                    string[] warnings = [];
                    await session.UpdateAsync(executable!, BootPaths.GameAssetsDir, parts, fit, w => warnings = w,
                        snapshot: false, stableOrbit: true);
                    if (!IsLoaded || request != renderVersion) continue;
                    var visible = hasBody && session.HasVisibleGeometry &&
                        !warnings.Any(w => w.StartsWith($"Skipped {System.IO.Path.GetFileName(model!.Path)}:",
                            StringComparison.OrdinalIgnoreCase));
                    if (visible)
                        await session.Frames.WaitForGenerationAsync(session.LastSceneGeneration, TimeSpan.FromSeconds(8),
                            workerAlive: () => session.IsOpen);
                    if (!IsLoaded || request != renderVersion) continue;
                    viewport.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
                    lastRenderedModel = visible ? model?.Id : null;
                    previewStatus.Text = !hasBody ? PreviewPrompt() : visible
                        ? (warnings.Length == 0 ? UiText.Get("Npcs.SummonsPreviewNavigationHint") : UiText.Get("Npcs.SummonsPreviewNavigationWithNotesHint"))
                        : warnings.Length > 0
                        ? string.Join("; ", warnings.Take(3)) + (warnings.Length > 3 ? UiText.Format("Npcs.SummonsAdditionalPreviewWarnings", warnings.Length - 3) : "")
                        : UiText.Get("Npcs.SummonsModelHasNoVisibleGeometry");
                    previewStatus.ToolTip = warnings.Length > 0 ? string.Join("\n", warnings) : null;
                }
                catch (Exception error)
                {
                    if (!IsLoaded || request != renderVersion) continue;
                    viewport.Visibility = Visibility.Hidden;
                    lastRenderedModel = null;
                    previewStatus.Text = error.Message;
                    previewStatus.ToolTip = null;
                }
                finally { viewport.FinishFrame(); }
            } while (IsLoaded && request != renderVersion);
        }
        finally { rendering = false; }
    }

    private void ReleasePreview()
    {
        ++renderVersion;
        lastRenderedModel = null;
        viewport.Visibility = Visibility.Hidden;
        viewport.Attach(null);
        native?.Dispose();
        native = null;
    }
}
