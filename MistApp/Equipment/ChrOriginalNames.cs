// Author: AAmistAI
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace MistApp.Equipment;

internal sealed partial class ChrOriginalNames
{
    private readonly ConcurrentDictionary<string, (long Length, DateTime Written, Lazy<string[]> Names)> _cache = new(StringComparer.OrdinalIgnoreCase);

    public string[] Get(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return [];
            var length = file.Length;
            var written = file.LastWriteTimeUtc;
            var value = _cache.AddOrUpdate(path, _ => New(), (_, old) => old.Length == length && old.Written == written ? old : New());
            return value.Names.Value;
            (long, DateTime, Lazy<string[]>) New() => (length, written, new(() => Read(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return []; }
    }

    private static string[] Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (stream.Length < 24 || !reader.ReadBytes(8).AsSpan().SequenceEqual("CryTek\0\0"u8)) return [];
        stream.Position = 12;
        var version = reader.ReadUInt32();
        var table = reader.ReadUInt32();
        if (version is not (0x744 or 0x745) || table < 20 || table > stream.Length - 4) return [];
        stream.Position = table;
        var count = reader.ReadUInt32();
        var directoryEnd = stream.Position + count * (version == 0x745 ? 20L : 16L);
        if (count > 100_000 || directoryEnd > stream.Length) return [];
        var boundaries = new List<uint>((int)count);
        var candidates = new List<(uint Offset, uint Size)>();
        for (var i = 0; i < count; i++)
        {
            var kind = reader.ReadUInt32();
            reader.ReadUInt32(); // Revision
            var offset = reader.ReadUInt32();
            reader.ReadUInt32(); // ID
            var size = version == 0x745 ? reader.ReadUInt32() : 0;
            boundaries.Add(offset);
            if (CanContainSource(kind)) candidates.Add((offset, size));
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = boundaries.Distinct().Order().ToArray();
        foreach (var (offset, size) in candidates)
        {
            if (offset < 20 || offset >= stream.Length || offset >= table && offset < directoryEnd) continue;
            var index = Array.BinarySearch(ordered, offset);
            var end = index + 1 < ordered.Length ? Math.Min(stream.Length, ordered[index + 1]) : stream.Length;
            if (offset < table) end = Math.Min(end, table);
            var limit = version == 0x745 ? size : end - offset;
            if (limit <= 0 || limit > end - offset) continue;
            stream.Position = offset;
            names.UnionWith(ReadChunk(reader.ReadBytes((int)Math.Min(limit, 1024))));
        }
        return names.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static bool CanContainSource(uint kind) => kind is 0xCCCC0013 or 0xCCCC000B;

    internal static IEnumerable<string> ReadChunk(byte[] data) => SourceName().Matches(Encoding.Latin1.GetString(data))
        .Select(match => match.Groups[1].Value);

    internal static string[] Affixes(string text) => Affix().Matches(text)
        .Select(match => match.Value.ToLowerInvariant()).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    internal static string AffixType(string affix) => Affix().Match(affix).Groups["type"].Value;

    // Export chunks store source filenames both under obj and under arbitrary source folders.
    [GeneratedRegex(@"(?:^|\x00|[/\\])([a-z0-9_. ()~+-]+\.(?:max|obj))(?=\x00|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SourceName();

    [GeneratedRegex(@"(?<![a-z0-9])\d*(?<type>[a-z]{2,})\d{3,}[a-z]?(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Affix();
}
