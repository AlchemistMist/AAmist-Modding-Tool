// Author: AAmistAI
using MistCore.Localisation;
using System.Windows;
using MistModules.Items.Services;

namespace MistModules.Items.Layout;

public partial class ItemCreateWindow : Window
{
    public string ItemName => NameInput.Text;
    public string Description => DescriptionInput.Text;
    public long CategoryId => ((ItemCategory)CategoryInput.SelectedItem).Id;

    internal ItemCreateWindow(IReadOnlyList<ItemCategory> categories, bool baseLanguage, string language)
    {
        InitializeComponent();
        CategoryInput.ItemsSource = categories;
        CreateNote.Text = baseLanguage
            ? UiText.Get("Items.CreateItemInBaseLanguageHint")
            : UiText.Format("Items.CreateItemInDraftLanguageHint", language.ToUpperInvariant());
        Loaded += (_, _) => NameInput.Focus();
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ItemName) || CategoryInput.SelectedItem is not ItemCategory)
        {
            Feedback.Text = UiText.Get("Items.CreateItemRequiresNameAndCategoryError");
            return;
        }
        DialogResult = true;
    }
}
