// Author: AAmistAI
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MistCore.Data.Imaging;

namespace MistUi.MapViewport;

/// <summary>Shared native map surface. Modules own texture loading, their controls, and their overlays.</summary>
public sealed class DdsMapViewport : FrameworkElement, IDisposable
{
    private const int MaximumCachedMipCount = 3;
    private const long MaximumCacheBytes = 128L * 1024 * 1024;
    private readonly MapCamera _camera = new();
    private readonly Dictionary<int, BitmapSource> _bitmaps = [];
    private readonly LinkedList<int> _recentMips = [];
    private DdsImage? _texture;
    private long _cacheBytes;
    private bool _fitOnResize = true;
    private bool _disposed;
    private Point? _dragPoint;
    private MouseButton? _dragButton;

    public DdsMapViewport()
    {
        MistUi.PromptContext.PromptContext.SetProvider(this, (target, fields) =>
        {
            fields.Add("Map surface", "DDS texture");
            fields.AddValue("Zoom", CurrentZoom);
            if (_texture is null) { fields.Add("Texture", "No texture loaded"); return; }
            fields.AddValue("Texture width", _texture.Width);
            fields.AddValue("Texture height", _texture.Height);
            fields.AddValue("Mip level", CurrentMipLevel);
            if (target.PointerPosition is { } point)
            {
                var pixel = ViewToTexture(point);
                fields.AddValue("Texture X", pixel.X);
                fields.AddValue("Texture Y", pixel.Y);
            }
        });
        Focusable = true;
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public event EventHandler? ViewportChanged;
    public double CurrentZoom => _camera.Zoom;
    public int CurrentMipLevel { get; private set; } = -1;
    public Point TextureOffset => _camera.Offset;
    public Point ViewToTexture(Point viewportPoint) => _camera.ViewToTexture(viewportPoint);

    public void SetTexture(DdsImage texture)
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(texture);
        if (texture.Width <= 0 || texture.Height <= 0) throw new ArgumentException("Texture dimensions must be positive.", nameof(texture));
        DdsBitmap.ValidateTexture(texture);
        EndDrag();
        ClearBitmaps();
        _texture = texture;
        _camera.Reset();
        _fitOnResize = true;
        Fit();
    }

    public void ClearTexture()
    {
        VerifyAccess();
        EndDrag();
        _texture = null;
        ClearBitmaps();
        _camera.Reset();
        CurrentMipLevel = -1;
        Changed();
    }

    public void Fit()
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        _fitOnResize = true;
        if (_texture is not null) _camera.Fit(_texture.Width, _texture.Height, ActualWidth, ActualHeight);
        Changed();
    }

    public void ZoomAt(double factor, Point anchor)
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_texture is null || !double.IsFinite(factor) || factor <= 0 || !double.IsFinite(anchor.X) || !double.IsFinite(anchor.Y)) return;
        _fitOnResize = false;
        _camera.ZoomAt(factor, anchor);
        Changed();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var bounds = new Rect(RenderSize);
        drawingContext.DrawRectangle(TryFindResource("Theme.BackgroundDeep") as Brush, null, bounds);
        if (_texture is null || bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return;
        drawingContext.PushClip(new RectangleGeometry(bounds));
        drawingContext.DrawImage(GetBitmap(CurrentMipLevel), _camera.TextureBounds(_texture.Width, _texture.Height));
        drawingContext.Pop();
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)
        => new Rect(RenderSize).Contains(hitTestParameters.HitPoint) ? new PointHitTestResult(this, hitTestParameters.HitPoint) : null;

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (_fitOnResize && _texture is not null) _camera.Fit(_texture.Width, _texture.Height, sizeInfo.NewSize.Width, sizeInfo.NewSize.Height);
        Changed();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Changed();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_texture is null) return;
        ZoomAt(Math.Pow(1.2, e.Delta / 120.0), e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (_texture is null || e.ChangedButton is not (MouseButton.Left or MouseButton.Middle)) return;
        Focus();
        if (!CaptureMouse()) return;
        _dragPoint = e.GetPosition(this);
        _dragButton = e.ChangedButton;
        Cursor = Cursors.SizeAll;
        _fitOnResize = false;
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragPoint is not { } previous) return;
        var current = e.GetPosition(this);
        _camera.Pan(current - previous);
        _dragPoint = current;
        Changed();
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton != _dragButton) return;
        EndDrag();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragPoint = null;
        _dragButton = null;
        Cursor = null;
    }

    private void EndDrag()
    {
        _dragPoint = null;
        _dragButton = null;
        Cursor = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private void Changed()
    {
        if (_texture is not null)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            CurrentMipLevel = _camera.SelectMipLevel(_texture, dpi.DpiScaleX, dpi.DpiScaleY);
        }
        InvalidateVisual();
        ViewportChanged?.Invoke(this, EventArgs.Empty);
    }

    private BitmapSource GetBitmap(int level)
    {
        if (_bitmaps.TryGetValue(level, out var bitmap))
        {
            _recentMips.Remove(level);
            _recentMips.AddLast(level);
            return bitmap;
        }
        bitmap = DdsBitmap.Create(_texture!, level);
        var bytes = BitmapBytes(bitmap);
        // Keep at most one oversized surface, since the current surface must remain drawable.
        while (_recentMips.First is { } oldest && (_bitmaps.Count >= MaximumCachedMipCount || _cacheBytes + bytes > MaximumCacheBytes))
        {
            _cacheBytes -= BitmapBytes(_bitmaps[oldest.Value]);
            _bitmaps.Remove(oldest.Value);
            _recentMips.RemoveFirst();
        }
        _bitmaps.Add(level, bitmap);
        _recentMips.AddLast(level);
        _cacheBytes += bytes;
        return bitmap;
    }

    private static long BitmapBytes(BitmapSource bitmap) => (long)bitmap.PixelWidth * bitmap.PixelHeight * ((bitmap.Format.BitsPerPixel + 7) / 8);

    private void ClearBitmaps()
    {
        _bitmaps.Clear();
        _recentMips.Clear();
        _cacheBytes = 0;
    }

    public void Dispose()
    {
        VerifyAccess();
        if (_disposed) return;
        ClearTexture();
        ViewportChanged = null;
        _disposed = true;
    }
}
