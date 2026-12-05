// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MistCore.Blender;
using MistCore.Data.Imaging;
using MistModules.Contracts;
using MistUi.Blender;
using MistUi.MapViewport;

namespace MistApp.Equipment;

public partial class ArmourAssetWindow
{
    private BlenderSessionLease? _textureLease;
    private readonly SemaphoreSlim _uvWork = new(1);
    private string? _texturePiece;
    private int _textureVersion, _mapVersion, _uvVersion;
    private sealed record MapChoice(WearableTextureMap Map)
    {
        public override string ToString() => $"{Map.Slot} | {Path.GetFileName(Map.Path)}";
    }

    private void UpdatePieceState()
    {
        FamilyDraftButton.Content = _draftPaths.Count == 0 ? UiText.Get("Equipment.ArmourBrowser.OpenFamilyDraftButton") : UiText.Format("Equipment.ArmourBrowser.FamilyDraftButtonWithCount", _draftPaths.Count);
        if (_selected.Count == 0)
        {
            Viewport.Visibility = Visibility.Hidden;
            PreviewHint.Visibility = Visibility.Visible;
            PreviewHint.Text = UiText.Get("Equipment.ArmourBrowser.SelectPiecesForSetHint");
        }
        PieceStateChanged?.Invoke();
    }

    private void ClearSelection()
    {
        _selected.Clear(); _displayed = []; _fitQueued = false;
        Viewport.Visibility = Visibility.Hidden; PreviewHint.Visibility = Visibility.Visible;
        PreviewHint.Text = UiText.Get("Equipment.ArmourBrowser.SelectPiecesForSetHint");
        UpdatePieceState(); QueuePreview(); _ = FocusPieceAsync(null, null);
    }
    private void ClearPreview(object sender, RoutedEventArgs e) => ClearSelection();
    private void ResetPreview(object sender, RoutedEventArgs e) { if (_selected.Count > 0) QueuePreview(fit: true); }
    private void CancelPreview(object sender, RoutedEventArgs e)
    {
        _previewTimer.Stop(); _previewQueued = _fitQueued = false;
        _render?.Cancel(); if (_render is not null) _lease.Session.Stop();
        _firstPreview = true;
        Viewport.Visibility = Visibility.Hidden; PreviewHint.Visibility = Visibility.Visible;
        PreviewHint.Text = UiText.Get("Equipment.ArmourBrowser.PreviewUpdateCancelledStatus");
    }
    private void QueuePreview(bool fit = false)
    {
        if (_closed) return;
        _previewQueued = true; _fitQueued |= fit;
        _previewTimer.Stop(); _previewTimer.Start();
    }

    private async Task RenderQueuedAsync()
    {
        if (_closed || IsRendering || !_previewQueued) return;
        var fit = _fitQueued; _previewQueued = _fitQueued = false;
        var selected = _selected.Values.ToArray();
        var parts = selected.Select(p => new PreviewPart(p.Part, p.Path)).ToArray();
        var native = _lease.Session;
        if (parts.Length == 0 && !native.IsOpen) return;
        var blender = _blender ??= BlenderExecutablePicker.SelectExecutable();
        if (blender is null) { Status.Text = UiText.Get("Equipment.AssetBrowser.NoBlenderExecutableSelected"); return; }
        using var cancel = new CancellationTokenSource(); _render = cancel;
        var succeeded = false;
        CancelButton.IsEnabled = true;
        Status.Text = UiText.Get("Equipment.AssetBrowser.UpdatingBlenderPreviewStatus");
        _router.Send(new EquipmentRenderProgress(_jobId, Title, 0, 1, 0, 0, 0, true));
        try
        {
            string[] warnings = [];
            Viewport.PrepareFrame();
            await native.UpdateAsync(blender, _live.GameRoot, parts.Select(p => new BlenderAsset(p.Cdf, p.Part)).ToArray(),
                fit || _firstPreview, value => warnings = value, snapshot: false);
            cancel.Token.ThrowIfCancellationRequested();
            if (native.HasVisibleGeometry)
            {
                await native.Frames.WaitForGenerationAsync(native.LastSceneGeneration, TimeSpan.FromSeconds(15), cancel.Token, () => native.IsOpen);
                _firstPreview = false;
            }
            if (_closed) return;
            _displayed = native.HasVisibleGeometry ? parts : [];
            Viewport.Visibility = native.HasVisibleGeometry && _selected.Count > 0 ? Visibility.Visible : Visibility.Hidden;
            PreviewHint.Visibility = Viewport.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            PreviewHint.Text = parts.Length == 0 ? UiText.Get("Equipment.ArmourBrowser.SelectPiecesForSetHint") : UiText.Get("Equipment.ArmourBrowser.NoGeometryCheckWarningsHint");
            Status.Text = warnings.Length == 0 ? UiText.Get("Equipment.AssetBrowser.PreviewReadyStatus") : string.Join(" ", warnings);
            UpdatePieceState(); succeeded = true;
        }
        catch (OperationCanceledException) { if (!_closed) Status.Text = UiText.Get("Equipment.ArmourBrowser.PreviewUpdateCancelledStatus"); }
        catch (TimeoutException ex) { native.Stop(); if (!_closed) Status.Text = ex.Message; }
        catch (Exception ex) { if (!_closed) Status.Text = cancel.IsCancellationRequested ? UiText.Get("Equipment.ArmourBrowser.PreviewUpdateCancelledStatus") : ex.Message; }
        finally
        {
            _render = null;
            _router.Send(new EquipmentRenderProgress(_jobId, UiText.Format(succeeded ? "Equipment.Thumbnails.JobCompletedStatus" : "Equipment.Thumbnails.JobStoppedStatus", Title),
                succeeded ? 1 : 0, 1, succeeded ? 1 : 0, 0, succeeded ? 0 : 1, false));
            if (!_closed)
            {
                Viewport.FinishFrame(); CancelButton.IsEnabled = false;
                if (_previewQueued) _previewTimer.Start();
            }
        }
    }

    private async Task SetTexturePieceAsync(string? path)
    {
        var version = ++_textureVersion;
        _texturePiece = path;
        TextureMaps.ItemsSource = null;
        TextureImage.Source = null; TextureLines.Data = null; UvOverlay.IsEnabled = false;
        TextureHint.Text = path is null ? UiText.Get("Equipment.ArmourBrowser.SelectWearableForTexturesHint") : UiText.Get("Equipment.AssetBrowser.FindingTextureMapsStatus");
        if (path is null) return;
        try
        {
            var maps = await Task.Run(() => _live.HasPreviewableCdf(path) ? WearableDependencyIndex.TextureMaps(_live.GameRoot, path) : []);
            if (_closed || version != _textureVersion) return;
            TextureMaps.ItemsSource = maps.Select(m => new MapChoice(m)).ToArray();
            TextureHint.Text = maps.Length == 0 ? UiText.Get("Equipment.ArmourBrowser.NoTextureMapsForPieceHint") : UiText.Get("Equipment.AssetBrowser.SelectTextureMapHint");
            var diffuse = Array.FindIndex(maps, m => m.Slot.Equals("Diffuse", StringComparison.OrdinalIgnoreCase));
            TextureMaps.SelectedIndex = diffuse >= 0 ? diffuse : maps.Length > 0 ? 0 : -1;
        }
        catch (Exception ex) { if (!_closed && version == _textureVersion) TextureHint.Text = ex.Message; }
    }

    private async void TextureMapChanged(object sender, SelectionChangedEventArgs e)
    {
        var version = ++_mapVersion; _uvVersion++;
        TextureImage.Source = null; TextureLines.Data = null; UvOverlay.IsEnabled = false;
        if (TextureMaps.SelectedItem is not MapChoice choice) return;
        TextureHint.Text = UiText.Get("Equipment.AssetBrowser.LoadingTextureStatus");
        try
        {
            var image = await Task.Run(() => ReadTexture(choice.Map.Path));
            if (_closed || version != _mapVersion) return;
            TextureSurface.Width = image.PixelWidth; TextureSurface.Height = image.PixelHeight;
            TextureImage.Source = image; TextureHint.Text = ""; UvOverlay.IsEnabled = true;
            await UpdateUvAsync();
        }
        catch (Exception ex) { if (!_closed && version == _mapVersion) TextureHint.Text = ex.Message; }
    }

    private BitmapSource ReadTexture(string relative)
    {
        var absolute = Path.GetFullPath(Path.Combine(_live.GameRoot, relative));
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_live.GameRoot));
        if (!absolute.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException(UiText.Get("Equipment.AssetBrowser.TextureOutsideGameFolderError"));
        const int max = 1024;
        if (!Path.GetExtension(absolute).Equals(".dds", StringComparison.OrdinalIgnoreCase)) return ReadBitmap(absolute, max);
        var bitmap = DdsBitmap.Create(DdsLoader.Load(absolute, max));
        if (bitmap.CanFreeze) bitmap.Freeze();
        return bitmap;
    }

    private async void UvChanged(object sender, RoutedEventArgs e) => await UpdateUvAsync();
    private async Task UpdateUvAsync()
    {
        var version = ++_uvVersion;
        TextureLines.Data = null;
        if (TextureImage.Source is BitmapSource) TextureHint.Text = "";
        if (UvOverlay.IsChecked != true || TextureMaps.SelectedItem is not MapChoice choice
            || TextureImage.Source is not BitmapSource bitmap || _texturePiece is not { } cdf) return;
        await _uvWork.WaitAsync();
        try
        {
            if (_closed || version != _uvVersion) return;
            var blender = _blender ??= BlenderExecutablePicker.SelectExecutable();
            if (blender is null) { TextureHint.Text = UiText.Get("Equipment.AssetBrowser.NoBlenderExecutableSelected"); return; }
            TextureHint.Text = UiText.Get("Equipment.AssetBrowser.ReadingUvsStatus");
            _textureLease ??= _sessions.Acquire();
            var result = await _textureLease.Session.ReadUvsAsync(blender, _live.GameRoot, cdf, choice.Map.Path, excludeSkin: false, excludeCut: false);
            if (_closed || version != _uvVersion) return;
            var geometry = UvGeometry(result.GetProperty("edges"), bitmap.PixelWidth, bitmap.PixelHeight);
            TextureLines.StrokeThickness = Math.Max(1, bitmap.PixelWidth / 1024.0);
            TextureLines.Data = geometry;
            TextureHint.Text = geometry.IsEmpty() ? UiText.Get("Equipment.AssetBrowser.NoUvEdgesForMap") : "";
        }
        catch (Exception ex) { if (!_closed && version == _uvVersion) TextureHint.Text = ex.Message; }
        finally { _uvWork.Release(); }
    }

    internal static StreamGeometry UvGeometry(JsonElement edges, int width, int height)
    {
        var geometry = new StreamGeometry();
        using (var drawing = geometry.Open())
            foreach (var edge in edges.EnumerateArray())
            {
                Point Pixel(JsonElement p) => new(p[0].GetDouble() * width, (1 - p[1].GetDouble()) * height);
                drawing.BeginFigure(Pixel(edge[0]), false, false);
                drawing.LineTo(Pixel(edge[1]), true, false);
            }
        geometry.Freeze();
        return geometry;
    }
}
