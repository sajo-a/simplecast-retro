using Microsoft.Data.Sqlite;

namespace RetroPlanner.Data;

/// <summary>
/// Opens the RetroPlanner database and brings its schema up to date.
/// One file holds every organisation. Schema changes are numbered and applied in
/// order; PRAGMA user_version records the last one applied.
/// </summary>
public sealed class Database
{
    public const int SchemaVersion = 5;

    private readonly string _connectionString;

    public Database(string path)
    {
        Path = path;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true,
        }.ToString();
    }

    public string Path { get; }

    /// <summary>Creates the folder and file if needed and applies any pending schema changes.</summary>
    public static Database Open(string path)
    {
        string? folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var db = new Database(path);
        db.Migrate();
        return db;
    }

    public SqliteConnection Connect()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    private void Migrate()
    {
        using var connection = Connect();
        int version = Convert.ToInt32(Scalar(connection, "PRAGMA user_version;"));
        if (version > SchemaVersion)
        {
            throw new InvalidOperationException(
                $"This database was created by a newer RetroPlanner (schema {version}; this version understands {SchemaVersion}).");
        }

        if (version < 1)
        {
            using var tx = connection.BeginTransaction();
            Execute(connection, tx, Schema.V1);
            Execute(connection, tx, "PRAGMA user_version = 1;");
            tx.Commit();
            version = 1;
        }

        if (version < 2)
        {
            using var tx = connection.BeginTransaction();
            Execute(connection, tx, Schema.V2);
            Execute(connection, tx, "PRAGMA user_version = 2;");
            tx.Commit();
            version = 2;
        }

        if (version < 3)
        {
            using var tx = connection.BeginTransaction();
            Execute(connection, tx, Schema.V3);
            Execute(connection, tx, "PRAGMA user_version = 3;");
            tx.Commit();
            version = 3;
        }

        if (version < 4)
        {
            using var tx = connection.BeginTransaction();
            Execute(connection, tx, Schema.V4);
            Execute(connection, tx, "PRAGMA user_version = 4;");
            tx.Commit();
            version = 4;
        }

        if (version < 5)
        {
            using var tx = connection.BeginTransaction();
            Execute(connection, tx, Schema.V5);
            Execute(connection, tx, "PRAGMA user_version = 5;");
            tx.Commit();
        }
    }

    internal static object? Scalar(SqliteConnection connection, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    internal static void Execute(SqliteConnection connection, SqliteTransaction? tx, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}

internal static class Schema
{
    public const string V1 = """
        CREATE TABLE org (
            id                      INTEGER PRIMARY KEY,
            name                    TEXT NOT NULL UNIQUE COLLATE NOCASE,
            created_at              TEXT NOT NULL,
            date_order              TEXT NOT NULL DEFAULT 'DMY' CHECK (date_order IN ('DMY', 'MDY')),
            default_lead_time_days  REAL NOT NULL DEFAULT 7,
            default_service_level   REAL NOT NULL DEFAULT 0.95,
            review_period_months    REAL NOT NULL DEFAULT 1
        );

        CREATE TABLE import_batch (
            id          INTEGER PRIMARY KEY,
            org_id      INTEGER NOT NULL REFERENCES org(id) ON DELETE CASCADE,
            kind        TEXT NOT NULL CHECK (kind IN ('sku', 'sales')),
            file_name   TEXT NOT NULL,
            rows_in     INTEGER NOT NULL,
            inserted    INTEGER NOT NULL,
            updated     INTEGER NOT NULL,
            unchanged   INTEGER NOT NULL,
            rejected    INTEGER NOT NULL,
            created_at  TEXT NOT NULL,
            undone_at   TEXT
        );
        CREATE INDEX ix_import_batch_org ON import_batch(org_id, id);

        CREATE TABLE import_reject (
            batch_id  INTEGER NOT NULL REFERENCES import_batch(id) ON DELETE CASCADE,
            row_no    INTEGER NOT NULL,
            reason    TEXT NOT NULL
        );
        CREATE INDEX ix_import_reject_batch ON import_reject(batch_id);

        -- NULL planning fields mean "use the organisation default", so defaults can be
        -- shown as defaults rather than stored as if the user had typed them.
        CREATE TABLE sku (
            id               INTEGER PRIMARY KEY,
            org_id           INTEGER NOT NULL REFERENCES org(id) ON DELETE CASCADE,
            sku_code         TEXT NOT NULL,
            description      TEXT,
            uom              TEXT,
            lead_time_days   REAL,
            service_level    REAL,
            moq              REAL,
            pack_size        REAL,
            on_hand          REAL,
            on_order         REAL,
            method_override  TEXT,
            created_batch_id INTEGER REFERENCES import_batch(id) ON DELETE SET NULL,
            UNIQUE (org_id, sku_code)
        );

        -- Values overwritten by a SKU import, so the import can be undone.
        CREATE TABLE sku_history (
            batch_id   INTEGER NOT NULL REFERENCES import_batch(id) ON DELETE CASCADE,
            sku_id     INTEGER NOT NULL REFERENCES sku(id) ON DELETE CASCADE,
            old_values TEXT NOT NULL,
            PRIMARY KEY (batch_id, sku_id)
        );

        -- One row per SKU per calendar month. Returns are netted in; the raw (possibly
        -- negative) total is kept here and floored only when forecasting.
        CREATE TABLE sales (
            org_id    INTEGER NOT NULL REFERENCES org(id) ON DELETE CASCADE,
            sku_id    INTEGER NOT NULL REFERENCES sku(id) ON DELETE CASCADE,
            period    TEXT NOT NULL CHECK (period GLOB '[0-9][0-9][0-9][0-9]-[0-1][0-9]'),
            qty       REAL NOT NULL,
            batch_id  INTEGER REFERENCES import_batch(id) ON DELETE SET NULL,
            PRIMARY KEY (org_id, sku_id, period)
        ) WITHOUT ROWID;
        CREATE INDEX ix_sales_batch ON sales(batch_id);

        -- Month totals overwritten by a sales import, so the import can be undone.
        CREATE TABLE sales_history (
            batch_id      INTEGER NOT NULL REFERENCES import_batch(id) ON DELETE CASCADE,
            sku_id        INTEGER NOT NULL REFERENCES sku(id) ON DELETE CASCADE,
            period        TEXT NOT NULL,
            old_qty       REAL NOT NULL,
            old_batch_id  INTEGER,
            PRIMARY KEY (batch_id, sku_id, period)
        ) WITHOUT ROWID;
        """;

    /// <summary>M2: forecast runs. Each run keeps every SKU's result, all candidate scores and the forecast months.</summary>
    public const string V2 = """
        CREATE TABLE forecast_run (
            id           INTEGER PRIMARY KEY,
            org_id       INTEGER NOT NULL REFERENCES org(id) ON DELETE CASCADE,
            horizon      INTEGER NOT NULL,
            last_period  TEXT NOT NULL,
            created_at   TEXT NOT NULL,
            skus         INTEGER NOT NULL,
            skipped      INTEGER NOT NULL,
            seconds      REAL NOT NULL
        );
        CREATE INDEX ix_forecast_run_org ON forecast_run(org_id, id);

        CREATE TABLE forecast_result (
            run_id          INTEGER NOT NULL REFERENCES forecast_run(id) ON DELETE CASCADE,
            sku_id          INTEGER NOT NULL REFERENCES sku(id) ON DELETE CASCADE,
            demand_class    TEXT NOT NULL,
            method          TEXT NOT NULL,
            params          TEXT NOT NULL,
            metric          TEXT NOT NULL,
            score           REAL,
            all_scores      TEXT NOT NULL,
            holdout         INTEGER NOT NULL,
            sigma           REAL NOT NULL,
            confidence      TEXT NOT NULL,
            kept_previous   INTEGER NOT NULL,
            overridden      INTEGER NOT NULL,
            explanation     TEXT NOT NULL,
            history_start   TEXT NOT NULL,
            history_months  INTEGER NOT NULL,
            PRIMARY KEY (run_id, sku_id)
        ) WITHOUT ROWID;

        CREATE TABLE forecast_value (
            run_id      INTEGER NOT NULL REFERENCES forecast_run(id) ON DELETE CASCADE,
            sku_id      INTEGER NOT NULL REFERENCES sku(id) ON DELETE CASCADE,
            period      TEXT NOT NULL,
            forecast    REAL NOT NULL,
            range_low   REAL NOT NULL,
            range_high  REAL NOT NULL,
            PRIMARY KEY (run_id, sku_id, period)
        ) WITHOUT ROWID;
        """;

    /// <summary>App-wide preferences, such as the colour scheme, kept with the data.</summary>
    public const string V3 = """
        CREATE TABLE app_setting (
            key    TEXT PRIMARY KEY,
            value  TEXT NOT NULL
        ) WITHOUT ROWID;
        """;

    /// <summary>
    /// v1.1: notes, AI connections and AI insights. Notes are keyed by SKU code, not by
    /// the sku row, so undoing an import (which can delete SKUs and sales rows) never
    /// deletes a note; period '' is the SKU's own note, 'YYYY-MM' a sales-month note.
    /// The organisation's own note (for example where goods ship from and to) is a column
    /// on org, '' when there is none.
    /// </summary>
    public const string V4 = """
        ALTER TABLE org ADD COLUMN note TEXT NOT NULL DEFAULT '';

        CREATE TABLE note (
            org_id      INTEGER NOT NULL REFERENCES org(id) ON DELETE CASCADE,
            sku_code    TEXT NOT NULL,
            period      TEXT NOT NULL CHECK (period = '' OR period GLOB '[0-9][0-9][0-9][0-9]-[0-1][0-9]'),
            text        TEXT NOT NULL,
            updated_at  TEXT NOT NULL,
            PRIMARY KEY (org_id, sku_code, period)
        ) WITHOUT ROWID;

        -- The user's own AI services. The key is never stored here: it is kept in
        -- Windows Credential Manager under a target named after the connection id.
        CREATE TABLE ai_connection (
            id               INTEGER PRIMARY KEY,
            name             TEXT NOT NULL UNIQUE COLLATE NOCASE,
            format           TEXT NOT NULL CHECK (format IN ('openai', 'anthropic')),
            endpoint         TEXT NOT NULL,
            model            TEXT NOT NULL,
            allow_local_http INTEGER NOT NULL DEFAULT 0,
            timeout_seconds  INTEGER NOT NULL DEFAULT 180,
            created_at       TEXT NOT NULL
        );

        -- Each AI request: exactly what was sent and what came back. Advisory only;
        -- nothing here changes a forecast or reorder figure.
        CREATE TABLE ai_insight (
            id               INTEGER PRIMARY KEY,
            org_id           INTEGER NOT NULL REFERENCES org(id) ON DELETE CASCADE,
            run_id           INTEGER REFERENCES forecast_run(id) ON DELETE SET NULL,
            connection_name  TEXT NOT NULL,
            model            TEXT NOT NULL,
            created_at       TEXT NOT NULL,
            seconds          REAL NOT NULL,
            payload          TEXT NOT NULL,
            response         TEXT NOT NULL,
            summary          TEXT NOT NULL
        );
        CREATE INDEX ix_ai_insight_org ON ai_insight(org_id, id);

        CREATE TABLE ai_insight_sku (
            insight_id          INTEGER NOT NULL REFERENCES ai_insight(id) ON DELETE CASCADE,
            sku_code            TEXT NOT NULL,
            advice              TEXT NOT NULL,
            suggested_order     REAL,
            extra_safety_stock  REAL,
            reasons             TEXT NOT NULL,
            notes_used          TEXT NOT NULL,
            assumptions         TEXT NOT NULL,
            PRIMARY KEY (insight_id, sku_code)
        ) WITHOUT ROWID;
        """;

    /// <summary>
    /// v1.1: an optional anthropic-version per AI connection; '' means the built-in one.
    /// </summary>
    public const string V5 = """
        ALTER TABLE ai_connection ADD COLUMN api_version TEXT NOT NULL DEFAULT '';
        """;
}
