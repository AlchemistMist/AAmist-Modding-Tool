// Author: AAmistAI
using System.IO;
using System.ComponentModel;
using System.Windows.Data;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using MistCore.Blender;
using MistCore.Data.Imaging;
using MistCore.Review;
using MistUi.Blender;
using MistUi.MapViewport;
namespace MistApp.Equipment;

public sealed partial class TextureReviewWindow
{
 private void SaveComment()
 {
  if(!dirty||current==null)return;if(string.IsNullOrWhiteSpace(comment.Text)){dirty=false;return;}
  var old=reviews.Read(Subject(current).Id);reviews.Save(Subject(current),comment.Text.Trim(),old.Flags);dirty=false;commentLoading=true;comment.Clear();commentLoading=false;RefreshIssues();
 }

 private ReviewSubject Subject(TextureRow row)=>row.Review;
 private void Guard(Action action){try{action();}catch(Exception ex){status.Text=ex.Message;}}

 private void IssueShortcut(object sender,KeyEventArgs e)
 {
  if(Keyboard.Modifiers!=ModifierKeys.None||!list.IsKeyboardFocusWithin||edit.IsChecked!=true||current==null||!Equals(list.SelectedItem,current))return;
  var number=e.Key>=Key.D1&&e.Key<=Key.D9?(int)e.Key-(int)Key.D0:e.Key>=Key.NumPad1&&e.Key<=Key.NumPad9?(int)e.Key-(int)Key.NumPad0:0;
  if(number==0)return;
  var issue=reviews.Issues().FirstOrDefault(i=>i.Number==number);if(issue==null)return;
  e.Handled=true;if(!e.IsRepeat)ToggleIssue(issue.Id);
 }
 private void ToggleIssue(string issueId)=>Guard(()=>
 {
  if(current==null||edit.IsChecked!=true)return;
  var existing=reviews.Read(Subject(current).Id);if(!existing.Flags.Add(issueId))existing.Flags.Remove(issueId);
  reviews.Save(Subject(current),existing.Comment,existing.Flags);RefreshIssues();
 });
 private void RefreshIssues()
 {
  comment.IsEnabled=current!=null;save.IsEnabled=current!=null&&edit.IsChecked==true;comment.IsReadOnly=edit.IsChecked!=true;addIssue.IsEnabled=edit.IsChecked==true;issueButtons.Children.Clear();counts.Children.Clear();
  var flagged=reviews.FlaggedSubjects();var pending=reviews.PendingSubjects();foreach(var row in rows){row.HasIssue=flagged.Contains(Subject(row).Id);row.Pending=pending.Contains(Subject(row).Id);}
  RefreshHistory();
  var flags=current==null?[]:reviews.Read(Subject(current).Id).Flags;
  foreach(var issue in reviews.Issues()){
   var brush=TryFindResource("Theme.ReviewIssue"+issue.Color) as Brush;var button=new Button{Content=$"{issue.Number}"+(flags.Contains(issue.Id)?" ?":""),Background=brush,Foreground=TryFindResource("Theme.Background") as Brush,ToolTip=issue.Comment+(issue.Number<=9?$"\nShortcut: {issue.Number} (texture list)":""),Focusable=false,IsTabStop=false,Margin=new Thickness(2),MinWidth=30,IsEnabled=current!=null&&edit.IsChecked==true};button.Click+=(_,_)=>ToggleIssue(issue.Id);issueButtons.Children.Add(button);
   counts.Children.Add(new Border{Background=brush,Padding=new Thickness(6,2,6,2),Margin=new Thickness(2),ToolTip=$"Issue {issue.Number}: {issue.Comment}",Child=new TextBlock{Text=issue.Count.ToString(),Foreground=TryFindResource("Theme.Background") as Brush}});
  }
 }

 private async Task RefreshGallery()
 {
  if(closed||scanningGallery||rows.Count==0)return;scanningGallery=true;var loadId=BeginLoad("Checking agent review gallery...");
  try{
   var paths=rows.Select(r=>r.Path).ToArray();var scanned=await Task.Run(()=>TextureReviewGallery.Scan(GalleryRoot,paths));if(closed)return;
   var changed=false;if(current!=null){scanned.TryGetValue(TextureKey(current.Path),out var next);gallery.TryGetValue(TextureKey(current.Path),out var prior);changed=next?.Revision!=prior?.Revision;}
   gallery=scanned;
   foreach(var group in rows.GroupBy(r=>Subject(r).Id)){
    var row=group.First();if(gallery.TryGetValue(TextureKey(row.Path),out var candidate))reviews.DiscoverUpdate(Subject(row),candidate.Revision,candidate.ModifiedUtc);

   }
   var pendingIds=reviews.PendingSubjects();foreach(var row in rows)row.Pending=pendingIds.Contains(Subject(row).Id);
   RefreshIssues();if(changed&&current!=null&&!showingSet)await Select(current);
  }catch(Exception ex){if(!closed)status.Text="Agent gallery: "+ex.Message;}
  finally{scanningGallery=false;EndLoad(loadId);}
 }
 private void RefreshHistory()
 {
  history.Children.Clear();approve.IsEnabled=requestChanges.IsEnabled=modelView.IsEnabled=angleView.IsEnabled=false;reviewState.Text="";if(current==null)return;
  var workflow=reviews.Workflow(Subject(current).Id);reviewState.Text=workflow.State switch{"pending_review"=>"Agent update ready for review","approved_archive_requested"=>"Approved - agent archive requested","changes_requested"=>"Changes requested",_=>"No agent update waiting"};
  requestChanges.IsEnabled=edit.IsChecked==true&&workflow.State=="pending_review"&&gallery.ContainsKey(TextureKey(current.Path));approve.IsEnabled=requestChanges.IsEnabled&&displayedRevision==workflow.Revision;
  if(gallery.TryGetValue(TextureKey(current.Path),out var staged)){modelView.IsEnabled=staged.Model!=null;angleView.IsEnabled=staged.ModelAngle!=null;}
  foreach(var message in workflow.History){var body=new StackPanel();body.Children.Add(new TextBlock{Text=$"{message.Utc.ToLocalTime():g} | {message.Kind}",Opacity=.7});body.Children.Add(new TextBlock{Text=message.Text,TextWrapping=TextWrapping.Wrap});history.Children.Add(new Border{Child=body,Padding=new Thickness(5),Margin=new Thickness(0,2,0,2),Background=TryFindResource("Theme.PanelBackground") as Brush});}
 }
 private void Decide(bool approved)
 {
  if(current==null)return;
  if(!gallery.TryGetValue(TextureKey(current.Path),out var candidate)||TextureReviewGallery.Revision(candidate)!=candidate.Revision)throw new IOException("The agent files changed. Refresh and inspect the new update before deciding.");
  if(approved&&displayedRevision!=candidate.Revision)throw new InvalidOperationException("View the current update before approving it.");
  editor.Save();
  // A decision and its comment are retained as separate history events.
  SaveComment();reviews.SetReviewDecision(Subject(current),approved);
  foreach(var row in rows.Where(r=>Subject(r).Id==Subject(current).Id))row.Pending=false;RefreshIssues();
 }
 private async Task ShowModel(bool angle)
 {
  if(current==null||!gallery.TryGetValue(TextureKey(current.Path),out var staged))return;var path=angle?staged.ModelAngle:staged.Model;if(path==null)return;
  var ticket=generation;var loadId=BeginLoad("Reading model evidence...");
  try{var bitmap=await ReadPreview(path);if(closed||ticket!=generation)return;displayedRevision=staged.Revision;RefreshHistory();var preview=new Window{Owner=this,Title=angle?"Agent evidence - 45 degree views":"Agent evidence - front, side and back",Width=1000,Height=800,Content=new ScrollViewer{Content=new Image{Source=bitmap,Stretch=Stretch.Uniform}}};preview.Show();}
  catch(Exception ex){status.Text="Model evidence: "+ex.Message;}finally{EndLoad(loadId);}
 }
 private void NewIssue()
 {
  var box=new TextBox{AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=90};var submit=new Button{Content="Create numbered issue"};var panel=new StackPanel{Margin=new Thickness(12)};panel.Children.Add(new TextBlock{Text="One description, reusable across many texture maps."});panel.Children.Add(box);panel.Children.Add(submit);var dialog=new Window{Owner=this,Title="New texture issue",Width=430,Height=220,Content=panel,Topmost=false};submit.Click+=(_,_)=>{try{reviews.AddIssue(box.Text);dialog.Close();RefreshIssues();}catch(Exception ex){status.Text=ex.Message;}};dialog.ShowDialog();
 }
}
