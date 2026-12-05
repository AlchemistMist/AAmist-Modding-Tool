// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MistModules.Items.Services;

namespace MistApp.Equipment;

internal sealed record WeaponAsset(string Path, bool OnDisk, ItemModelLink[] Links)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => Path[..Path.LastIndexOf('/')];
    public string Kind => Path[(Path.StartsWith(WeaponAssetCatalogue.HoldablesPrefix, StringComparison.OrdinalIgnoreCase)
        ? WeaponAssetCatalogue.HoldablesPrefix.Length : WeaponAssetCatalogue.Prefix.Length)..].Split('/').SkipWhile(s =>
        s.Equals("weapon", StringComparison.OrdinalIgnoreCase)).FirstOrDefault(s => !s.Contains('.')) ?? "Other";
    public string Label => OnDisk ? Name : Name + UiText.Get("Equipment.AssetBrowser.MissingAssetNameSuffix");
    public bool IsShield => WeaponAssetCatalogue.Names.Equals(Kind, "shield");
    public string Summary => Links.FirstOrDefault(l => l.Name is not null)?.Name ??
        (Links.Length == 0 ? UiText.Get("Equipment.WeaponBrowser.NoExactCompactLinkLabel") : UiText.Get("Equipment.WeaponBrowser.NoLinkedWeaponItemLabel"));
    public string Key { get; } = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.ToUpperInvariant())));
    public bool Matches(string term) => Path.Contains(term, StringComparison.OrdinalIgnoreCase) || Links.Any(l =>
        l.AssetId.ToString(CultureInfo.InvariantCulture) == term || l.ItemId?.ToString(CultureInfo.InvariantCulture) == term ||
        l.Name?.Contains(term, StringComparison.OrdinalIgnoreCase) == true ||
        l.Holdable?.Contains(term, StringComparison.OrdinalIgnoreCase) == true ||
        l.Slot?.Equals(term, StringComparison.OrdinalIgnoreCase) == true);

}

internal static class WeaponAssetCatalogue
{
    public const string Prefix = "objects/item/";
    public const string HoldablesPrefix = "objects/holdables/";
    internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private static readonly StringComparer DisplayOrder = StringComparer.Create(CultureInfo.CurrentCulture,
        CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
    private static bool IsModel(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() is ".cdf" or ".cgf" or ".chr" or ".cga";

    public static WeaponAsset[] Scan(string gameRoot, ItemModelLink[] links)
    {
        var linked = links.Select(l => l with { Path = l.Path.Replace('\\', '/') })
            .Where(l => (l.Path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ||
                l.Path.StartsWith(HoldablesPrefix, StringComparison.OrdinalIgnoreCase)) &&
                IsModel(l.Path) && l.Path.Split('/').All(s => s.Length > 0 && s is not (".." or ".") && !s.Contains(':')))
            .ToLookup(l => l.Path, Names);
        var roots = new[] { Prefix, HoldablesPrefix }.Select(p => System.IO.Path.Combine(gameRoot, p))
            .Where(Directory.Exists).ToArray();
        if (roots.Length == 0) roots = [System.IO.Path.Combine(gameRoot, Prefix)];
        var files = roots.SelectMany(root => Directory.EnumerateFiles(root, "*", new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint
        })).Select(p => System.IO.Path.GetRelativePath(gameRoot, p).Replace('\\', '/')).Where(IsModel).ToHashSet(Names);
        return files.Where(p => linked.Contains(p) || !Regex.IsMatch(System.IO.Path.GetFileNameWithoutExtension(p),
                @"_lod\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            .Select(p => new WeaponAsset(p, true, linked[p].ToArray()))
            .Concat(linked.Where(l => !files.Contains(l.Key)).Select(l => new WeaponAsset(l.Key, false, l.ToArray())))
            .OrderBy(a => a.Path, DisplayOrder).ToArray();
    }

    public static object RenderCatalogue(IEnumerable<WeaponAsset> assets, WeaponThumbnailPoses poses) => new
    {
        families = new[] { new { entries = assets.Where(a => a.OnDisk).Select(a => new
        {
            id = "weapon-preview",
            cells = new Dictionary<string, object> { ["weapon"] = new
            {
                jobKey = a.Key, parts = new[] { new { part = "weapon", cdf = a.Path } },
                weaponPose = poses.For(a)
            } }
        }).ToArray() } }
    };

    internal static string[] Affixes(string filename) =>
        Regex.Matches(System.IO.Path.GetFileNameWithoutExtension(filename), "[a-zA-Z0-9]+")
            .Select(m => m.Value.ToLowerInvariant()).Where(s => s.Length > 1 && s.Any(char.IsLetter))
            .Distinct(Names).ToArray();
}

internal sealed class WeaponThumbnailPoses
{
    public static WeaponThumbnailPoses Defaults => new(new());
    // The USDA collections leave non-shields unrotated. Their blade or profile
    // normally lies in the YZ plane, so view along +X instead of the armour camera's +Y.
    private static readonly HashSet<string> SideViewKinds = new(WeaponAssetCatalogue.Names)
    {
        "axe", "axe_1h", "axe_2h", "blade_1h", "blade_2h", "bow", "club", "dagger",
        "dao_1h", "dao_2h", "drum", "fishingrod", "flute", "greataxe", "greatclub",
        "greatsword", "gun_2h", "ins_p", "ins_s", "ins_w", "instrument_stringed",
        "katana", "longspear", "lute", "mace_1h", "mace_2h", "nodachi", "scepter",
        "shortspear", "shotgun", "spear_1h", "spear_2h", "staff", "staff_1h",
        "staff_2h", "sword", "sword_1h", "sword_2h", "wand"
    };
    private readonly Dictionary<string, double[]> overrides;
    private WeaponThumbnailPoses(Dictionary<string, double[]> values) =>
        overrides = new(values, WeaponAssetCatalogue.Names);

    public static WeaponThumbnailPoses Load(string path) => new(File.Exists(path)
        ? JsonSerializer.Deserialize<Dictionary<string, double[]>>(File.ReadAllText(path)) ?? new()
        : new());

    // Orbit offset (yaw, pitch) and roll in degrees. These are view settings, not attachment transforms.
    public double[] For(WeaponAsset asset) => For(asset.Kind, asset.Name);

    public static double[]? LiveFor(WeaponAsset asset) => asset.IsShield
        ? ShieldPose(asset.Name) : SideViewKinds.Contains(asset.Kind) ? [90, 0, 0] : null;

    private static double[] ShieldPose(string? name) =>
        name?.ToLowerInvariant() is "shield_kraken_up2.cgf" or "shield_dragon_up2.cgf"
            ? [0, 90, 0] : [0, 0, 0];

    public double[] For(string kind, string? name = null) => overrides.TryGetValue(kind, out var value)
        ? value is { Length: 3 } && value.All(v => double.IsFinite(v) && Math.Abs(v) <= 360)
            ? value : throw new InvalidDataException(UiText.Format("Equipment.WeaponBrowser.InvalidThumbnailAnglesError", kind))
        : kind.ToLowerInvariant() switch
        {
            // The USDA collection rotates shields -90 degrees around X for its layout.
            // Look along native +Y for the same face in this Z-up preview, not at the rotated edge.
            // The Kraken and Dragon up2 models instead lie flat in XY.
            "shield" => ShieldPose(name),
            "bow" or "gun_2h" or "shotgun" => [78, 10, 0],
            "ins_p" or "ins_s" or "ins_w" or "instrument_stringed" or "drum" or "flute" or "lute" => [75, 15, 10],
            _ when SideViewKinds.Contains(kind) => [82, 5, 28],
            _ => [8, 5, 28]
        };

    public void Save(string path, string kind, double[] angles)
    {
        overrides[kind] = angles;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(overrides, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, overwrite: true);
    }
}
