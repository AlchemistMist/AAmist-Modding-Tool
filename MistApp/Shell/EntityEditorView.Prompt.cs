// Author: AAmistAI
using System.Windows.Controls;
using MistCore.Db.Game.Editing;
using MistUi.PromptContext;
using PromptSource = MistUi.PromptContext.PromptContext;

namespace MistApp.Shell;

public partial class EntityEditorView
{
    private void InstallPromptContext()
    {
        PromptSource.SetProvider(Results, (target, fields) =>
        {
            fields.Add("Module / mode", _service.Profile.Title);
            if (target.Data is not SearchResult row) return;
            fields.AddValue("Entity ID", row.Id);
            fields.Add("Entity", row.Name);
            fields.Add("Status", row.DiagnosticState);
        });
    }

    private void InstallRecordPromptContext(DataGrid grid, EntityRecord record)
    {
        PromptSource.SetProvider(grid, (target, fields) =>
        {
            fields.Add("Module / mode", _service.Profile.Title);
            if (_detail is { } detail)
            {
                fields.AddValue("Entity ID", detail.Id);
                fields.Add("Entity", detail.Name);
            }
            fields.Add("Table", record.Table);
            fields.AddValue("Record ID", record.Id);
            if (target.Data is not FieldEditor field) return;
            fields.Add("Field", field.Name);
            fields.Add("Value", field.IsNull ? "NULL" : string.IsNullOrWhiteSpace(field.Value) ? "(empty)" : field.Value);
            if (field.Dirty) fields.Add("State", "Unsaved value");
        });
    }
}
