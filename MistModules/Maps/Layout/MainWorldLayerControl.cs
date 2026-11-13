// Author: AAmistAI
using System.ComponentModel;
using System.Runtime.CompilerServices;
using MistUi.MapViewport;

namespace MistModules.Maps.Layout;

public sealed class MainWorldLayerControl(WorldMapLayer layer, Action changed) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Name => layer.Name;
    public bool HasImages => layer.Images.Count > 0;
    public string Description => $"{layer.Images.Count} image{(layer.Images.Count == 1 ? "" : "s")}" +
        (layer.Images.Any(i => i.Mask is not null) ? " | Sector masked" : "");
    public bool IsVisible
    {
        get => layer.IsVisible;
        set { if (layer.IsVisible == value) return; layer.IsVisible = value; Notify(); }
    }
    public double LayerOpacity
    {
        get => layer.Opacity;
        set { var next = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 1; if (layer.Opacity == next) return; layer.Opacity = next; Notify(); }
    }
    private void Notify([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new(name));
        changed();
    }
}
