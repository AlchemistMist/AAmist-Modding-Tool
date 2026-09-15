// Author: AAmistAI

namespace MistCore.Db;

/// <summary>
/// Engine-agnostic lifecycle interface for a database connection.
/// Implementations may wrap SQLite, MySQL, or any other backend.
/// The neutral layer (this interface and <see cref="DatabaseRegistry"/>)
/// carries zero engine-specific types.
/// </summary>
public interface IDatabase
{
    /// <summary>
    /// Short stable name used as the registry key (e.g. "app", "game").
    /// </summary>
    string Name { get; }

    /// <summary>
    /// True when the underlying connection is open and usable.
    /// </summary>
    bool IsOpen { get; }

    /// <summary>
    /// Open the database connection. Implementations define what happens
    /// when the backing file is missing - some create it, others stay closed.
    /// </summary>
    void Open();

    /// <summary>
    /// Close the database connection and release resources.
    /// Safe to call when already closed.
    /// </summary>
    void Close();
}
