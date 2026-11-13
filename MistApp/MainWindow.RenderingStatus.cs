// Author: AAmistAI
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
        var label=active.Length>1?$"Rendering {active.Length} jobs":jobs[0].Label;
        RenderProgressText.Text=$"{label}: {processed:N0} / {total:N0} processed | {jobs.Sum(j=>j.Rendered):N0} rendered | {jobs.Sum(j=>j.Reused):N0} reused | {jobs.Sum(j=>j.Failed):N0} failed | {jobs.Sum(j=>j.Warned):N0} warnings";
    }
}
