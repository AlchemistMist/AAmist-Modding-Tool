// Author: AAmistAI
using System.Windows.Media;
using MistCore.Data.Imaging;
using MistModules.Buffs.Services;

namespace MistApp.Shell;

public sealed class BuffsView : EntityEditorView
{
    public BuffsView(BuffsService service, IconLoader? icons = null)
        : base(service, searchIcons: icons is null ? null : ids =>
        {
            var filenames = service.GetIcons(ids);
            return ids.ToDictionary(id => id, id => icons.Load(filenames.GetValueOrDefault(id)) is { } image
                ? (ImageSource?)MistUi.MapViewport.DdsBitmap.Create(image) : null);
        }) { }
}
