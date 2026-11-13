// Author: AAmistAI
using MistModules.Items.Services;

namespace MistTests.Items;

public sealed class AhBotServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mist-ahbot-" + Guid.NewGuid().ToString("N"));
    private AhBotService Service => new(_root);
    [Fact]
    public void ServerFilesMatchSchemaAndValidation()
    {
        var root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "MistData"))) root = Directory.GetParent(root)!.FullName;
        var service = new AhBotService(Path.Combine(root, "MistData", "ahbot"));
        Assert.Equal(10, service.Files().Length);
        foreach (var file in service.Files()) AhBotService.Validate(service.Load(file));
    }
    [Fact]
    public void RoundTripPreservesQuotesNewlinesAndPrices()
    {
        Service.Create("test.csv");
        var table = Service.Load("test.csv");
        table.Rows.Add(AhBotService.Defaults(8017, "Log, \"special\"\nname"));
        Service.Save("test.csv", table, File.ReadAllText(Path.Combine(_root, "test.csv")));
        Assert.Equal("Log, \"special\"\nname", Service.Load("test.csv").Rows[0]["Name"]);
        Assert.Equal(0.01m, Assert.Single(Service.GetPrices(8017)).FloorGold);
    }
    [Fact]
    public void RejectsConflictInvalidPriceAndPathTraversal()
    {
        Service.Create("test.csv");
        var original = File.ReadAllText(Path.Combine(_root, "test.csv"));
        var table = Service.Load("test.csv"); table.Rows.Add(AhBotService.Defaults(8017));
        table.Rows[0]["PriceFloorGold"] = "20";
        Assert.Throws<InvalidDataException>(() => Service.Save("test.csv", table, original));
        table.Rows[0]["PriceFloorGold"] = "0.01";
        File.AppendAllText(Path.Combine(_root, "test.csv"), "\n");
        Assert.Throws<IOException>(() => Service.Save("test.csv", table, original));
        Assert.Throws<ArgumentException>(() => Service.Create("../outside.csv"));
        Assert.Throws<IOException>(() => Service.Create("test.csv"));
    }
    [Fact]
    public void DisabledPricesAreExcludedAndDuplicatesAcrossFilesStayExplicit()
    {
        foreach (var file in new[] { "a.csv", "b.csv", "disabled.csv" })
        {
            Service.Create(file); var table = Service.Load(file); table.Rows.Add(AhBotService.Defaults(8017));
            if (file == "disabled.csv") table.Rows[0]["Enabled"] = "false";
            Service.Save(file, table, File.ReadAllText(Path.Combine(_root, file)));
        }
        Assert.Equal(2, Service.GetPrices(8017).Count);
        Assert.Empty(Service.GetPrices(8017, 1));
    }
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
