// Author: AAmistAI
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MistCore.Db.Game;
using MistModules.Trade.Layout;
using MistModules.Trade.Services;

namespace MistTests.Trade;

internal static class TradeUiChecks
{
    internal static void Run(string folder)
    {
        var path = Path.Combine(folder,"trade-ui.sqlite3"); TradeServiceTests.CreateDatabase(path);
        using var db = new GameDatabase(path); db.Open();
        var service = new TradeService(db); var cargo = new CargoRulesService(db);
        (string Module,long Id)? navigation=null;
        TradeView View(TradeMode mode) => new(service,cargo,mode,_ => BitmapSource.Create(1,1,96,96,PixelFormats.Bgra32,null,new byte[4],4),
            (module,id) => navigation=(module,id));
        Window Host(TradeView view) => new() { Width=1500,Height=900,Content=view,
            Style=(System.Windows.Style)Application.Current.FindResource(typeof(Window)),Title="Trade verification" };
        foreach (var mode in Enum.GetValues<TradeMode>())
        {
            var view = View(mode); var window = Host(view); window.Show();
            try
            {
                var results = Get<ListBox>(view,"Results");
                Pump(() => !view.IsBusy && results.Items.Count>0);
                results.SelectedIndex=0;
                Pump(() => !view.IsBusy && Get<TextBlock>(view,"Summary").Text.Length>0);
                Assert.Equal("",Get<TextBlock>(view,"Status").Text);
                if (mode==TradeMode.TurnIns)
                {
                    Assert.Equal(3,Get<ListBox>(view,"Supply").Items.Count);
                    Assert.All(Get<ListBox>(view,"Supply").Items.Cast<TradeView.DisplayRow>(),r => Assert.NotNull(r.Icon));
                }
                else Assert.NotNull(Get<Image>(view,"SelectedIcon").Source);
                if(mode==TradeMode.Packs)
                {
                    Get<ListBox>(view,"Recipes").SelectedIndex=0;
                    Get<Button>(view,"OpenRecipe").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal(("crafts",200L),navigation);
                }
                if (mode==TradeMode.Prices)
                {
                    Assert.Contains("Total:",Get<TextBlock>(view,"Payout").Text);
                    Get<TextBox>(view,"Demand").Text="invalid";
                    Assert.Contains("whole number",Get<TextBlock>(view,"Payout").Text);
                    Get<TextBox>(view,"Demand").Text="130";
                }
                if (mode!=TradeMode.Cargo) continue;
                Assert.Contains("1g 43s",Get<TextBlock>(view,"CargoPrice").Text);
                var drafts = (System.Collections.IEnumerable)Get<DataGrid>(view,"Materials").ItemsSource;
                var rows = drafts.Cast<TradeView.MaterialDraft>().ToArray();
                rows[0].Available="10"; rows[1].Available="13";
                Assert.Contains("20 cargo",Get<TextBlock>(view,"Production").Text);
                Get<TextBox>(view,"CargoRatio").Text="1100";
                Get<TextBox>(view,"Demand").Text="111";
                var state = view.CaptureState();
                var restored = View(mode); restored.RestoreState(state); var restoredWindow=Host(restored); restoredWindow.Show();
                try
                {
                    Pump(() => !restored.IsBusy && Get<TextBox>(restored,"Demand").Text=="111");
                    Assert.Equal("1100",Get<TextBox>(restored,"CargoRatio").Text);
                    Assert.Contains("20 cargo",Get<TextBlock>(restored,"Production").Text);
                    Get<Button>(restored,"SaveRules").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Pump(() => !restored.IsBusy && Get<TextBlock>(restored,"Status").Text.StartsWith("Cargo rules saved"));
                    Assert.Equal(1100,cargo.Load(12).Ratio);
                    Assert.Equal("111",Get<TextBox>(restored,"Demand").Text);
                }
                finally { restoredWindow.Close(); }
            }
            finally { window.Close(); }
        }
    }
    private static T Get<T>(TradeView view,string name) where T:class => (T)view.FindName(name);
    private static void Pump(Func<bool> done)
    {
        var until=DateTime.UtcNow.AddSeconds(15);
        while(!done())
        {
            if(DateTime.UtcNow>until) throw new TimeoutException("Trade UI did not finish.");
            var frame=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(() => frame.Continue=false));
            Dispatcher.PushFrame(frame); Thread.Sleep(10);
        }
    }
}
