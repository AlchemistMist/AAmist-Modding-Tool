// Author: AAmistAI
using SharedText = MistCore.Localisation.UiText;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using MistApp.Localisation;
using MistApp.Shell;
using System.Windows.Automation;
using System.Xml.Linq;
using AvalonDock.Layout;
using MistModules.Contracts;

namespace MistApp;

public partial class MainWindow
{
    private readonly string _sessionPath;
    private SessionState? _savedSession;
    private bool _sessionStarted;

    private void InitializeSession()
    {
        try
        {
            _savedSession = SessionState.Load(_sessionPath);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Could not read saved session: {ex.Message}");
        }
        RestoreSessionButton.IsEnabled = _savedSession is not null;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        // Opening and closing only the welcome screen must not erase the last workspace.
        if (!_sessionStarted && _savedSession is not null) return;
        try
        {
            var serializer = new SessionLayoutSerializer(DockManager);
            using var writer = new StringWriter();
            serializer.Serialize(writer);
            var bounds = RestoreBounds;
            new SessionState(writer.ToString(), _instanceTracker.OpenInstances.ToList(),
                bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                WindowState == WindowState.Maximized,
                _instanceDocs.Where(p => p.Value.Content is IDataWindowSessionContent)
                    .ToDictionary(p => p.Key, p => ((IDataWindowSessionContent)p.Value.Content).CaptureState()))
                .Save(_sessionPath);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Could not save session: {ex.Message}");
            MessageBox.Show(this, SharedText.Format("Shell.SessionSaveFailedMessage", ex.Message),
                UiText.Get("WindowTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void RestoreSession_Click(object sender, RoutedEventArgs e)
    {
        if (_savedSession is not { } saved) return;
        var previousLayout = DockManager.Layout;
        var welcomeContent = WelcomeDocument.Content;
        try
        {
            var xml = XDocument.Parse(saved.LayoutXml);
            var ids = xml.Descendants().Attributes("ContentId").Select(a => a.Value).ToList();
            if (!ids.Contains("WelcomeDoc") || ids.Count != ids.Distinct().Count())
                throw new InvalidDataException("The saved layout has missing or duplicate tabs.");

            var contents = new Dictionary<string, object> { ["WelcomeDoc"] = welcomeContent };
            var instances = saved.Instances.Where(i =>
                ids.Contains(i.InstanceId) && _modules.GetById(i.ModuleId)?.DataWindow is not null).ToList();
            foreach (var info in instances)
            {
                var descriptor = _modules.GetById(info.ModuleId)!.DataWindow!;
                var content = BuildInstanceContent(info.ModuleId, descriptor);
                if (content is IDataWindowSessionContent sessionContent
                    && saved.ContentStates?.TryGetValue(info.InstanceId, out var state) == true)
                    sessionContent.RestoreState(state);
                contents.Add(info.InstanceId, content);
            }

            var serializer = new SessionLayoutSerializer(DockManager);
            serializer.LayoutSerializationCallback += (_, args) =>
            {
                if (contents.TryGetValue(args.Model.ContentId ?? "", out var content))
                    args.Content = content;
                else
                    args.Cancel = true;
            };
            using var reader = new StringReader(saved.LayoutXml);
            serializer.Deserialize(reader);

            _instanceTracker.CloseAll();
            _instanceDocs.Clear();
            foreach (var info in instances)
            {
                var doc = DockManager.Layout.Descendents().OfType<LayoutDocument>()
                    .FirstOrDefault(d => d.ContentId == info.InstanceId);
                if (doc is null) continue;
                var descriptor = _modules.GetById(info.ModuleId)!.DataWindow!;
                var title = ShellLabels.ModuleTitle(info.ModuleId, descriptor.DisplayName);
                doc.Title = descriptor.SingleInstance ? title : $"{title}-{info.InstanceNumber}";
                AutomationProperties.SetName(doc, doc.Title);
                if (doc.Content is FrameworkElement element) AutomationProperties.SetName(element, doc.Title);
                _instanceTracker.Restore(info with { Title = doc.Title });
                _instanceDocs.Add(info.InstanceId, doc);
                AttachContentCloseGuard(doc);
                var id = info.InstanceId;
                doc.Closed += (_, _) =>
                {
                    _instanceTracker.Close(id);
                    _instanceDocs.Remove(id);
                };
            }
            var welcome = DockManager.Layout.Descendents().OfType<LayoutDocument>()
                .First(d => d.ContentId == "WelcomeDoc");
            welcome.CanClose = false;
            welcome.Title = UiText.Get("Welcome");
            RestoreWindowBounds(saved);
            _sessionStarted = true;
            RestoreSessionButton.IsEnabled = false;
            StatusText.Text = SharedText.Get("Shell.SessionRestoreSucceededStatus");
        }
        catch (Exception ex)
        {
            DockManager.Layout = previousLayout;
            Trace.TraceWarning($"Could not restore session: {ex.Message}");
            StatusText.Text = SharedText.Get("Shell.SessionRestoreFailedStatus");
        }
    }

    private void RestoreWindowBounds(SessionState saved)
    {
        if (!double.IsFinite(saved.Width) || !double.IsFinite(saved.Height)
            || !double.IsFinite(saved.Left) || !double.IsFinite(saved.Top)) return;
        WindowState = WindowState.Normal;
        Width = Math.Clamp(saved.Width, 400, Math.Max(400, SystemParameters.VirtualScreenWidth));
        Height = Math.Clamp(saved.Height, 300, Math.Max(300, SystemParameters.VirtualScreenHeight));
        Left = Math.Clamp(saved.Left, SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenLeft + Math.Max(0, SystemParameters.VirtualScreenWidth - Width));
        Top = Math.Clamp(saved.Top, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenTop + Math.Max(0, SystemParameters.VirtualScreenHeight - Height));
        if (saved.Maximized) WindowState = WindowState.Maximized;
    }
}
