// Author: AAmistAI
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualBasic.FileIO;

namespace MistCore.Data.Assets;

public sealed record AssetRelation(string Cdf, string Chr, string Race, string Gender, string Asset);
public sealed record AssetScanResult(int Files, int Links, int Failed);

/// <summary>Portable CDF-to-mesh index. Normal browsing never scans game files.</summary>
public sealed class AssetRelations
{
    public static AssetRelations Default { get; } = new(Path.Combine(AppContext.BaseDirectory, "Mist_game_data", "asset-relations.csv"));
    public string CsvPath { get; }
    private IReadOnlyList<AssetRelation>? _rows;
    public event Action? Changed;
    public AssetRelations(string csvPath) => CsvPath = csvPath;
    public static string Normalize(string path) => path.Replace('\\', '/').TrimStart('/').ToLowerInvariant();
    public static string AssetName(string path)
    {
        var name = Path.GetFileNameWithoutExtension(Normalize(path));
        return Regex.Replace(name, @"^[^_]+_[mf]_", "", RegexOptions.IgnoreCase);
    }
    public IReadOnlyList<AssetRelation> Rows
    {
        get
        {
            if (_rows is not null) return _rows;
            if (!File.Exists(CsvPath)) return _rows = [];
            using var csv = new TextFieldParser(CsvPath) { HasFieldsEnclosedInQuotes = true };
            csv.SetDelimiters(",");
            var rows = new List<AssetRelation>();
            var header = csv.ReadFields();
            if (header is null || !header.SequenceEqual(new[] { "cdf", "chr", "race", "gender", "asset" }))
                throw new InvalidDataException("Unrecognised asset-relations CSV header. Update asset relations to rebuild it.");
            while (!csv.EndOfData)
            {
                var f = csv.ReadFields();
                if (f is not { Length: 5 }) throw new InvalidDataException("Invalid asset-relations CSV row.");
                rows.Add(new(Normalize(f[0]), Normalize(f[1]), f[2], f[3], f[4]));
            }
            return _rows = rows;
        }
    }
    public IReadOnlyList<AssetRelation> Related(IEnumerable<string> cdfs, string? search = null)
    {
        var paths = cdfs.Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = paths.Select(p => Path.GetFileName(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seeds = Rows.Where(r => paths.Contains(r.Cdf) || names.Contains(Path.GetFileName(r.Cdf))
            || (!string.IsNullOrWhiteSpace(search) && r.Cdf.Contains(Normalize(search.Trim()), StringComparison.OrdinalIgnoreCase)));
        var meshes = seeds.Select(r => r.Chr).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Rows.Where(r => meshes.Contains(r.Chr)).Distinct().OrderBy(r => r.Race).ThenBy(r => r.Asset).ThenBy(r => r.Gender).ToList();
    }
    public AssetScanResult Rebuild(string sourceRoot, IProgress<int>? progress = null)
    {
        if (!Directory.Exists(sourceRoot)) throw new DirectoryNotFoundException(sourceRoot);
        var rows = new HashSet<AssetRelation>();
        int files = 0, failed = 0;
        foreach (var file in Directory.EnumerateFiles(sourceRoot, "*", System.IO.SearchOption.AllDirectories).Where(f => f.EndsWith(".cdf", StringComparison.OrdinalIgnoreCase)))
        {
            files++;
            try
            {
                using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                var doc = XDocument.Load(reader);
                var cdf = GamePath(file, sourceRoot);
                var parts = cdf.Split('/');
                var chars = Array.FindIndex(parts, p => p == "characters");
                var race = chars >= 0 && parts.Length > chars + 1 ? parts[chars + 1] : "other";
                var gender = parts.Contains("female") ? "female" : parts.Contains("male") ? "male" : "other";
                foreach (var model in doc.Descendants().Where(e => e.Name.LocalName == "Model"))
                {
                    var mesh = model.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals("File", StringComparison.OrdinalIgnoreCase))?.Value;
                    if (mesh is not null && mesh.EndsWith(".chr", StringComparison.OrdinalIgnoreCase))
                        rows.Add(new(cdf, Normalize(mesh), race, gender, AssetName(cdf)));
                }
            }
            catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) { failed++; }
            if (files % 500 == 0) progress?.Report(files);
        }
        if (rows.Count == 0) throw new InvalidDataException("No CDF-to-CHR links found. Existing CSV was kept. Choose the extracted characters or game folder.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(CsvPath))!);
        var temp = CsvPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = new StreamWriter(temp, false, new UTF8Encoding(false)))
            {
                writer.WriteLine("cdf,chr,race,gender,asset");
                foreach (var row in rows.OrderBy(r => r.Cdf).ThenBy(r => r.Chr))
                    writer.WriteLine(string.Join(",", new[] { row.Cdf, row.Chr, row.Race, row.Gender, row.Asset }.Select(v => "\"" + v.Replace("\"", "\"\"") + "\"")));
            }
            File.Move(temp, CsvPath, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        _rows = null;
        Changed?.Invoke();
        return new(files, rows.Count, failed);
    }
    private static string GamePath(string file, string root)
    {
        var path = Normalize(Path.GetFullPath(file));
        var offset = path.IndexOf("objects/characters/", StringComparison.Ordinal);
        return offset >= 0 ? path[offset..] : Normalize(Path.GetRelativePath(root, file));
    }
}

