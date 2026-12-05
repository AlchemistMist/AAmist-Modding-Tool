// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Data;
using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using MistModules.Contracts;

namespace MistModules.Items.Services;

public sealed class AhBotService(string directory) : IAhBotPrices
{
    public const string Header = "ItemTemplateId,Name,GradeId,Enabled,PriceFloorGold,PriceCeilingGold,PriceLevelCount,UnitsPerBucket,InitialPriceStep,UnitsPerStack,NumberOfStacks,NextBucketListingThresholdPercent,InitialGeneratedUnits,MaxGeneratedUnits,MaxDailyBuyUnits,DurationSelector,BuyEnabled,SellEnabled,SourceComment";
    public string DirectoryPath => Path.GetFullPath(directory);
    public string[] Files() { Directory.CreateDirectory(directory); return Directory.GetFiles(directory, "*.csv").Select(Path.GetFileName).Cast<string>().Order().ToArray(); }
    private string Resolve(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(UiText.Get("Items.AhBotCsvFilenameError"));
        return Path.Combine(directory, name);
    }
    public DataTable Load(string name)
    {
        using var parser = new TextFieldParser(Resolve(name), Encoding.UTF8);
        parser.SetDelimiters(","); parser.HasFieldsEnclosedInQuotes = true; parser.TrimWhiteSpace = false;
        var headers = parser.ReadFields() ?? throw new InvalidDataException(UiText.Get("Items.AhBotCsvHeaderMissingError"));
        if (!headers.SequenceEqual(Header.Split(','))) throw new InvalidDataException(UiText.Get("Items.AhBotCsvHeadersMismatchError"));
        var table = new DataTable();
        foreach (var header in headers) table.Columns.Add(header);
        while (!parser.EndOfData)
        {
            var values = parser.ReadFields()!;
            if (values.Length != headers.Length) throw new InvalidDataException(UiText.Format("Items.AhBotCsvColumnCountError", parser.LineNumber));
            table.Rows.Add(values);
        }
        table.AcceptChanges(); return table;
    }
    public static string[] Defaults(long id = 0, string name = "") => [id.ToString(CultureInfo.InvariantCulture), name, "0", "true", "0.01", "0.1", "11", "500", "5", "50", "2", "20", "unlimited", "unlimited", "unlimited", "3", "true", "true", ""];
    public void Create(string name)
    {
        Directory.CreateDirectory(directory);
        using var stream = new FileStream(Resolve(name), FileMode.CreateNew);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false)); writer.WriteLine(Header);
    }
    public void Save(string name, DataTable table, string original)
    {
        Validate(table);
        var path = Resolve(name);
        if (File.ReadAllText(path) != original) throw new IOException(UiText.Get("Items.AhBotCsvChangedOnDiskError"));
        static string Quote(string value) => value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
        var text = Header + "\r\n" + string.Concat(table.Rows.Cast<DataRow>().Where(r => r.RowState != DataRowState.Deleted)
            .Select(r => string.Join(",", r.ItemArray.Select(v => Quote(Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""))) + "\r\n"));
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temporary, text, new UTF8Encoding(false)); File.Move(temporary, path, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public static void Validate(DataTable table)
    {
        var keys = new HashSet<(long, long)>();
        foreach (DataRow row in table.Rows)
        {
            if (row.RowState == DataRowState.Deleted) continue;
            string S(string key) => row[key].ToString()!;
            long Integer(string key, long min, long max = long.MaxValue)
            {
                if (!long.TryParse(S(key), out var n) || n < min || n > max) throw new InvalidDataException(UiText.Format("Items.AhBotCsvInvalidIntegerError", table.Rows.IndexOf(row) + 1, key));
                return n;
            }
            var id = Integer("ItemTemplateId", 1); var grade = Integer("GradeId", 0, 12);
            if (!keys.Add((id, grade))) throw new InvalidDataException(UiText.Format("Items.AhBotCsvDuplicateItemGradeError", id, grade));
            foreach (var key in new[] { "Enabled", "BuyEnabled", "SellEnabled" }) if (!bool.TryParse(S(key), out _)) throw new InvalidDataException(UiText.Format("Items.AhBotCsvInvalidBooleanError", id, key));
            decimal Price(string key) => decimal.TryParse(S(key), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var p) && p >= 0 ? p : throw new InvalidDataException(UiText.Format("Items.AhBotCsvInvalidPriceError", id, key));
            if (Price("PriceFloorGold") > Price("PriceCeilingGold")) throw new InvalidDataException(UiText.Format("Items.AhBotCsvInvertedPriceRangeError", id));
            var levels = Integer("PriceLevelCount", 1);
            Integer("InitialPriceStep", 0, levels - 1);
            foreach (var key in new[] { "UnitsPerBucket", "UnitsPerStack", "NumberOfStacks" }) Integer(key, 1);
            Integer("NextBucketListingThresholdPercent", 0, 100); Integer("DurationSelector", 0, 3);
            foreach (var key in new[] { "InitialGeneratedUnits", "MaxGeneratedUnits", "MaxDailyBuyUnits" }) if (!S(key).Equals("unlimited", StringComparison.OrdinalIgnoreCase)) Integer(key, 0);
        }
    }
    public IReadOnlyList<AhBotPrice> GetPrices(long itemId, int gradeId = 0)
    {
        var result = new List<AhBotPrice>();
        foreach (var file in Files())
        {
            var table = Load(file); Validate(table);
            foreach (DataRow row in table.Rows)
                if (long.Parse((string)row["ItemTemplateId"]) == itemId && int.Parse((string)row["GradeId"]) == gradeId && bool.Parse((string)row["Enabled"]))
                    result.Add(new(file, itemId, gradeId, decimal.Parse((string)row["PriceFloorGold"], CultureInfo.InvariantCulture), decimal.Parse((string)row["PriceCeilingGold"], CultureInfo.InvariantCulture)));
        }
        return result;
    }
}
