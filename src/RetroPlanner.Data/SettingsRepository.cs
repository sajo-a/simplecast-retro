namespace RetroPlanner.Data;

/// <summary>App-wide preferences stored in the database, so they move with the data folder.</summary>
public sealed class SettingsRepository(Database db)
{
    public const string ColourScheme = "colour_scheme";

    public string? Get(string key)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM app_setting WHERE key = $key;";
        cmd.Parameters.AddWithValue("$key", key);
        return cmd.ExecuteScalar() as string;
    }

    public void Set(string key, string value)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO app_setting (key, value) VALUES ($key, $value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$value", value);
        cmd.ExecuteNonQuery();
    }
}
