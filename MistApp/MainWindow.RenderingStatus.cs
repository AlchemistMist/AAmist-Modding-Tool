// Author: AAmistAI
using MistCore.Localisation;
using System.Windows;
using MistModules.Contracts;
namespace MistApp;
public partial class MainWindow
{
    private readonly Dictionary<string,EquipmentRenderProgress> renderJobs = new();
    private void UpdateRenderProgress(EquipmentRenderProgress progress)
    {
        if(progress.IsRunning)renderJobs[progress.JobId]=progress;else renderJobs.Remove(progress.JobId);
        var active=renderJobs.Values.ToArray();
        var jobs=active.Length>0?active:[progress];
        var processed=jobs.Sum(j=>j.Processed);var total=jobs.Sum(j=>j.Total);
        RenderStatusItem.Visibility=Visibility.Visible;
        RenderProgressBar.IsIndeterminate=active.Length>0 && total==0;
        RenderProgressBar.Maximum=Math.Max(1,total);RenderProgressBar.Value=processed;
        var label=active.Length>1?UiText.Format("Shell.RenderingMultipleJobsLabel", active.Length):jobs[0].Label;
        RenderProgressText.Text=UiText.Format("Shell.RenderingProgressSummary", label, processed, total,
            jobs.Sum(j => j.Rendered), jobs.Sum(j => j.Reused), jobs.Sum(j => j.Failed), jobs.Sum(j => j.Warned));
    }
}
