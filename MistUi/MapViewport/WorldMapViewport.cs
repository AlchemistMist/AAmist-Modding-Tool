// Author: AAmistAI
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MistCore.Data.Imaging;

namespace MistUi.MapViewport;

/// <summary>A layered world-coordinate viewport. DDS decoding is lazy and limited to visible artwork.</summary>
public sealed class WorldMapViewport : FrameworkElement, IDisposable
{
    private const long CacheBudget = 256L * 1024 * 1024;
    private readonly MapCamera _camera = new();
    private readonly Dictionary<string, Texture> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<WorldMapImage, Geometry> _clips = [];
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _errors = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _decodeSlots = new(2);
    private CancellationTokenSource _loading = new();
    private WorldMapScene? _scene;
    private Point? _drag;
    private MouseButton? _dragButton;
    private bool _fitOnResize = true;
    private bool _disposed;
    private long _access;
    private bool _showGrid = true;

    public WorldMapViewport()
    {
        MistUi.PromptContext.PromptContext.SetProvider(this, (target, fields) =>
        {
            fields.Add("Map surface", "World map");
            fields.AddValue("Zoom", Zoom);
            fields.AddValue("Grid visible", ShowGrid);
            if (_scene is null) { fields.Add("Scene", "No map loaded"); return; }
            fields.Add("World bounds", _scene.WorldBounds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            fields.AddValue("Cell size", _scene.CellSize);
            fields.Add("Visible layers", string.Join(", ", _scene.Layers.Where(layer => layer.IsVisible).Take(8).Select(layer => layer.Name)));
            if (target.PointerPosition is { } point)
            {
                var world = ViewToWorld(point);
                fields.AddValue("World X", world.X);
                fields.AddValue("World Y", world.Y);
            }
        });
        Focusable = true;
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Unloaded += (_, _) => EndDrag();
    }

    public event EventHandler? ViewportChanged;
    public double Zoom => _camera.Zoom;
    public Point? CursorWorldPosition { get; private set; }
    public IReadOnlyCollection<string> TextureErrors => _errors.Values.ToArray();
    public int LoadedTextureCount => _textures.Count;
    public int PendingTextureCount => _pending.Count;
    public bool ShowGrid { get => _showGrid; set { _showGrid = value; InvalidateVisual(); } }

    public void SetScene(WorldMapScene scene)
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(scene);
        if (scene.WorldBounds.IsEmpty || scene.WorldBounds.Width <= 0 || scene.WorldBounds.Height <= 0 ||
            !double.IsFinite(scene.CellSize) || scene.CellSize <= 0) throw new ArgumentException("Invalid world grid.", nameof(scene));
        _loading.Cancel(); _loading.Dispose(); _loading = new();
        _pending.Clear(); _textures.Clear(); _clips.Clear(); _errors.Clear();
        _scene = scene;
        _camera.Reset();
        CursorWorldPosition = null;
        Fit();
    }

    public void Fit()
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        _fitOnResize = true;
        if (_scene is not null && ActualWidth > 0 && ActualHeight > 0)
        {
            var plane = WorldMapCoordinates.ToViewPlane(_scene.WorldBounds);
            _camera.Fit((int)Math.Ceiling(plane.Width), (int)Math.Ceiling(plane.Height), ActualWidth, ActualHeight);
            _camera.Pan(new Vector(-plane.X * _camera.Zoom, -plane.Y * _camera.Zoom));
        }
        Changed();
    }

    public Point ViewToWorld(Point point)
    {
        var plane = _camera.ViewToTexture(point);
        return new(plane.X, -plane.Y);
    }

    public void ZoomAt(double factor, Point point)
    {
        VerifyAccess();
        if (_disposed || _scene is null) return;
        _fitOnResize = false;
        _camera.ZoomAt(factor, point);
        Changed();
    }

    public void RefreshLayers() => Changed();

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var viewport = new Rect(RenderSize);
        dc.DrawRectangle(TryFindResource("Theme.BackgroundDeep") as Brush, null, viewport);
        if (_scene is null || viewport.Width <= 0 || viewport.Height <= 0 || _disposed) return;
        dc.PushClip(new RectangleGeometry(viewport));
        dc.PushTransform(new MatrixTransform(_camera.Zoom, 0, 0, _camera.Zoom, _camera.Offset.X, _camera.Offset.Y));
        var dpi = VisualTreeHelper.GetDpi(this);
        foreach (var layer in _scene.Layers)
        {
            if (!layer.IsVisible || !double.IsFinite(layer.Opacity) || layer.Opacity <= 0) continue;
            dc.PushOpacity(Math.Clamp(layer.Opacity, 0, 1));
            foreach (var image in layer.Images)
            {
                var plane = WorldMapCoordinates.ToViewPlane(image.WorldBounds);
                var screen = Screen(plane);
                if (!screen.IntersectsWith(viewport)) continue;
                var displaySize = 32;
                var requested = Math.Max(screen.Width * dpi.DpiScaleX, screen.Height * dpi.DpiScaleY);
                while (displaySize < requested && displaySize < 16384) displaySize *= 2;
                var textureKey = image.FilePath + "|" + displaySize;
                if (!_textures.TryGetValue(textureKey, out var texture))
                {
                    RequestTexture(image.FilePath, textureKey, displaySize);
                    texture = _textures.Where(p => p.Key.StartsWith(image.FilePath + "|", StringComparison.OrdinalIgnoreCase))
                        .Select(p => p.Value).MaxBy(t => t.Image.Width);
                    if (texture is null) continue;
                }
                texture.Access = ++_access;
                var mip = WorldMapCoordinates.SelectMip(texture.Image, screen, dpi.DpiScaleX, dpi.DpiScaleY);
                if (texture.Mip != mip)
                {
                    texture.Bitmap = DdsBitmap.Create(texture.Image, mip);
                    texture.Mip = mip;
                }
                if (image.Mask is not null)
                {
                    if (!_clips.TryGetValue(image, out var clip))
                    {
                        clip = MakeClip(image);
                        _clips.Add(image, clip);
                    }
                    dc.PushClip(clip);
                }
                dc.DrawImage(texture.Bitmap, plane);
                if (image.Mask is not null) dc.Pop();
            }
            dc.Pop();
        }
        dc.Pop();
        if (_showGrid) DrawGrid(dc, viewport);
        dc.Pop();
    }

    private Rect Screen(Rect plane) => new(plane.X * _camera.Zoom + _camera.Offset.X,
        plane.Y * _camera.Zoom + _camera.Offset.Y, plane.Width * _camera.Zoom, plane.Height * _camera.Zoom);

    private static Geometry MakeClip(WorldMapImage image)
    {
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var context = geometry.Open())
            foreach (var owned in image.Mask!)
            {
                var rect = Rect.Intersect(owned, image.WorldBounds);
                if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0) continue;
                var plane = WorldMapCoordinates.ToViewPlane(rect);
                context.BeginFigure(plane.TopLeft, true, true);
                context.LineTo(plane.TopRight, false, false);
                context.LineTo(plane.BottomRight, false, false);
                context.LineTo(plane.BottomLeft, false, false);
            }
        geometry.Freeze();
        return geometry;
    }

    private void DrawGrid(DrawingContext dc, Rect viewport)
    {
        var grid = _scene!;
        var screen = Screen(WorldMapCoordinates.ToViewPlane(grid.WorldBounds));
        if (!screen.IntersectsWith(viewport)) return;
        var brush = TryFindResource("Theme.MapCellGrid") as Brush;
        if (brush is null) return;
        var pen = new Pen(brush, 1);
        // Keep individual cells at ordinary zoom; suppress dense lines below two screen pixels.
        var step = grid.CellSize;
        while (step * _camera.Zoom < 2) step *= 2;
        dc.PushClip(new RectangleGeometry(Rect.Intersect(screen, viewport)));
        for (var x = grid.WorldBounds.Left; x <= grid.WorldBounds.Right; x += step)
        {
            var sx = x * _camera.Zoom + _camera.Offset.X;
            if (sx >= viewport.Left && sx <= viewport.Right) dc.DrawLine(pen, new(sx, screen.Top), new(sx, screen.Bottom));
        }
        for (var y = grid.WorldBounds.Top; y <= grid.WorldBounds.Bottom; y += step)
        {
            var sy = -y * _camera.Zoom + _camera.Offset.Y;
            if (sy >= viewport.Top && sy <= viewport.Bottom) dc.DrawLine(pen, new(screen.Left, sy), new(screen.Right, sy));
        }
        dc.DrawRectangle(null, pen, screen);
        dc.Pop();
    }

    private void RequestTexture(string path, string key, int displaySize)
    {
        if (_pending.Contains(key) || _errors.ContainsKey(key)) return;
        _pending.Add(key);
        _ = LoadTextureAsync(path, key, displaySize, _loading.Token);
    }

    private async Task LoadTextureAsync(string path, string key, int displaySize, CancellationToken token)
    {
        DdsImage? image = null;
        string? error = null;
        try
        {
            await _decodeSlots.WaitAsync(token).ConfigureAwait(false);
            try
            {
                image = await Task.Run(() => DdsLoader.Load(path, displaySize), token).ConfigureAwait(false);
                DdsBitmap.ValidateTexture(image);
            }
            finally { _decodeSlots.Release(); }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { error = $"{System.IO.Path.GetFileName(path)}: {ex.Message}"; }
        if (token.IsCancellationRequested || Dispatcher.HasShutdownStarted) return;
        await Dispatcher.InvokeAsync(() =>
        {
            if (_disposed || token.IsCancellationRequested) return;
            _pending.Remove(key);
            if (error is not null) _errors[key] = error;
            else if (image is not null)
            {
                var texture = new Texture(image) { Access = ++_access };
                while (_textures.Count > 0 && _textures.Values.Sum(t => t.Bytes) + texture.Bytes > CacheBudget)
                {
                    var oldest = _textures.MinBy(p => p.Value.Access).Key;
                    _textures.Remove(oldest);
                }
                _textures[key] = texture;
            }
            Changed();
        });
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (_fitOnResize && !_disposed) Fit(); else Changed();
    }
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) { base.OnDpiChanged(oldDpi, newDpi); Changed(); }
    protected override HitTestResult? HitTestCore(PointHitTestParameters p)
        => new Rect(RenderSize).Contains(p.HitPoint) ? new PointHitTestResult(this, p.HitPoint) : null;
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_scene is null) return;
        ZoomAt(Math.Pow(1.2, e.Delta / 120.0), e.GetPosition(this)); e.Handled = true;
    }
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (_scene is null || e.ChangedButton is not (MouseButton.Left or MouseButton.Middle)) return;
        Focus();
        if (!CaptureMouse()) return;
        _drag = e.GetPosition(this); _dragButton = e.ChangedButton; _fitOnResize = false; Cursor = Cursors.SizeAll; e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = e.GetPosition(this);
        if (_drag is { } previous) { _camera.Pan(point - previous); _drag = point; e.Handled = true; }
        CursorWorldPosition = _scene is null ? null : ViewToWorld(point);
        Changed();
    }
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        CursorWorldPosition = null;
        Changed();
    }
    protected override void OnMouseUp(MouseButtonEventArgs e) { base.OnMouseUp(e); if (e.ChangedButton == _dragButton) { EndDrag(); e.Handled = true; } }
    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); _drag = null; _dragButton = null; Cursor = null; }
    private void EndDrag() { _drag = null; _dragButton = null; Cursor = null; if (IsMouseCaptured) ReleaseMouseCapture(); }
    private void Changed() { InvalidateVisual(); ViewportChanged?.Invoke(this, EventArgs.Empty); }

    public void Dispose()
    {
        VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        EndDrag(); _loading.Cancel(); _loading.Dispose();
        _scene = null; _textures.Clear(); _pending.Clear(); _clips.Clear(); _errors.Clear(); ViewportChanged = null;
    }

    private sealed class Texture(DdsImage image)
    {
        public DdsImage Image { get; } = image;
        public int Mip { get; set; } = -1;
        public BitmapSource? Bitmap { get; set; }
        public long Access { get; set; }
        public long Bytes => Image.PixelData.LongLength + Image.MipLevels.Sum(m => m.Data.LongLength) +
            (Bitmap is null ? 0 : (long)Bitmap.PixelWidth * Bitmap.PixelHeight * ((Bitmap.Format.BitsPerPixel + 7) / 8));
    }
}
