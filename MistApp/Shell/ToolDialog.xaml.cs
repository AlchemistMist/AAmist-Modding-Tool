// ToolDialog.xaml.cs - Author: AAmistAI
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using MistCore.Localisation;
using MistCore.Tools;

namespace MistApp.Shell;

/// <summary>
/// Generic dialog that renders any ITool's element list and dispatches
/// button clicks. Built once in the shell - adding a new tool never
/// touches this file.
/// </summary>
public partial class ToolDialog : Window
{
    private readonly ITool _tool;
    private readonly Dictionary<string, TextBox> _inputBoxes = new();
    private readonly List<(string Label, TextBox Box)> _requiredFields = new();

    public ToolDialog(ITool tool)
    {
        InitializeComponent();
        _tool = tool;

        // Title = last segment of the slash-delimited MenuPath.
        var segments = tool.MenuPath.Split('/');
        Title = ShellLabels.ToolMenuSegment(segments[^1]);

        BuildElements();
    }

    // -----------------------------------------------------------------
    //  Element rendering - one method per ToolElement subtype.
    //  The switch throws on unknown subtypes so new element types
    //  surface immediately instead of being silently dropped.
    // -----------------------------------------------------------------

    private void BuildElements()
    {
        foreach (var el in _tool.Elements)
        {
            ElementsPanel.Children.Add(el switch
            {
                LabelElement lbl    => MakeLabel(lbl),
                TextInput txt       => MakeTextInput(txt),
                PathInput path      => MakePathInput(path),
                ImageElement img    => MakeImage(img),
                ButtonElement btn   => MakeButton(btn),
                _ => throw new NotSupportedException(
                    UiText.Format("Tooling.DialogUnsupportedElementType", el.GetType().FullName)),
            });
        }
    }

    private static FrameworkElement MakeLabel(LabelElement el)
    {
        return new TextBlock
        {
            Text = el.Text,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        };
    }

    private FrameworkElement MakeTextInput(TextInput el)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(MakeFieldLabel(el.Label, el.Required));

        var box = new TextBox
        {
            Text = el.Default ?? string.Empty,
            Tag = el.Id,
            Padding = new Thickness(4, 3, 4, 3),
        };

        panel.Children.Add(box);
        RegisterInput(el.Id, box, el.Label, el.Required);
        return panel;
    }

    private FrameworkElement MakePathInput(PathInput el)
    {
        var outer = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        outer.Children.Add(MakeFieldLabel(el.Label, el.Required));

        var row = new DockPanel();

        var browse = new Button
        {
            Content = UiText.Get("Common.BrowseForPath"),
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(6, 0, 0, 0),
        };
        DockPanel.SetDock(browse, Dock.Right);

        var box = new TextBox
        {
            Text = el.Default ?? string.Empty,
            Tag = el.Id,
            Padding = new Thickness(4, 3, 4, 3),
        };

        browse.Click += (_, _) => BrowsePath(el.Kind, box);

        // Dock order matters: button docked right first, TextBox fills the rest.
        row.Children.Add(browse);
        row.Children.Add(box);

        outer.Children.Add(row);
        RegisterInput(el.Id, box, el.Label, el.Required);
        return outer;
    }

    private FrameworkElement MakeImage(ImageElement el)
    {
        try
        {
            var fullPath = Path.GetFullPath(el.ImagePath);
            if (!File.Exists(fullPath))
                return MakeImagePlaceholder(el.ImagePath);

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(fullPath, UriKind.Absolute);
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();

            return new Image
            {
                Source = bitmap,
                Stretch = Stretch.Uniform,
                MaxHeight = 200,
                Margin = new Thickness(0, 0, 0, 8),
            };
        }
        catch
        {
            // Missing, corrupt, or unreadable image - never throw.
            return MakeImagePlaceholder(el.ImagePath);
        }
    }

    private FrameworkElement MakeButton(ButtonElement el)
    {
        var button = new Button
        {
            Content = el.Text,
            Tag = el.Id,
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, 4, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
        };

        button.Click += async (_, _) => await HandleButtonClickAsync(el.Id);
        return button;
    }

    // -----------------------------------------------------------------
    //  Shared helpers
    // -----------------------------------------------------------------

    private TextBlock MakeFieldLabel(string label, bool required)
    {
        var tb = new TextBlock
        {
            Text = required ? UiText.Format("Tooling.DialogRequiredFieldLabel", label) : label,
            Margin = new Thickness(0, 0, 0, 4),
        };
        if (TryFindResource("Theme.TextLabel") is Brush brush)
            tb.Foreground = brush;
        return tb;
    }

    private FrameworkElement MakeImagePlaceholder(string imagePath)
    {
        var tb = new TextBlock
        {
            Text = UiText.Format("Tooling.DialogImageNotFound", imagePath),
            TextWrapping = TextWrapping.Wrap,
            FontStyle = FontStyles.Italic,
            Margin = new Thickness(0, 0, 0, 8),
        };
        if (TryFindResource("Theme.TextDim") is Brush brush)
            tb.Foreground = brush;
        return tb;
    }

    private void RegisterInput(string id, TextBox box, string label, bool required)
    {
        _inputBoxes[id] = box;
        if (required)
            _requiredFields.Add((label, box));
    }

    private void BrowsePath(PathKind kind, TextBox target)
    {
        if (kind == PathKind.Folder)
        {
            var dlg = new OpenFolderDialog { Title = UiText.Get("Tooling.DialogChooseFolderTitle") };
            if (!string.IsNullOrWhiteSpace(target.Text))
                dlg.InitialDirectory = target.Text;
            if (dlg.ShowDialog(this) == true)
                target.Text = dlg.FolderName;
        }
        else if (kind == PathKind.SaveFile)
        {
            var dlg = new SaveFileDialog { Title = UiText.Get("Tooling.DialogChooseOutputFileTitle") };
            if (!string.IsNullOrWhiteSpace(target.Text))
            {
                var dir = Path.GetDirectoryName(target.Text);
                if (!string.IsNullOrEmpty(dir))
                    dlg.InitialDirectory = dir;
                var filename = Path.GetFileName(target.Text);
                if (!string.IsNullOrEmpty(filename))
                    dlg.FileName = filename;
            }
            if (dlg.ShowDialog(this) == true)
                target.Text = dlg.FileName;
        }
        else
        {
            var dlg = new OpenFileDialog { Title = UiText.Get("Tooling.DialogChooseInputFileTitle") };
            if (!string.IsNullOrWhiteSpace(target.Text))
            {
                var dir = Path.GetDirectoryName(target.Text);
                if (!string.IsNullOrEmpty(dir))
                    dlg.InitialDirectory = dir;
            }
            if (dlg.ShowDialog(this) == true)
                target.Text = dlg.FileName;
        }
    }

    // -----------------------------------------------------------------
    //  Button dispatch
    // -----------------------------------------------------------------

    /// <summary>
    /// Validates required fields, collects input values, disables the UI,
    /// runs the tool, and shows the result. Wraps the tool call in
    /// Task.Run as insurance against tools that block despite the async
    /// signature. Progress(string) is created on the UI thread so its
    /// Report callback marshals back here automatically.
    /// </summary>
    private async Task HandleButtonClickAsync(string buttonId)
    {
        // Collect all input values keyed by element Id.
        var values = new Dictionary<string, string>();
        foreach (var (id, box) in _inputBoxes)
            values[id] = box.Text;

        // Required-field validation - show error and bail on first violation.
        foreach (var (label, box) in _requiredFields)
        {
            if (string.IsNullOrWhiteSpace(box.Text))
            {
                ShowStatus(UiText.Format("Tooling.DialogRequiredFieldIsEmpty", label), success: false);
                box.Focus();
                return;
            }
        }

        // Give the tool a chance to ask for confirmation (e.g. overwrite warnings).
        // Runs on the UI thread - expected to be a cheap check like File.Exists.
        var confirmQuestion = _tool.ConfirmBeforeRun(buttonId, values);
        if (confirmQuestion is not null)
        {
            var answer = MessageBox.Show(
                this,
                confirmQuestion,
                MistApp.Localisation.UiText.Get("WindowTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (answer != MessageBoxResult.Yes)
                return;
        }

        // Lock the entire elements panel during execution.
        ElementsPanel.IsEnabled = false;
        LogBox.Clear();
        ShowStatus(UiText.Get("Tooling.DialogRunningStatus"), success: null);

        try
        {
            var progress = new Progress<string>(line =>
            {
                LogBox.AppendText(line + Environment.NewLine);
                LogBox.ScrollToEnd();
            });

            var result = await Task.Run(
                () => _tool.OnButtonAsync(buttonId, values, progress));

            ShowStatus(result.Message, result.Success);
        }
        catch (Exception ex)
        {
            ShowStatus(UiText.Format("Tooling.DialogToolError", ex.Message), success: false);
        }
        finally
        {
            ElementsPanel.IsEnabled = true;
        }
    }

    private void ShowStatus(string message, bool? success)
    {
        StatusText.Text = message;

        string key = success switch
        {
            true  => "Theme.Success",
            false => "Theme.Error",
            null  => "Theme.TextDim",
        };

        if (TryFindResource(key) is Brush brush)
            StatusText.Foreground = brush;
    }
}
