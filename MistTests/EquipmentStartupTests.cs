// Author: AAmistAI
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MistApp.Equipment;
using MistApp.Shell;
using MistModules.Contracts;
namespace MistTests;
public sealed class EquipmentStartupTests
{
    [Fact]
    public void LoadingManageDoesNotSelectOrStartBlender()
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            Window? window=null;
            try
            {
                var workspace=new EquipmentWorkspace(null!,null!);
                var host=new ModuleModeHost(new EquipmentModule().DataWindow,new DataWindowContentRegistration(new()
                {
                    ["Manage"]=new DataWindowModeFactory{ViewFactory=()=>workspace},
                    [EquipmentModule.ArmourMode]=new DataWindowModeFactory{ViewFactory=()=>new ArmourAssetManagerMode()},
                    [EquipmentModule.WeaponMode]=new DataWindowModeFactory{ViewFactory=()=>new WeaponAssetManagerMode()}
                }));
                window=new Window{Content=host,Width=900,Height=300,ShowInTaskbar=false};window.Show();
                workspace.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                var root = Assert.IsType<DockPanel>(host.Content);
                var armourButton = Assert.Single(root.Children.OfType<WrapPanel>()
                    .SelectMany(panel => panel.Children.OfType<Button>()),
                    button => Equals(button.Content, EquipmentModule.ArmourMode));
                armourButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                workspace.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                Assert.IsType<ArmourAssetManagerMode>(host.ActiveContent);
                var weaponButton = Assert.Single(root.Children.OfType<WrapPanel>()
                    .SelectMany(panel => panel.Children.OfType<Button>()),
                    button => Equals(button.Content, EquipmentModule.WeaponMode));
                weaponButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                workspace.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                var launcher = Assert.IsType<WeaponAssetManagerMode>(host.ActiveContent);
                Assert.Contains(Assert.IsType<StackPanel>(launcher.Content).Children.OfType<Button>(),
                    button => Equals(button.Content, "Open Weapon Asset Manager"));
                Assert.Same(workspace,host.GetCreatedModeContent("Manage"));
                foreach(var name in new[]{"blenderStartup","blenderSessions","blenderExecutable","store"})
                    Assert.Null(typeof(EquipmentWorkspace).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(workspace));
                Assert.True(workspace.CanClose());
            }
            catch(Exception error){failure=error;}
            finally{window?.Close();Dispatcher.CurrentDispatcher.InvokeShutdown();}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(15)));if(failure!=null)throw failure;
    }
}
