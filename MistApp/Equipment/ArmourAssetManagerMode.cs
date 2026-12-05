// Author: AAmistAI
using MistCore.Localisation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MistApp.Shell;

namespace MistApp.Equipment;

public sealed class ArmourAssetManagerMode() : AssetManagerMode(weapons: false) { }
public sealed class WeaponAssetManagerMode() : AssetManagerMode(weapons: true) { }

/// <summary>Launches either read-only asset manager from the shared workspace.</summary>
public abstract class AssetManagerMode : UserControl
{
    private readonly bool weapons;
    private bool activating;
    private readonly TextBlock status = new() { Text = UiText.Get("Equipment.ArmourBrowser.ModeIntroduction"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12) };
    protected AssetManagerMode(bool weapons)
    {
        this.weapons = weapons;
        if (weapons) status.Text = UiText.Get("Equipment.WeaponBrowser.ModeIntroduction");
        var root = new StackPanel();
        root.Children.Add(status);
        var open = new Button { Content = UiText.Get(weapons ? "Equipment.WeaponBrowser.OpenWeaponManagerButton" : "Equipment.ArmourBrowser.OpenArmourManagerButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12), Padding = new Thickness(12, 6, 12, 6) };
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
                throw new InvalidOperationException(UiText.Get("Equipment.AssetBrowser.EquipmentWorkspaceNotAvailable"));
            if (weapons) workspace.OpenWeaponAssetManager(Window.GetWindow(this));
            else await workspace.OpenArmourAssetManagerAsync(Window.GetWindow(this));
        }
        catch (Exception error) { status.Text = error.Message; }
        finally { activating = false; }
    }
}
