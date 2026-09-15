// Author: AAmistAI

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MistCore.Db.Game;
using MistCore.Tools;
using MistModules.Contracts;

namespace MistApp;

public partial class MainWindow : Window
{
    private readonly ToolCatalog _catalog;
    private readonly GameDatabase _gameDb;

    public MainWindow(ToolCatalog catalog, GameDatabase gameDb, Router router)
    {
        InitializeComponent();

        _catalog = catalog;
        _gameDb = gameDb;
        BuildMenu();
        UpdateStatus(gameDb);

        router.Handle<GameDbChanged>(_ => Dispatcher.Invoke(() => UpdateStatus(_gameDb)));
    }

    /// <summary>
    /// Walk ToolCatalog.All and build nested menus from each tool's
    /// slash-delimited MenuPath. "A/B/C" becomes menu A, submenu B, leaf C.
    /// </summary>
    private void BuildMenu()
    {
        foreach (var tool in _catalog.All)
        {
            var segments = tool.MenuPath.Split('/');
            ItemCollection target = MainMenu.Items;

            // Create or find parent menus for every segment except the leaf.
            for (int i = 0; i < segments.Length - 1; i++)
            {
                var existing = FindChildMenuItem(target, segments[i]);
                if (existing is not null)
                {
                    target = existing.Items;
                }
                else
                {
                    var parent = new MenuItem { Header = segments[i] };
                    target.Add(parent);
                    target = parent.Items;
                }
            }

            // Leaf item - clicking opens a ToolDialog for this tool.
            var leaf = new MenuItem { Header = segments[^1] };
            var capturedTool = tool;
            leaf.Click += (_, _) => OpenToolDialog(capturedTool);
            target.Add(leaf);
        }
    }

    private static MenuItem? FindChildMenuItem(ItemCollection items, string header)
    {
        foreach (var item in items)
        {
            if (item is MenuItem mi
                && string.Equals(mi.Header?.ToString(), header, StringComparison.Ordinal))
            {
                return mi;
            }
        }
        return null;
    }

    private void OpenToolDialog(ITool tool)
    {
        var dialog = new Shell.ToolDialog(tool) { Owner = this };
        dialog.ShowDialog();
    }

    private void UpdateStatus(GameDatabase gameDb)
    {
        if (gameDb.IsOpen)
        {
            StatusText.Text = "Game database loaded.";
            StatusText.ClearValue(ForegroundProperty);
        }
        else
        {
            StatusText.Text =
                $"No game db found. Expected: {gameDb.FilePath}. Game db tooling arrives in a later update.";
            if (TryFindResource("Theme.Warning") is Brush warningBrush)
                StatusText.Foreground = warningBrush;
        }
    }
}
