// Author: AAmistAI

namespace MistCore.Db;

/// <summary>
/// Holds <see cref="IDatabase"/> instances by name. One registry per
/// application lifetime. Owns the shutdown path via <see cref="CloseAll"/>.
/// </summary>
public sealed class DatabaseRegistry
{
    private readonly Dictionary<string, IDatabase> _databases = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Register a database. The <see cref="IDatabase.Name"/> must be unique
    /// within the registry.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="database"/> is null.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A database with the same name is already registered.
    /// </exception>
    public void Register(IDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        if (string.IsNullOrWhiteSpace(database.Name))
            throw new ArgumentException("Database must have a non-empty Name.", nameof(database));

        if (!_databases.TryAdd(database.Name, database))
            throw new InvalidOperationException(
                $"A database with name '{database.Name}' is already registered.");
    }

    /// <summary>
    /// Retrieve a database by name. Throws if not found.
    /// </summary>
    /// <exception cref="KeyNotFoundException">
    /// No database is registered under <paramref name="name"/>.
    /// </exception>
    public IDatabase Resolve(string name)
    {
        if (_databases.TryGetValue(name, out var db))
            return db;

        throw new KeyNotFoundException($"No database registered with name '{name}'.");
    }

    /// <summary>
    /// Retrieve a database by name without throwing.
    /// Returns true and sets <paramref name="database"/> if found.
    /// </summary>
    public bool TryResolve(string name, out IDatabase? database)
    {
        return _databases.TryGetValue(name, out database);
    }

    /// <summary>
    /// All registered databases, in registration order.
    /// </summary>
    public IReadOnlyCollection<IDatabase> All => _databases.Values;

    /// <summary>
    /// Close every open database. Exceptions are collected per-database
    /// so that one failing close does not prevent the others from running.
    /// If any exceptions occurred, they are thrown together as an
    /// <see cref="AggregateException"/> after all databases have been attempted.
    /// </summary>
    public void CloseAll()
    {
        List<Exception>? errors = null;

        foreach (var db in _databases.Values)
        {
            if (!db.IsOpen) continue;

            try
            {
                db.Close();
            }
            catch (Exception ex)
            {
                errors ??= [];
                errors.Add(ex);
            }
        }

        if (errors is { Count: > 0 })
            throw new AggregateException("One or more databases failed to close.", errors);
    }
}
