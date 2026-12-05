// Author: AAmistAI
using MistCore.Localisation;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using MistCore.Db.Game;
using Microsoft.Data.Sqlite;

namespace MistApp.Equipment;

internal sealed record WearableReference(string Source, string Kind, string Reference, string? Target, string Slot = "");
internal sealed record WearableTextureMap(string Path, string Slot, string Material);
internal sealed record WearableFinding(string Path, string Status, string Detail, WearableCompactLink? Link = null)
{
    public string Label => EquipmentLabels.DependencyFinding(Status) + "  |  " + Path;
}

internal sealed partial class WearableDependencyIndex
{
    internal const string Wearables = "objects/characters/wearables/";
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> OnDiskKinds = new(Paths)
        { ".cdf", ".chr", ".cgf", ".cga", ".skin", ".mtl", ".dds", ".tif", ".tiff", ".tga", ".bmp", ".png" };
    private static readonly HashSet<string> ModelKinds = new(Paths) { ".chr", ".cgf", ".cga", ".skin" };
    private static readonly HashSet<string> TextKinds = new(Paths)
        { ".xml", ".chrparams", ".cal", ".bonelodxml", ".lyr", ".json", ".lua", ".txt", ".g", ".html" };
    private static readonly HashSet<string> CompiledMaps = new(Paths) { ".tif", ".tiff", ".tga", ".bmp", ".png" };
    private readonly Dictionary<string, string> files = new(Paths);
    private readonly Dictionary<string, List<WearableReference>> outgoing = new(Paths);
    private readonly Dictionary<string, List<WearableReference>> incoming = new(Paths);
    private readonly Dictionary<string, string> trouble = new(Paths);
    private readonly Dictionary<string, string[]> objSources = new(Paths);
    private readonly HashSet<string> roots = new(Paths);
    private readonly HashSet<string> live = new(Paths);
    private readonly HashSet<(string Source, string Model)> overrides = new();
    private readonly Dictionary<string, List<WearableReference>> unresolvedByName = new(Paths);
    private readonly string root;
    private readonly bool focusedScan;
    private int skippedText;
    private bool compactAvailable;
    private WearableDependencyIndex(string gameRoot, bool focusedScan = false)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameRoot));
        this.focusedScan = focusedScan;
    }

    // Load only what this piece uses so the thumbnail/texture panel does not
    // wait for the whole game dependency index.
    public static WearableTextureMap[] TextureMaps(string gameRoot, string cdf)
    {
        var index = new WearableDependencyIndex(gameRoot, focusedScan: true);
        var pending = new Queue<string>();
        var seen = new HashSet<string>(Paths);
        pending.Enqueue(cdf);
        while (pending.TryDequeue(out var path))
        {
            if (!seen.Add(path)) continue;
            var ext = Path.GetExtension(path).ToLowerInvariant();
            try
            {
                if (ext == ".cdf") index.ReadCdf(path);
                else if (ext == ".mtl") index.ReadMtl(path);
                else if (ModelKinds.Contains(ext)) index.ReadModel(path);
            }
            catch (Exception ex) when (path != cdf && (ex is IOException or InvalidDataException or XmlException or ArgumentException))
            { /* An unsupported dependency must not hide the other maps. */ }
            if (index.outgoing.TryGetValue(path, out var links))
                foreach (var link in links)
                    if (link.Target != null && link.Kind != "Texture map") pending.Enqueue(link.Target);
        }
        return index.Trace(cdf).Where(edge => edge.Kind == "Texture map" && edge.Target != null)
            .Select(edge => new WearableTextureMap(edge.Target!, edge.Slot, edge.Source)).Distinct()
            .OrderByDescending(map => map.Slot.EndsWith("Diffuse", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(map => IsWearable(map.Path))
            .ThenBy(map => map.Path, Paths).ToArray();
    }
    public string Coverage => UiText.Format("Equipment.DependencyFinding.ScanCoverageCount", trouble.Count, skippedText,
        UiText.Get(compactAvailable ? "Equipment.DependencyFinding.CompactPathsIncluded" : "Equipment.DependencyFinding.CompactPathsUnavailable"));

    public static WearableDependencyIndex Build(string gameRoot, GameDatabase? compact, CancellationToken cancel)
    {
        var index = new WearableDependencyIndex(gameRoot);
        index.Scan(compact, cancel);
        return index;
    }

    private void Scan(GameDatabase? compact, CancellationToken cancel)
    {
        var text = new List<string>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var full in Directory.EnumerateFiles(root, "*", options))
        {
            cancel.ThrowIfCancellationRequested();
            var relative = Relative(full);
            if (relative.StartsWith('.')) continue; // Apply backups and staging are not live consumers.
            var ext = Path.GetExtension(relative);
            if (OnDiskKinds.Contains(ext)) files.TryAdd(relative, relative);
            if (TextKinds.Contains(ext)) text.Add(relative);
        }
        foreach (var path in files.Values)
        {
            cancel.ThrowIfCancellationRequested();
            var ext = Path.GetExtension(path).ToLowerInvariant();
            try
            {
                if (ext == ".cdf") ReadCdf(path);
                else if (ext == ".mtl") ReadMtl(path);
                else if (ModelKinds.Contains(ext)) ReadModel(path);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or XmlException or ArgumentException or NotSupportedException)
            { trouble[path] = ex.Message; }
        }
        foreach (var path in text)
        {
            cancel.ThrowIfCancellationRequested();
            try { ReadLooseText(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { skippedText++; }
        }
        if (compact?.IsOpen == true)
        {
            try
            {
                using var db = compact.OpenConnection();
                using var command = db.CreateCommand();
                command.CommandText = "SELECT id,path FROM item_assets WHERE path IS NOT NULL";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    cancel.ThrowIfCancellationRequested();
                    var reference = reader.GetString(1);
                    if (!OnDiskKinds.Contains(Path.GetExtension(reference))) continue;
                    var source = $"Compact item_assets #{reader.GetInt64(0)}";
                    var target = Resolve(reference, null);
                    if (target != null)
                    {
                        roots.Add(source);
                        Add(source, "Compact path", reference, target);
                    }
                }
                compactAvailable = true;
            }
            catch (SqliteException) { /* Keep the disk scan readable without Compact. */ }
        }
        var visit = new Queue<string>(roots);
        while (visit.TryDequeue(out var path))
        {
            if (!live.Add(path) || !outgoing.TryGetValue(path, out var links)) continue;
            foreach (var link in links)
                if (link.Target != null && !live.Contains(link.Target)) visit.Enqueue(link.Target);
        }
    }

    private string Relative(string full) => Path.GetRelativePath(root, full).Replace('\\', '/');
    private string? Resolve(string raw, string? source, string? model = null, bool material = false, bool texture = false)
    {
        var reference = raw.Trim().Replace('\\', '/');
        if (reference.Length == 0 || reference.StartsWith('$')) return null;
        if (material && !reference.EndsWith(".mtl", StringComparison.OrdinalIgnoreCase)) reference += ".mtl";
        string? Try(string value)
        {
            var virtualPath = value.TrimStart('/');
            if (virtualPath.StartsWith("game/", StringComparison.OrdinalIgnoreCase)) virtualPath = virtualPath[5..];
            string? Known(string candidate)
            {
                if (candidate.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
                var full = Path.GetFullPath(Path.Combine(root, candidate));
                if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
                return focusedScan ? (File.Exists(full) ? Relative(full) : null) : files.GetValueOrDefault(Relative(full));
            }
            if (Path.IsPathRooted(value) && !value.StartsWith('/')) return Known(value);
            if (virtualPath.StartsWith("object/", StringComparison.OrdinalIgnoreCase))
                return Known(virtualPath) ?? Known("objects/" + virtualPath[7..]);
            if (virtualPath.StartsWith("objects/", StringComparison.OrdinalIgnoreCase) ||
                virtualPath.StartsWith("textures/", StringComparison.OrdinalIgnoreCase)) return Known(virtualPath);
            return (source == null ? null : Known(Path.Combine(Path.GetDirectoryName(source) ?? "", virtualPath)))
                ?? (model == null ? null : Known(Path.Combine(Path.GetDirectoryName(model) ?? "", virtualPath)))
                ?? Known(virtualPath);
        }
        return Try(reference) ?? (texture && CompiledMaps.Contains(Path.GetExtension(reference))
            ? Try(Path.ChangeExtension(reference, ".dds")) : null);
    }

    private void Add(string source, string kind, string reference, string? target, string slot = "")
    {
        if (reference.Length == 0) return;
        var edge = new WearableReference(source, kind, reference, target, slot);
        if (!outgoing.TryGetValue(source, out var links)) outgoing.Add(source, links = []);
        links.Add(edge);
        if (target != null)
        {
            if (!incoming.TryGetValue(target, out var uses)) incoming.Add(target, uses = []);
            uses.Add(edge);
        }
        else if (!reference.StartsWith('$'))
        {
            var name = Path.GetFileNameWithoutExtension(reference.Replace('\\', '/'));
            if (!unresolvedByName.TryGetValue(name, out var pending)) unresolvedByName.Add(name, pending = []);
            pending.Add(edge);
        }
    }

    private void ReadCdf(string path)
    {
        if (new FileInfo(Path.Combine(root, path)).Length == 0) return; // Blank placeholder.
        foreach (var (node, isMain, mesh) in CdfModels(path))
        {
            if (isMain) roots.Add(path);
            var target = Resolve(mesh, path);
            Add(path, isMain ? "CDF model" : "CDF attachment", mesh, target);
            foreach (var mat in node.Attributes().Where(a => a.Name.LocalName.StartsWith("Material", StringComparison.OrdinalIgnoreCase)))
            {
                if (string.IsNullOrWhiteSpace(mat.Value)) continue;
                if (target != null && mat.Name.LocalName.Equals("Material", StringComparison.OrdinalIgnoreCase))
                    overrides.Add((path, target));
                Add(path, isMain ? "CDF material override" : "Attachment material override", mat.Value,
                    Resolve(mat.Value, path, target, material: true), mat.Name.LocalName);
            }
        }
    }

    private IEnumerable<(XElement Node, bool Main, string Mesh)> CdfModels(string path)
    {
        var xml = AssetPreviewDetails.Xml(Path.Combine(root, path));
        var main = xml.Root?.Elements().FirstOrDefault(node => node.Name.LocalName == "Model")
            ?? throw new XmlException("No CDF model node.");
        yield return (main, true, (string?)main.Attribute("File") ?? "");
        foreach (var node in xml.Descendants().Where(node => node.Name.LocalName == "Attachment"))
            yield return (node, false, (string?)node.Attribute("Binding") ?? "");
    }

    // Resolve only direct CDF model and attachment links, without scanning MTLs, geometry, or unrelated files.
    internal static Func<string, string[]> ChrReferenceLookup(string gameRoot) =>
        ModelReferenceLookup(gameRoot, chrOnly: true);

    internal static Func<string, string[]> ModelReferenceLookup(string gameRoot, bool chrOnly = false)
    {
        var resolver = new WearableDependencyIndex(gameRoot, focusedScan: true);
        return cdf => resolver.Resolve(cdf, null) is { } path
            ? resolver.CdfModels(path).Select(model => resolver.Resolve(model.Mesh, path))
                .OfType<string>().Where(model => !chrOnly || Path.GetExtension(model).Equals(".chr", StringComparison.OrdinalIgnoreCase))
                .Distinct(Paths).ToArray()
            : [];
    }

    private void ReadMtl(string path)
    {
        var xml = AssetPreviewDetails.Xml(Path.Combine(root, path));
        foreach (var node in xml.Descendants().Where(node => node.Name.LocalName == "Texture"))
        {
            var reference = (string?)node.Attribute("File") ?? "";
            var material = node.Ancestors().FirstOrDefault(a => a.Name.LocalName == "Material");
            var name = (string?)material?.Attribute("Name");
            var role = (string?)node.Attribute("Map") ?? "Texture";
            Add(path, reference.StartsWith('$') ? "Engine map" : "Texture map", reference,
                Resolve(reference, path, texture: true), string.IsNullOrEmpty(name) ? role : name + " / " + role);
        }
    }

    private void ReadModel(string path)
    {
        using var stream = new FileStream(Path.Combine(root, path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (stream.Length < 24 || !reader.ReadBytes(8).SequenceEqual("CryTek\0\0"u8.ToArray()))
            throw new InvalidDataException(UiText.Get("Equipment.DependencyFinding.UnsupportedModelSignatureError"));
        stream.Position = 12;
        var version = reader.ReadUInt32();
        var table = reader.ReadUInt32();
        if (version is not (0x744 or 0x745) || table < 20 || table > stream.Length - 4)
            throw new InvalidDataException(UiText.Get("Equipment.DependencyFinding.UnsupportedChunkDirectoryError"));
        stream.Position = table;
        var count = reader.ReadUInt32();
        if (count > 100000 || stream.Position + count * (version == 0x745 ? 20L : 16L) > stream.Length)
            throw new InvalidDataException(UiText.Get("Equipment.DependencyFinding.InvalidChunkDirectoryError"));
        var directoryEnd = stream.Position + count * (version == 0x745 ? 20L : 16L);
        var chunks = new List<(uint Kind, uint Revision, uint Offset, uint Id, uint Size)>();
        for (var i = 0; i < count; i++)
        {
            var kind = reader.ReadUInt32();
            var revision = reader.ReadUInt32();
            var offset = reader.ReadUInt32();
            var id = reader.ReadUInt32();
            var size = version == 0x745 ? reader.ReadUInt32() : 0;
            chunks.Add((kind, revision, offset, id, size));
        }
        var ordered = chunks.OrderBy(chunk => chunk.Offset).ToArray();
        var sources = new HashSet<string>(Paths);
        var seenMaterial = false;
        for (var i = 0; i < ordered.Length; i++)
        {
            var chunk = ordered[i];
            if (!ChrOriginalNames.CanContainSource(chunk.Kind) && chunk.Kind != 0xCCCC0014) continue;
            long boundary = i + 1 < ordered.Length ? ordered[i + 1].Offset : stream.Length;
            if (chunk.Offset < table) boundary = Math.Min(table, boundary);
            var size = version == 0x745 ? chunk.Size : boundary - chunk.Offset;
            if (chunk.Offset < 20 || chunk.Offset >= table && chunk.Offset < directoryEnd ||
                size <= 0 || chunk.Offset + size > boundary)
            {
                if (ChrOriginalNames.CanContainSource(chunk.Kind)) continue;
                throw new InvalidDataException(UiText.Get("Equipment.DependencyFinding.InvalidMetadataChunkError"));
            }
            stream.Position = chunk.Offset;
            if (ChrOriginalNames.CanContainSource(chunk.Kind))
            {
                sources.UnionWith(ChrOriginalNames.ReadChunk(reader.ReadBytes((int)Math.Min(size, 1024))));
                continue;
            }
            if (chunk.Revision != 0x800 || size < 152 || reader.ReadUInt32() != chunk.Kind ||
                reader.ReadUInt32() != chunk.Revision || reader.ReadUInt32() != chunk.Offset || reader.ReadUInt32() != chunk.Id)
                throw new InvalidDataException(UiText.Get("Equipment.DependencyFinding.InvalidEmbeddedMaterialFieldError"));
            stream.Position = chunk.Offset + 24L;
            var field = reader.ReadBytes(128);
            var end = Array.IndexOf(field, (byte)0);
            if (end < 0) throw new InvalidDataException(UiText.Get("Equipment.DependencyFinding.UnterminatedEmbeddedMaterialFieldError"));
            var reference = Encoding.UTF8.GetString(field, 0, end);
            var target = Resolve(reference, path, material: true);
            // Later chunks often contain local shader/submaterial labels, not files.
            if (target != null || reference.Contains('/') || reference.Contains('\\') || !seenMaterial)
            {
                Add(path, "Embedded model material", reference, target);
                seenMaterial |= reference.Length > 0;
            }
        }
        if (sources.Count > 0) objSources[path] = sources.Order(Paths).ToArray();
        var stem = Path.ChangeExtension(path, null);
        if (!LodSuffix().IsMatch(stem))
            for (var lod = 1; lod <= 5; lod++)
            {
                var name = stem + "_lod" + lod + Path.GetExtension(path);
                var target = focusedScan ? Resolve(name, null) : files.GetValueOrDefault(name);
                if (target != null) Add(path, "Model LOD companion", name, target);
            }
    }

    private void ReadLooseText(string path)
    {
        var full = Path.Combine(root, path);
        if (new FileInfo(full).Length > 2 * 1024 * 1024) { skippedText++; return; }
        var content = File.ReadAllText(full);
        if (content.Contains('\0')) { skippedText++; return; }
        foreach (var reference in LiteralAsset().Matches(content).Select(m => m.Value).Distinct(Paths))
        {
            var target = Resolve(reference.Replace(@"\\", @"\"), path, texture: true);
            if (target == null) continue;
            roots.Add(path);
            Add(path, "Loose file reference", reference, target);
        }
    }

    public WearableFinding[] Search(string query, CancellationToken cancel)
    {
        query = query.Trim().Replace('\\', '/');
        if (query.Length == 0) return files.Values.Where(p => IsWearable(p) && IsCdf(p)).Order(Paths)
            .Select(p => new WearableFinding(p, "CDF", "")).ToArray();
        bool Match(string value) => value.Contains(query, StringComparison.OrdinalIgnoreCase);
        var matched = files.Values.Where(p => Match(p) || objSources.GetValueOrDefault(p)?.Any(Match) == true).ToArray();
        var wanted = matched.Where(p => !IsCdf(p)).ToHashSet(Paths);
        var possible = new HashSet<string>(matched.Where(IsCdf), Paths);
        var seen = new HashSet<string>(wanted, Paths);
        var queue = new Queue<string>(wanted);
        while (queue.TryDequeue(out var target))
        {
            cancel.ThrowIfCancellationRequested();
            if (!incoming.TryGetValue(target, out var uses)) continue;
            foreach (var link in uses)
            {
                if (IsCdf(link.Source)) possible.Add(link.Source);
                if (seen.Add(link.Source)) queue.Enqueue(link.Source);
            }
        }
        var results = new List<WearableFinding>();
        foreach (var cdf in possible.Order(Paths))
        {
            cancel.ThrowIfCancellationRequested();
            var dependencies = Trace(cdf).Where(edge => edge.Target != null && wanted.Contains(edge.Target))
                .Select(edge => edge.Target!).Distinct(Paths).Order(Paths).ToArray();
            if (Match(cdf) || dependencies.Length > 0)
                results.Add(new(cdf, dependencies.Length > 0 ? "Uses matching asset" : "CDF", string.Join(Environment.NewLine, dependencies)));
        }
        results.AddRange(wanted.Order(Paths).Select(path => new WearableFinding(path, "Matching file", "")));
        return results.ToArray();
    }

    private IEnumerable<WearableReference> Trace(string path)
    {
        var seen = new HashSet<(string Path, bool SuppressMaterial)>();
        var pending = new Stack<(string Path, bool SuppressMaterial)>();
        pending.Push((path, false));
        while (pending.TryPop(out var node))
        {
            if (!seen.Add(node) || !outgoing.TryGetValue(node.Path, out var links)) continue;
            foreach (var link in links)
            {
                if (node.SuppressMaterial && link.Kind == "Embedded model material") continue;
                yield return link;
                if (link.Target != null)
                    pending.Push((link.Target, overrides.Contains((node.Path, link.Target)) ||
                        node.SuppressMaterial && link.Kind == "Model LOD companion"));
            }
        }
    }

    public string Inspect(string path)
    {
        var lines = new List<string> { path };
        if (trouble.TryGetValue(path, out var issue)) lines.Add(UiText.Format("Equipment.DependencyFinding.AssetCoverageIssueLine", issue));
        var trace = Trace(path).Distinct().ToArray();
        if (trace.Length == 0) lines.Add(UiText.Get("Equipment.DependencyFinding.NoOutgoingLinksEvidence"));
        foreach (var edge in trace)
        {
            var source = edge.Source == path ? "" : " [" + Path.GetFileName(edge.Source) + "]";
            var slot = edge.Slot.Length == 0 ? "" : " (" + edge.Slot + ")";
            lines.Add(EquipmentLabels.DependencyKind(edge.Kind) + slot + source + ": " +
                (edge.Target ?? (edge.Kind == "Engine map" ? edge.Reference : edge.Reference + UiText.Get("Equipment.DependencyFinding.UnresolvedReferenceSuffix"))));
            if (edge.Target != null && trouble.TryGetValue(edge.Target, out var error)) lines.Add("  " + UiText.Format("Equipment.DependencyFinding.AssetCoverageIssueLine", error));
        }
        foreach (var model in trace.Select(edge => edge.Target).Append(path).OfType<string>().Distinct(Paths))
            if (ModelKinds.Contains(Path.GetExtension(model)))
                lines.Add("Exported OBJ source for " + Path.GetFileName(model) + ": " +
                    (objSources.TryGetValue(model, out var evidence) ? string.Join(", ", evidence) : "unknown"));
        if (incoming.TryGetValue(path, out var users))
        {
            lines.Add("");
            lines.Add(UiText.Get("Equipment.DependencyFinding.IncomingReferencesHeading"));
            lines.AddRange(users.Select(edge => edge.Source + " (" + EquipmentLabels.DependencyKind(edge.Kind) + ")").Distinct(Paths).Order(Paths));
        }
        return string.Join(Environment.NewLine, lines);
    }

    public WearableFinding[] Warnings()
    {
        var results = new List<WearableFinding>();
        foreach (var path in files.Values.Where(IsWearable).Order(Paths))
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (trouble.TryGetValue(path, out var failure))
                results.Add(new(path, "Usage unresolved", failure));
            if (outgoing.TryGetValue(path, out var links))
                foreach (var link in links.Where(link => link.Target == null && !link.Reference.StartsWith('$')))
                    results.Add(new(path, "Unresolved " + link.Kind, link.Reference));
            if (extension is not (".chr" or ".mtl" or ".dds") || live.Contains(path) || trouble.ContainsKey(path)) continue;
            var candidate = unresolvedByName.GetValueOrDefault(Path.GetFileNameWithoutExtension(path));
            if (candidate?.Count > 0)
                results.Add(new(path, "Usage unresolved", UiText.Format("Equipment.DependencyFinding.UnresolvedReferenceNameEvidence",
                    string.Join(", ", candidate.Select(link => link.Source).Distinct(Paths)))));
            else if (incoming.TryGetValue(path, out var consumers))
                results.Add(new(path, "Only referenced by an untraced chain", string.Join(Environment.NewLine,
                    consumers.Select(link => link.Source).Distinct(Paths).Order(Paths))));
            else
                results.Add(new(path, "No known incoming reference", UiText.Get("Equipment.DependencyFinding.NoKnownIncomingReferenceEvidence")));
        }
        return results.ToArray();
    }

    private static bool IsWearable(string path) => path.StartsWith(Wearables, StringComparison.OrdinalIgnoreCase);
    private static bool IsCdf(string path) => path.EndsWith(".cdf", StringComparison.OrdinalIgnoreCase);
    [GeneratedRegex(@"_lod[0-9]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LodSuffix();
    [GeneratedRegex("""(?:game[/\\]+)?(?:objects?|textures)[/\\]+[A-Za-z0-9_./\\ -]*?\.(?:cdf|mtl|chr|skin|cgf|cga|dds|tif|tiff|tga|bmp|png)\b""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LiteralAsset();
}
