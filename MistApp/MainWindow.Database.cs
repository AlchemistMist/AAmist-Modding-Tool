// Author: AAmistAI
using System.Windows;
using AvalonDock.Layout;
using MistModules.Contracts;

namespace MistApp;

public partial class MainWindow
{
    private void ReloadDb_Click(object sender, RoutedEventArgs e)
    {
        if (_instanceDocs.Values.Select(d => d.Content).OfType<IDataWindowSessionContent>().Any(c => c.IsBusy))
        {
            StatusText.Text = "Wait for module operations to finish before reloading the database.";
            return;
        }
        ReloadDbButton.IsEnabled = false;
        try
        {
            // Capture every mode before reopening. Draft baselines are checked against refreshed data.
            var states = _instanceDocs.Where(p => p.Value.Content is IDataWindowSessionContent)
                .ToDictionary(p => p.Key, p => ((IDataWindowSessionContent)p.Value.Content).CaptureState());
            _gameDb.Close(); _gameDb.Open();
            if (!_gameDb.IsOpen)
            {
                StatusText.Text = "The game database file is missing. Module workspaces have been kept.";
                return;
            }
            var replacements = new List<(LayoutDocument Document, object Content)>();
            foreach (var info in _instanceTracker.OpenInstances)
            {
                if (!_instanceDocs.TryGetValue(info.InstanceId, out var doc)) continue;
                var descriptor = _modules.GetById(info.ModuleId)?.DataWindow;
                if (descriptor is null) continue;
                var content = BuildInstanceContent(info.ModuleId, descriptor);
                if (content is IDataWindowSessionContent session && states.TryGetValue(info.InstanceId, out var state))
                    session.RestoreState(state);
                replacements.Add((doc, content));
            }
            foreach (var replacement in replacements) replacement.Document.Content = replacement.Content;
            UpdateStatus(_gameDb);
            StatusText.Text = "Game database reloaded. Module workspaces refreshed; unapplied drafts preserved.";
        }
        catch (Exception ex) { StatusText.Text = $"Could not reload the game database: {ex.Message}"; }
        finally { ReloadDbButton.IsEnabled = true; }
    }
}
