// Author: AAmistAI
using MistCore.Localisation;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Xml.Linq;

namespace MistModules.Maps.Services;

public sealed record MainWorldZone(int ZoneKey, IReadOnlySet<(int X, int Y)> Sectors)
{
    public string Name { get; init; } = "";
}

public sealed record MainWorldDefinition(int CellXCount, int CellYCount, IReadOnlyList<MainWorldZone> Zones)
{
    // Game coordinate units. Terrain sample resolution/unitSize do not change cell ownership coordinates.
    public const int CellSize = 1024;
    public const int SectorsPerCell = 16;
    public const int SectorSize = CellSize / SectorsPerCell;
    public Rect Bounds => new(0, 0, CellXCount * (double)CellSize, CellYCount * (double)CellSize);
    private Dictionary<(int X, int Y), MainWorldZone[]>? _sectorZones;

    public IReadOnlyList<MainWorldZone> ZonesAt(Point position)
    {
        if (!double.IsFinite(position.X) || !double.IsFinite(position.Y) ||
            position.X < 0 || position.Y < 0 || position.X >= Bounds.Right || position.Y >= Bounds.Bottom) return [];
        _sectorZones ??= Zones.SelectMany(z => z.Sectors.Select(s => (Sector: s, Zone: z)))
            .GroupBy(p => p.Sector).ToDictionary(g => g.Key, g => g.Select(p => p.Zone).ToArray());
        return _sectorZones.GetValueOrDefault(((int)Math.Floor(position.X / SectorSize),
            (int)Math.Floor(position.Y / SectorSize))) ?? [];
    }

    public static MainWorldDefinition Read(Stream stream)
    {
        var root = XDocument.Load(stream).Root ?? throw new InvalidDataException(UiText.Get("Maps.WorldXmlRootMissing"));
        if (root.Name != "World" || (string?)root.Attribute("name") != "main_world")
            throw new InvalidDataException(UiText.Get("Maps.MainWorldXmlRequired"));
        var width = Integer(root, "cellXCount");
        var height = Integer(root, "cellYCount");
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096)
            throw new InvalidDataException(UiText.Get("Maps.InvalidCellDimensions"));
        var zones = new List<MainWorldZone>();
        foreach (var zone in root.Element("ZoneList")?.Elements("Zone") ?? [])
        {
            var sectors = new HashSet<(int, int)>();
            foreach (var cell in zone.Element("cellList")?.Elements("cell") ?? [])
            {
                // These are absolute cells; originX/originY must not be added again.
                var x = Integer(cell, "x");
                var y = Integer(cell, "y");
                if (x < 0 || y < 0 || x >= width || y >= height)
                    throw new InvalidDataException(UiText.Format("Maps.CellOutsideWorldGridFormat", x, y));
                var sectorList = cell.Element("sectorList")
                    ?? throw new InvalidDataException(UiText.Get("Maps.CellSectorOwnershipMissing"));
                foreach (var sector in sectorList.Elements("sector"))
                {
                    var sx = Integer(sector, "x");
                    var sy = Integer(sector, "y");
                    if (sx < 0 || sy < 0 || sx >= SectorsPerCell || sy >= SectorsPerCell)
                        throw new InvalidDataException(UiText.Get("Maps.SectorCoordinatesInvalid"));
                    sectors.Add((x * SectorsPerCell + sx, y * SectorsPerCell + sy));
                }
            }
            zones.Add(new(Integer(zone, "id"), sectors) { Name = (string?)zone.Attribute("name") ?? "" });
        }
        if (zones.Count == 0) throw new InvalidDataException(UiText.Get("Maps.WorldXmlHasNoZones"));
        return new(width, height, zones);
    }

    /// <summary>Compress adjacent owned sectors into horizontal clip rectangles, preserving holes.</summary>
    public static IReadOnlyList<Rect> BuildMask(IEnumerable<(int X, int Y)> sectors)
    {
        var result = new List<Rect>();
        foreach (var row in sectors.Distinct().GroupBy(s => s.Y).OrderBy(r => r.Key))
        {
            var columns = row.Select(s => s.X).Order().ToArray();
            for (var i = 0; i < columns.Length; i++)
            {
                var start = columns[i];
                var end = start;
                while (i + 1 < columns.Length && columns[i + 1] == end + 1) end = columns[++i];
                result.Add(new(start * (double)SectorSize, row.Key * (double)SectorSize,
                    (end - start + 1) * (double)SectorSize, SectorSize));
            }
        }
        return result;
    }

    private static int Integer(XElement element, string name)
        => int.TryParse((string?)element.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value : throw new InvalidDataException(UiText.Format("Maps.MissingOrInvalidXmlFieldFormat", name));
}
