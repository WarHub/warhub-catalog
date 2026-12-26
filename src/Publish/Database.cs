using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace WarHub.Catalog.Publish;

/// <summary>
/// <c>catalog.sqlite</c>: the records of the JSON documents as tables, for a person who asks in SQL. A table has the fields
/// of its record as columns, with the same values; a list or an object is a text, the same JSON as in the document.
/// </summary>
public static class Database
{
    public static byte[] Of(PublishedCatalog catalog, Provenance provenance)
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                connection.Open();
                Execute(connection, "PRAGMA synchronous = OFF"); // Nobody needs the file if the machine fails.
                using var transaction = connection.BeginTransaction();
                Fill(connection, catalog, provenance);
                transaction.Commit();
            }
            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // In the order of the keys, so that the same catalog gives the same file.
    private static void Fill(SqliteConnection connection, PublishedCatalog catalog, Provenance provenance)
    {
        Execute(connection, "CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL)");
        Insert(connection, "meta", 2,
        [
            ["schemaVersion", Documents.SchemaVersion],
            ["version", provenance.Version],
            ["generatedAt", provenance.GeneratedAt],
            .. provenance.GitCommit is { } commit ? (object[][])[["gitCommit", commit]] : [],
        ]);

        Records(connection, "products", "id", catalog.Products.OrderBy(product => product.Id, StringComparer.Ordinal));
        Records(connection, "paints", "id", catalog.Paints);
        Records(connection, "brands", "key", catalog.Brands.Select(part => part.Brand));

        Execute(connection, """
            CREATE TABLE barcodes (
              barcode TEXT NOT NULL,
              catalog TEXT NOT NULL,
              id TEXT NOT NULL,
              PRIMARY KEY (barcode, catalog, id)
            )
            """);
        Insert(connection, "barcodes", 3, catalog.Barcodes.Holders.SelectMany(barcode => barcode.Value.Select(holder => new object[] { barcode.Key, holder.Catalog, holder.Id })));
    }

    private static void Records<T>(SqliteConnection connection, string table, string key, IEnumerable<T> records)
    {
        var fields = Documents.Json.GetTypeInfo(typeof(T)).Properties;
        var columns = fields.Select(field => $"\"{field.Name}\" {TypeOf(field.PropertyType)}{(field.Name == key ? " PRIMARY KEY" : "")}");
        Execute(connection, $"CREATE TABLE {table} (\n  {string.Join(",\n  ", columns)}\n)");
        Insert(connection, table, fields.Count, records.Select(record =>
        {
            var row = JsonSerializer.SerializeToElement(record, Documents.Json);
            return fields.Select(field => row.TryGetProperty(field.Name, out var value) ? Cell(value) : DBNull.Value).ToArray();
        }));
    }

    private static string TypeOf(Type field) => (Nullable.GetUnderlyingType(field) ?? field) switch
    {
        var type when type == typeof(int) || type == typeof(bool) => "INTEGER",
        var type when type == typeof(decimal) => "REAL",
        _ => "TEXT",
    };

    private static object Cell(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number => value.GetDouble(),
        JsonValueKind.True => 1,
        JsonValueKind.False => 0,
        _ => value.GetRawText(),
    };

    private static void Insert(SqliteConnection connection, string table, int columns, IEnumerable<object[]> rows)
    {
        using var command = connection.CreateCommand();
        var cells = Enumerable.Range(0, columns).Select(index => command.Parameters.Add(new SqliteParameter($"$p{index}", null))).ToList();
        command.CommandText = $"INSERT INTO {table} VALUES ({string.Join(", ", cells.Select(cell => cell.ParameterName))})";
        foreach (var row in rows)
        {
            for (var index = 0; index < columns; index++) cells[index].Value = row[index];
            command.ExecuteNonQuery();
        }
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
