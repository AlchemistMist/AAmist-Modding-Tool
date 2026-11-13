// Author: AAmistAI
using System.Threading;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MistApp.Shell;

namespace MistTests;

public sealed class NpcCardsViewTests
{
    [Fact]
    public void ListsCardsAndRestoresTheSelectedCard()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), "mist-cards-" + Guid.NewGuid());
            try
            {
                var zones = Path.Combine(root, "01 Zones");
                var groups = Path.Combine(root, "02 Groups and roles");
                Directory.CreateDirectory(zones);
                Directory.CreateDirectory(groups);
                foreach (var path in new[] { Path.Combine(zones, "Forest.png"), Path.Combine(groups, "Brotherhood.png") })
                {
                    var pixels = new byte[] { 255, 255, 255, 255 };
                    var bitmap = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 4);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = File.Create(path);
                    encoder.Save(stream);
                }
                var original = new NpcCardsView(root);
                var list = original.Children.OfType<ListBox>().Single();
                Assert.Equal(2, list.Items.Count);
                list.SelectedIndex = 1;
                var state = original.CaptureState();
                var restored = new NpcCardsView(root);
                restored.RestoreState(state);
                var restoredList = restored.Children.OfType<ListBox>().Single();
                Assert.Equal(1, restoredList.SelectedIndex);
                Assert.True(restored.CanClose());
            }
            catch (Exception ex) { failure = ex; }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("NPC card view test failed", failure);
    }
}
