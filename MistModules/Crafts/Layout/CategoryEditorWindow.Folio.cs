// Author: AAmistAI
using MistCore.Localisation;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using MistModules.Contracts;
using MistModules.Crafts.Services;

namespace MistModules.Crafts.Layout;

public sealed partial class CategoryEditorWindow
{
    internal sealed record FolioDraft(List<RecipeCategoryNode> Original,List<RecipeCategoryNode> Nodes,int? Level,long? Selected,string[] Queries,string CraftQuery);
    internal string CaptureFolio()=>JsonSerializer.Serialize(new FolioDraft(_folioOriginal,_catalog.Nodes,_selected?.Level,_selected?.Id,_categories.Select(p=>p.Query.Text).ToArray(),_crafts.Query.Text));
    internal void RestoreFolio(string state)
    {
        var draft=JsonSerializer.Deserialize<FolioDraft>(state);if(draft is null)return;
        _folioOriginal=draft.Original;_catalog.Nodes.Clear();_catalog.Nodes.AddRange(draft.Nodes);
        _temporary=Math.Min(-1,_catalog.Nodes.Select(n=>n.Id).DefaultIfEmpty(0).Min()-1);
        _selected=_catalog.Nodes.FirstOrDefault(n=>n.Level==draft.Level&&n.Id==draft.Selected);
        for(int i=0;i<4;i++)_categories[i].Query.Text=draft.Queries[i];_crafts.Query.Text=draft.CraftQuery;RefreshRows();
    }
    internal bool CanLeaveFolio() => !Dirty || MessageBox.Show(UiText.Get("Crafts.DiscardFolioChangesPrompt"), UiText.Get("Crafts.FolioWindowHeading"), MessageBoxButton.OKCancel)==MessageBoxResult.OK;
    private void RenameCategory()
    {
        if(_selected is not { } node)throw new InvalidOperationException(UiText.Get("Crafts.SelectRecipeCategoryFirst"));
        var name=_names[node.Level].Text.Trim();
        if(name.Length==0)throw new ArgumentException(UiText.Get("Crafts.EnterReplacementRecipeCategoryName"));
        ReplaceNode(node,node with { Name=name });_names[node.Level].Clear();RefreshRows();
    }
    private void ReplaceNode(RecipeCategoryNode old,RecipeCategoryNode replacement)
    {
        _catalog.Nodes[_catalog.Nodes.IndexOf(old)]=replacement;
        if(_selected?.Level==old.Level&&_selected.Id==old.Id)_selected=replacement;
    }
    private void RemoveCategory()
    {
        if(_selected is not { } node)throw new InvalidOperationException(UiText.Get("Crafts.SelectRecipeCategoryFirst"));
        if(_catalog.Nodes.Any(n=>n.Level==node.Level+1&&n.ParentId==node.Id)||_catalog.Crafts.Any(c=>c.Path.At(node.Level)==node.Id))
            throw new InvalidOperationException(UiText.Get("Crafts.OnlyEmptyLeafRecipeCategoriesCanBeRemoved"));
        _catalog.Nodes.Remove(node);_selected=null;RefreshRows();
    }
    private void MoveCategory(int direction)
    {
        if(_selected is not { } node)throw new InvalidOperationException(UiText.Get("Crafts.SelectRecipeCategoryFirst"));
        var siblings=_catalog.Nodes.Where(n=>n.Level==node.Level&&n.ParentId==node.ParentId).OrderBy(n=>n.Order).ThenBy(n=>n.Id).ToList();
        int index=siblings.IndexOf(node),target=index+direction;if(target<0||target>=siblings.Count)return;
        siblings.RemoveAt(index);siblings.Insert(target,node);
        for(int i=0;i<siblings.Count;i++)ReplaceNode(siblings[i],siblings[i] with { Order=i+1 });
        RefreshRows();
    }
}

public sealed class FolioView : UserControl, IDataWindowSessionContent
{
    private readonly CategoryEditorWindow _editor;
    public FolioView(CraftService service,Func<string?,BitmapSource?> icons)
    {
        _editor=new(service,icons,null,0,new(),_=>{},folio:true);
        var content=_editor.Content;_editor.Content=null;Content=content;
    }
    public bool IsBusy=>false;
    public bool CanClose()=>_editor.CanLeaveFolio();
    public string CaptureState()=>_editor.CaptureFolio();
    public void RestoreState(string state) { if(state!="{}")_editor.RestoreFolio(state); }
}
