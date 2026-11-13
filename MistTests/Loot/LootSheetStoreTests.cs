// Author: AAmistAI
using MistModules.Loot.Services;

namespace MistTests.Loot;

public sealed class LootSheetStoreTests
{
    [Fact]
    public void SheetsPersistAndRemovingOneMembershipDoesNotRemoveOthers()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".sqlite3");
        try
        {
            var store = new LootSheetStore(path);
            var gathering = store.Create(" Gathering "); var mobs = store.Create("Mob drops");
            store.Add(gathering, 13848); store.Add(gathering, 13848); store.Add(mobs, 13848);
            store.Add(gathering, 13849);
            store = new LootSheetStore(path);
            Assert.Equal("Gathering", store.List().Single(s => s.Id == gathering).Name);
            Assert.Equal(new long[] { 13848, 13849 }, store.Packs(gathering));
            store.Remove(gathering, 13848);
            Assert.Equal(new long[] { 13849 }, store.Packs(gathering));
            Assert.Equal(new long[] { 13848 }, store.Packs(mobs));
            store.Rename(mobs, "RNG boxes"); store.Delete(gathering);
            Assert.Equal("RNG boxes", Assert.Single(store.List()).Name);
            Assert.Empty(store.Packs(gathering));
            Assert.Equal(new long[] { 13848 }, store.Packs(mobs));
            Assert.Throws<ArgumentException>(() => store.Create(" "));
            Assert.Throws<ArgumentException>(() => store.Add(mobs, -1));
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(path); }
    }
}
