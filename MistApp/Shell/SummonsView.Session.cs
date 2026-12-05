// Author: AAmistAI
using MistCore.Localisation;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using MistCore.Db.App;
using MistModules.Npcs.Services;

namespace MistApp.Shell;

public sealed partial class SummonsView
{
    private SummonModelAnnotation Annotation(long id) =>
        drafts.GetValueOrDefault(id) ?? annotations.GetValueOrDefault(id) ?? SummonModelAnnotation.Empty;

    private void DraftAnnotation()
    {
        if (changing || selected == null) return;
        drafts[selected.Id] = new(groupName.Text.Trim(), notes.Text);
        save.IsEnabled = true;
        annotationStatus.Text = UiText.Get("Npcs.SummonsSavingAnnotations");
        saveTimer.Stop();
        saveTimer.Start();
    }

    private bool FlushAnnotations()
    {
        saveTimer.Stop();
        if (drafts.Count == 0) return true;
        var updateGroups = false;
        try
        {
            foreach (var (id, value) in drafts.ToArray())
            {
                appDb.WriteSummonModelAnnotation(id, value);
                updateGroups |= value.Group != (annotations.GetValueOrDefault(id)?.Group ?? "");
                annotations[id] = value;
                drafts.Remove(id);
            }
            annotationStatus.Text = UiText.Get("Npcs.SummonsAnnotationsSaved");
            save.IsEnabled = false;
            return true;
        }
        catch (Exception error)
        {
            annotationStatus.Text = UiText.Format("Npcs.SummonsAnnotationSaveFailed", error.Message);
            return false;
        }
        finally
        {
            if (updateGroups)
            {
                changing = true;
                SetChoices();
                changing = false;
            }
            if (updateGroups || !string.IsNullOrWhiteSpace(search.Text)) Refresh();
        }
    }

    public bool IsBusy => false;
    public bool CanClose() => FlushAnnotations();
    public string CaptureState() => JsonSerializer.Serialize(pendingState ?? new SessionState(search.Text,
        (type.SelectedItem as FilterChoice)?.Value ?? "Mounts", (family.SelectedItem as FilterChoice)?.Value,
        (groups.SelectedItem as FilterChoice)?.Value, selected?.Id, sortColumn, sortDescending));

    public void RestoreState(string state)
    {
        var restored = JsonSerializer.Deserialize<SessionState>(state);
        if (restored == null) return;
        if (!initialized || type.SelectedIndex < 0) pendingState = restored;
        else ApplyState(restored);
    }

    private void ApplyState(SessionState state)
    {
        changing = true;
        search.Text = state.Search;
        PickChoice(type, TypeIds.Contains(state.Type) ? state.Type : "Mounts");
        SetChoices();
        PickChoice(family, state.Family);
        PickChoice(groups, state.Group);
        sortColumn = Enum.IsDefined(state.SortColumn) ? state.SortColumn : ResultColumn.Name;
        sortDescending = state.SortDescending;
        changing = false;
        Refresh(state.ModelId);
    }

    private sealed record SessionState(string Search, string Type, string? Family, string? Group, long? ModelId,
        ResultColumn SortColumn = ResultColumn.Name, bool SortDescending = false);
}
