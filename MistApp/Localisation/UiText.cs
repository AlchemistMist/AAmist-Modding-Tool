// Author: AAmistAI
using System.Globalization;
using System.Resources;
using System.Windows.Markup;

namespace MistApp.Localisation;

public static class UiText
{
    private static readonly ResourceManager Resources = new("MistApp.Localisation.UiStrings", typeof(UiText).Assembly);

    public static string Get(string key) =>
        Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;
}

[MarkupExtensionReturnType(typeof(string))]
public sealed class TextExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => UiText.Get(key);
}
