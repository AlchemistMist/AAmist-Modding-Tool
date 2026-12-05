// Author: AAmistAI
using System.Windows.Markup;
using MistCore.Localisation;

namespace MistUi.Localisation;

[MarkupExtensionReturnType(typeof(string))]
public sealed class TextExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => UiText.Get(key);
}
