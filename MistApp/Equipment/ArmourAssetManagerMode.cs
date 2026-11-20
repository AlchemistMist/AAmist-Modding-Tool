// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MistApp.Shell;

namespace MistApp.Equipment;

/// <summary>The mode opens a separate manager window, using this module instance's shared session.</summary>
public sealed class ArmourAssetManagerMode : UserControl
{
    private bool activating;
    private readonly TextBlock status = new() { Text = "Open Armour Asset Manager in its own window. Blender starts when you open the window, not when selecting this mode.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
    public ArmourAssetManagerMode()
    {
        var root = new StackPanel();
        root.Children.Add(status);
        var open = new Button { Content = "Open Armour Asset Manager", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12), Padding = new Thickness(12, 6, 12, 6) };
        open.Click += async (_, _) => await Activate();
        root.Children.Add(open);Content = root;
    }
    private async Task Activate()
    {
        if (activating) return;
        activating = true;
        try
        {
            DependencyObject? ancestor = this;
            while (ancestor != null && ancestor is not ModuleModeHost) ancestor = VisualTreeHelper.GetParent(ancestor);
            if (ancestor is not ModuleModeHost host || host.GetCreatedModeContent("Manage") is not EquipmentWorkspace workspace)
                throw new InvalidOperationException("The Equipment Manager workspace is not available.");
            await workspace.OpenArmourAssetManagerAsync(Window.GetWindow(this));
        }
        catch (Exception error) { status.Text = error.Message; }
        finally { activating = false; }
    }
}
