// Author: AAmistAI
using System.Windows.Media.Imaging;
using MistCore.Data.Imaging;
using MistCore.Db.Game;
using MistModules.Contracts;
using MistUi.MapViewport;

namespace MistModules.Icons.Services;

public sealed record IconResults(long Total, IReadOnlyList<IconRecord> Rows);

/// <summary>Looks up game icon IDs and loads the corresponding extracted image files.</summary>
public sealed class IconService(GameDatabase database, IconLoader loader) : IIconLookup
{
    public IconRecord? FindIcon(long iconId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id,COALESCE(filename,'') FROM icons WHERE id=$id";
        command.Parameters.AddWithValue("$id", iconId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? new(reader.GetInt64(0), reader.GetString(1)) : null;
    }

    public IconResults Search(string query, int page, int pageSize, bool includeTotal = true)
    {
        if (page < 1) throw new ArgumentOutOfRangeException(nameof(page));
        if (pageSize < 1) throw new ArgumentOutOfRangeException(nameof(pageSize));
        query = query.Trim();
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        var numeric = long.TryParse(query, out var id);
        var match = query.Length == 0 ? "" : numeric ? " WHERE id=$id" : " WHERE filename LIKE $pattern ESCAPE '!'";
        if (numeric) command.Parameters.AddWithValue("$id", id);
        else if (query.Length > 0) command.Parameters.AddWithValue("$pattern", "%" + query.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%");
        command.CommandText = "SELECT COUNT(*) FROM icons" + match;
        var total = includeTotal ? (long)command.ExecuteScalar()! : -1;
        command.CommandText = "SELECT id,COALESCE(filename,'') FROM icons" + match + " ORDER BY id LIMIT $limit OFFSET $offset";
        command.Parameters.AddWithValue("$limit", pageSize);
        command.Parameters.AddWithValue("$offset", ((long)page - 1) * pageSize);
        var rows = new List<IconRecord>();
        using (var reader = command.ExecuteReader()) while (reader.Read()) rows.Add(new(reader.GetInt64(0), reader.GetString(1)));
        transaction.Commit();
        return new(total, rows);
    }

    public BitmapSource? LoadById(long iconId) => FindIcon(iconId) is { } icon ? LoadExact(icon.Filename) : null;
    public BitmapSource? LoadForDisplay(string? filename) => ToBitmap(loader.Load(filename));
    public BitmapSource? LoadExact(string? filename) => ToBitmap(loader.LoadExact(filename));
    private static BitmapSource? ToBitmap(DdsImage? image) => image is null ? null : DdsBitmap.Create(image);
}
