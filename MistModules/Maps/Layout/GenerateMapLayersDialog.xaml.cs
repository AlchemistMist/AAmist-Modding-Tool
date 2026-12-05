// Author: AAmistAI
using MistCore.Localisation;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MistModules.Maps.Services;

namespace MistModules.Maps.Layout;

public partial class GenerateMapLayersDialog : Window
{
    private readonly MainWorldLayerGenerator _generator;
    private CancellationTokenSource? _generation;
    private bool _closeRequested;
    public MapLayerGenerationResult? Result { get; private set; }

    public GenerateMapLayersDialog(MainWorldLayerGenerator generator, string sourceRoot)
    {
        InitializeComponent();
        _generator = generator;
        SourceFolder.Text = sourceRoot;
        OutputFolder.Text = UiText.Format("Maps.DdsOutputFolderFormat", generator.OutputRoot);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = UiText.Get("Maps.ChooseGeneratorGameFolderDialogTitle"), InitialDirectory = SourceFolder.Text };
        if (picker.ShowDialog(this) == true) SourceFolder.Text = picker.FolderName;
    }

    private async void Generate_Click(object sender, RoutedEventArgs e)
    {
        if (_generation is not null) return;
        var layers = new List<string>();
        foreach (var (control, key) in new[] { (TerrainColour, "ctc_cells"), (Heightmap, "heightmap"),
            (Materials, "material_cells"), (Contours, "contour_cells"), (TiledTerrain, "tiled_ready") })
            if (control.IsChecked == true) layers.Add(key);
        if (layers.Count == 0) { Status.Text = UiText.Get("Maps.SelectAtLeastOneLayer"); return; }
        var overlay = (string)((ComboBoxItem)Overlay.SelectedItem).Tag;
        using var cancellation = _generation = new CancellationTokenSource();
        OptionsPanel.IsEnabled = GenerateButton.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        Status.Text = UiText.Get("Maps.GenerationStartingStatus");
        try
        {
            Result = await _generator.GenerateAsync(new(SourceFolder.Text, layers, (int)Brightness.Value, (int)Contrast.Value, overlay),
                new Progress<string>(message => Status.Text = message), cancellation.Token);
        }
        catch (OperationCanceledException) { Status.Text = UiText.Get("Maps.GenerationCancelledStatus"); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Status.Text = ex.Message;
            Status.ToolTip = ex.ToString();
        }
        finally
        {
            _generation = null;
            OptionsPanel.IsEnabled = GenerateButton.IsEnabled = true;
            Progress.Visibility = Visibility.Collapsed;
            CancelButton.Content = UiText.Get("Common.Cancel");
        }
        if (Result is not null) DialogResult = true;
        else if (_closeRequested) Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_generation is null) { Close(); return; }
        _closeRequested = true;
        CancelButton.Content = UiText.Get("Maps.CancellingGenerationAction");
        _generation.Cancel();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_generation is null) return;
        e.Cancel = true;
        _closeRequested = true;
        _generation.Cancel();
        Status.Text = UiText.Get("Maps.GenerationCancellingStatus");
    }
}
