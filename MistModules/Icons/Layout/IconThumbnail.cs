// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;
using MistModules.Icons.Services;

namespace MistModules.Icons.Layout;

public sealed class IconThumbnail : Image
{
    public static readonly DependencyProperty FilenameProperty = DependencyProperty.Register(nameof(Filename), typeof(string),
        typeof(IconThumbnail), new PropertyMetadata(null, Changed));
    public static readonly DependencyProperty ServiceProperty = DependencyProperty.Register(nameof(Service), typeof(IconService),
        typeof(IconThumbnail), new PropertyMetadata(null, Changed));

    public string? Filename { get => (string?)GetValue(FilenameProperty); set => SetValue(FilenameProperty, value); }
    public IconService? Service { get => (IconService?)GetValue(ServiceProperty); set => SetValue(ServiceProperty, value); }
    private int _version;

    public IconThumbnail()
    {
        Loaded += (_, _) => _ = RefreshAsync();
        Unloaded += (_, _) => { _version++; Source = null; };
    }

    private static void Changed(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is IconThumbnail { IsLoaded: true } thumbnail) _ = thumbnail.RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        var version = ++_version;
        Source = null;
        if (Service is not { } service || Filename is not { Length: > 0 } filename) return;
        try
        {
            var icon = await Task.Run(() => service.LoadExact(filename));
            if (version == _version && IsLoaded) Source = icon;
        }
        catch (ArgumentException) { /* A corrupt image should not break the result list. */ }
        catch (NotSupportedException) { /* The preview can report unsupported image formats. */ }
    }
}
