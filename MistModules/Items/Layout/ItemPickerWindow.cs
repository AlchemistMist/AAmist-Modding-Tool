// Author: AAmistAI
using MistCore.Localisation;
using System.Windows;
using System.Windows.Controls;
using MistCore.Data.Imaging;
using MistCore.Db.Game;
using MistModules.Items.Services;
namespace MistModules.Items.Layout;

/// <summary>Reusable, selection-only item search. Never opens item editing.</summary>
public sealed class ItemPickerWindow : Window
{
    public long? SelectedItemId { get; private set; }
    public ItemPickerWindow(GameDatabase database,IconLoader icons,bool allowRemove = false)
    {
        Title=UiText.Get("Items.ChooseEquipmentItemDialogTitle");Width=1000;Height=720;MinWidth=650;MinHeight=450;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var root=new DockPanel();var bar=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(bar,Dock.Bottom);
        var select=new Button{Content=UiText.Get("Items.ConfirmSelectedEquipmentItemAction"),Margin=new Thickness(6),IsEnabled=false};var cancel=new Button{Content=UiText.Get("Common.Cancel"),Margin=new Thickness(6),IsCancel=true};bar.Children.Add(select);
        if(allowRemove){var remove=new Button{Content=UiText.Get("Items.RemoveEquipmentItemAction"),Margin=new Thickness(6),ToolTip=UiText.Get("Items.RemoveEquipmentItemTooltip")};remove.Click+=(_,_)=>{SelectedItemId=0;DialogResult=true;};bar.Children.Add(remove);}
        bar.Children.Add(cancel);root.Children.Add(bar);
        var picker=new ItemsView(new ItemService(database),icons,listColumns:["Icon","Id","Name"],detailsVisible:false,selectionOnly:true);root.Children.Add(picker);Content=root;
        picker.SelectedItemChanged+=id=>select.IsEnabled=id.HasValue;
        void Choose(long id){SelectedItemId=id;DialogResult=true;}
        select.Click+=(_,_)=>{if(picker.SelectedItemId is {} id)Choose(id);};picker.ItemActivated+=Choose;
    }
    public static long? Pick(Window? owner,GameDatabase database,IconLoader icons,bool allowRemove = false)
    {var picker=new ItemPickerWindow(database,icons,allowRemove);if(owner!=null)picker.Owner=owner;return picker.ShowDialog()==true?picker.SelectedItemId:null;}
}
