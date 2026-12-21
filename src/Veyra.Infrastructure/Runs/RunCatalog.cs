using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using Microsoft.Data.Sqlite;

namespace Veyra.Infrastructure.Runs;

/// <summary>The SQLite run catalog (<c>catalog.db</c>): an index over run folders, rebuildable from <c>run.json</c>.</summary>
public sealed class RunCatalog : IDisposable
{
    private const int SchemaVersion = 1;

    private readonly SqliteConnection _connection;

    private RunCatalog(SqliteConnection connection) => _connection = connection;

    /// <summary>Opens or creates the catalog.</summary>
    /// <param name="path">Path of <c>catalog.db</c>.</param>
    /// <returns>The catalog.</returns>
    public static RunCatalog Open(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        connection.Open();
        using (SqliteCommand pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;";
            pragma.ExecuteNonQuery();
        }

        using (SqliteCommand create = connection.CreateCommand())
        {
            create.CommandText = """
                CREATE TABLE IF NOT EXISTS schema_version (version INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS runs (
                    run_id TEXT PRIMARY KEY, folder TEXT NOT NULL, name TEXT NOT NULL, scenario TEXT NOT NULL, seed INTEGER NOT NULL,
                    created_at TEXT NOT NULL, days INTEGER NOT NULL, employees INTEGER NOT NULL, records INTEGER NOT NULL,
                    canonical_digest TEXT NOT NULL, determinism_key TEXT NOT NULL, errors INTEGER NOT NULL, warnings INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS run_tags (run_id TEXT NOT NULL REFERENCES runs(run_id) ON DELETE CASCADE, tag TEXT NOT NULL, PRIMARY KEY (run_id, tag));
                CREATE TABLE IF NOT EXISTS run_notes (run_id TEXT NOT NULL REFERENCES runs(run_id) ON DELETE CASCADE, note TEXT NOT NULL);
                """;
            create.ExecuteNonQuery();
        }

        using (SqliteCommand version = connection.CreateCommand())
        {
            version.CommandText = "INSERT INTO schema_version (version) SELECT $v WHERE NOT EXISTS (SELECT 1 FROM schema_version)";
            version.Parameters.AddWithValue("$v", SchemaVersion);
            version.ExecuteNonQuery();
        }

        return new RunCatalog(connection);
    }

    /// <summary>Inserts or replaces a run entry.</summary>
    /// <param name="entry">The entry.</param>
    public void Upsert(RunEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = """
            INSERT INTO runs (run_id, folder, name, scenario, seed, created_at, days, employees, records, canonical_digest, determinism_key, errors, warnings)
            VALUES ($id, $folder, $name, $scenario, $seed, $created, $days, $employees, $records, $digest, $key, $errors, $warnings)
            ON CONFLICT(run_id) DO UPDATE SET folder=$folder, name=$name, scenario=$scenario, seed=$seed, created_at=$created, days=$days, employees=$employees,
              records=$records, canonical_digest=$digest, determinism_key=$key, errors=$errors, warnings=$warnings
            """;
        command.Parameters.AddWithValue("$id", entry.RunId);
        command.Parameters.AddWithValue("$folder", entry.Folder);
        command.Parameters.AddWithValue("$name", entry.Name);
        command.Parameters.AddWithValue("$scenario", entry.Scenario);
        command.Parameters.AddWithValue("$seed", entry.Seed);
        command.Parameters.AddWithValue("$created", entry.CreatedAt);
        command.Parameters.AddWithValue("$days", entry.Days);
        command.Parameters.AddWithValue("$employees", entry.Employees);
        command.Parameters.AddWithValue("$records", entry.Records);
        command.Parameters.AddWithValue("$digest", entry.CanonicalDigest);
        command.Parameters.AddWithValue("$key", entry.DeterminismKey);
        command.Parameters.AddWithValue("$errors", entry.Errors);
        command.Parameters.AddWithValue("$warnings", entry.Warnings);
        command.ExecuteNonQuery();
    }

    /// <summary>Lists runs, newest first.</summary>
    /// <returns>The entries.</returns>
    public ImmutableArray<RunEntry> List()
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "SELECT run_id, folder, name, scenario, seed, created_at, days, employees, records, canonical_digest, determinism_key, errors, warnings FROM runs ORDER BY created_at DESC, run_id";
        using SqliteDataReader reader = command.ExecuteReader();
        List<RunEntry> list = [];
        while (reader.Read())
        {
            list.Add(new RunEntry(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt64(4), reader.GetString(5), reader.GetInt32(6), reader.GetInt32(7), reader.GetInt64(8), reader.GetString(9), reader.GetString(10), reader.GetInt32(11), reader.GetInt32(12)));
        }

        return [.. list];
    }

    /// <summary>Finds a run by full or abbreviated identifier or by folder name.</summary>
    /// <param name="idOrFolder">An identifier prefix (at least 4 characters) or a folder name.</param>
    /// <returns>The entry, or null when none or several match.</returns>
    public RunEntry? Find(string idOrFolder)
    {
        ArgumentException.ThrowIfNullOrEmpty(idOrFolder);
        RunEntry? match = null;
        foreach (RunEntry entry in List())
        {
            bool hit = string.Equals(entry.Folder, idOrFolder, StringComparison.Ordinal)
                || string.Equals(entry.RunId, idOrFolder, StringComparison.OrdinalIgnoreCase)
                || (idOrFolder.Length >= 4 && entry.RunId.StartsWith(idOrFolder, StringComparison.OrdinalIgnoreCase));
            if (hit)
            {
                if (match is not null)
                {
                    return null;
                }

                match = entry;
            }
        }

        return match;
    }

    /// <summary>Removes a run from the catalog (the folder is not touched).</summary>
    /// <param name="runId">The run identifier.</param>
    /// <returns>True when a row was removed.</returns>
    public bool Remove(string runId)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM runs WHERE run_id = $id";
        command.Parameters.AddWithValue("$id", runId);
        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>Rebuilds run entries from <c>run.json</c> files below a runs directory. Tags and notes of surviving runs are kept.</summary>
    /// <param name="runsRoot">The runs directory.</param>
    /// <returns>Number of runs indexed.</returns>
    public int Reindex(string runsRoot)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        int count = 0;
        if (Directory.Exists(runsRoot))
        {
            string[] directories = Directory.GetDirectories(runsRoot);
            Array.Sort(directories, StringComparer.Ordinal);
            foreach (string directory in directories)
            {
                if (!File.Exists(Path.Combine(directory, "run.json")))
                {
                    continue;
                }

                RunEntry entry = RunFolder.Read(directory);
                Upsert(entry);
                seen.Add(entry.RunId);
                count++;
            }
        }

        foreach (RunEntry stale in List())
        {
            if (!seen.Contains(stale.RunId))
            {
                Remove(stale.RunId);
            }
        }

        return count;
    }

    /// <summary>Adds a tag to a run.</summary>
    /// <param name="runId">The run.</param>
    /// <param name="tag">The tag.</param>
    public void AddTag(string runId, string tag)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "INSERT OR IGNORE INTO run_tags (run_id, tag) VALUES ($id, $tag)";
        command.Parameters.AddWithValue("$id", runId);
        command.Parameters.AddWithValue("$tag", tag);
        command.ExecuteNonQuery();
    }

    /// <summary>Removes a tag from a run.</summary>
    /// <param name="runId">The run.</param>
    /// <param name="tag">The tag.</param>
    public void RemoveTag(string runId, string tag)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "DELETE FROM run_tags WHERE run_id = $id AND tag = $tag";
        command.Parameters.AddWithValue("$id", runId);
        command.Parameters.AddWithValue("$tag", tag);
        command.ExecuteNonQuery();
    }

    /// <summary>Lists the tags of a run.</summary>
    /// <param name="runId">The run.</param>
    /// <returns>Tags in alphabetical order.</returns>
    public ImmutableArray<string> Tags(string runId)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "SELECT tag FROM run_tags WHERE run_id = $id ORDER BY tag";
        command.Parameters.AddWithValue("$id", runId);
        using SqliteDataReader reader = command.ExecuteReader();
        List<string> tags = [];
        while (reader.Read())
        {
            tags.Add(reader.GetString(0));
        }

        return [.. tags];
    }

    /// <inheritdoc />
    public void Dispose() => _connection.Dispose();
}
