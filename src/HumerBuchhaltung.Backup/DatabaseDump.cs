using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace HumerBuchhaltung.Backup;

/// <summary>What a dump contained, table by table.</summary>
public sealed record DumpSummary(IReadOnlyList<string> Migrations, IReadOnlyDictionary<string, long> RowsByTable)
{
    public long TotalRows => RowsByTable.Values.Sum();
}

/// <summary>
/// Writes all tables of a SQL Server database into one text stream and reads such a stream
/// back into an empty database with the same schema.
/// </summary>
/// <remarks>
/// <para>
/// The dump is a sequence of JSON lines: a header with the applied migrations, then for each
/// table a line with its columns, one line per row (an array in column order) and a closing
/// line with the number of rows. Values keep their meaning by the column's SQL type:
/// numbers with decimals and dates are text, binary data is Base64.
/// </para>
/// <para>
/// Writing happens inside one snapshot transaction, so all tables show the same moment even
/// while people keep working. Reading back switches the constraints off for the duration and
/// checks them all at the end, so the order of the tables does not matter.
/// </para>
/// </remarks>
public static class DatabaseDump
{
    public const int FormatVersion = 1;

    private const string MigrationsTable = "[dbo].[__EFMigrationsHistory]";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly byte[] NewLine = "\n"u8.ToArray();

    private sealed record Header(int Format, DateTimeOffset CreatedAt, string[] Migrations);

    private sealed record ColumnInfo(string Name, string Type, bool Identity);

    private sealed record TableStart(string Table, ColumnInfo[] Columns);

    private sealed record TableEnd(string End, long Rows);

    /// <summary>Writes the whole database. The connection must be open.</summary>
    public static async Task<DumpSummary> WriteAsync(DbConnection connection, Stream output, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(output);

        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Snapshot, cancellationToken);
        var migrations = await ReadMigrationsAsync(connection, transaction, cancellationToken);
        await WriteLineAsync(output, new Header(FormatVersion, now, [.. migrations]), cancellationToken);

        var rowsByTable = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var (table, columns) in await ReadTablesAsync(connection, transaction, cancellationToken))
        {
            await WriteLineAsync(output, new TableStart(table, columns), cancellationToken);

            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"SELECT {string.Join(", ", columns.Select(column => Quote(column.Name)))} FROM {table}";
            long rows = 0;
            await using (var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    using var buffer = new MemoryStream();
                    await using (var writer = new Utf8JsonWriter(buffer))
                    {
                        writer.WriteStartArray();
                        for (var index = 0; index < columns.Length; index++)
                        {
                            WriteValue(writer, reader.GetValue(index));
                        }

                        writer.WriteEndArray();
                    }

                    await output.WriteAsync(buffer.GetBuffer().AsMemory(0, (int)buffer.Length), cancellationToken);
                    await output.WriteAsync(NewLine, cancellationToken);
                    rows++;
                }
            }

            await WriteLineAsync(output, new TableEnd(table, rows), cancellationToken);
            rowsByTable[table] = rows;
        }

        await transaction.CommitAsync(cancellationToken);
        await output.FlushAsync(cancellationToken);
        return new DumpSummary(migrations, rowsByTable);
    }

    /// <summary>
    /// Reads a dump into a database that has the same schema (same migrations) and no data.
    /// Everything happens in one transaction: after an error the database is as empty as before.
    /// </summary>
    public static async Task<DumpSummary> RestoreAsync(Stream input, DbConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(connection);

        using var reader = new StreamReader(input, Encoding.UTF8);
        var header = Read<Header>(await reader.ReadLineAsync(cancellationToken), "header");
        if (header.Format != FormatVersion)
        {
            throw new BackupFormatException($"The dump has format {header.Format}; this tool reads format {FormatVersion}.");
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var present = await ReadMigrationsAsync(connection, transaction, cancellationToken);
        if (!present.SequenceEqual(header.Migrations, StringComparer.Ordinal))
        {
            throw new BackupFormatException(
                $"The database has another schema than the dump. The dump was written at migration '{header.Migrations.LastOrDefault()}', " +
                $"the database is at '{present.LastOrDefault()}'. Bring the database to exactly that migration first.");
        }

        var tables = await ReadTablesAsync(connection, transaction, cancellationToken);
        foreach (var (table, _) in tables.Where(entry => entry.Table != MigrationsTable))
        {
            if (await ScalarAsync(connection, transaction, $"SELECT COUNT_BIG(*) FROM {table}", cancellationToken) is long count and > 0)
            {
                throw new BackupFormatException($"The database is not empty: {table} has {count} rows. A backup is only restored into an empty database.");
            }
        }

        // Tables refer to each other; checking is switched off while they fill and done once at the end.
        foreach (var (table, _) in tables)
        {
            await ExecuteAsync(connection, transaction, $"ALTER TABLE {table} NOCHECK CONSTRAINT ALL", cancellationToken);
        }

        var known = tables.ToDictionary(entry => entry.Table, entry => entry.Columns, StringComparer.Ordinal);
        var rowsByTable = new Dictionary<string, long>(StringComparer.Ordinal);
        while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 } line)
        {
            var start = Read<TableStart>(line, "table");
            if (!known.TryGetValue(start.Table, out var columns)
                || !columns.Select(column => (column.Name, column.Type)).SequenceEqual(start.Columns.Select(column => (column.Name, column.Type))))
            {
                throw new BackupFormatException($"Table {start.Table} of the dump does not match the database.");
            }

            var rows = await RestoreTableAsync(reader, connection, transaction, start, cancellationToken);
            rowsByTable[start.Table] = rows;
        }

        var missing = known.Keys.Except(rowsByTable.Keys, StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
        {
            throw new BackupFormatException($"The dump ends early: {string.Join(", ", missing)} missing.");
        }

        foreach (var (table, _) in tables)
        {
            await ExecuteAsync(connection, transaction, $"ALTER TABLE {table} WITH CHECK CHECK CONSTRAINT ALL", cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new DumpSummary(header.Migrations, rowsByTable);
    }

    private static async Task<long> RestoreTableAsync(
        StreamReader reader,
        DbConnection connection,
        DbTransaction transaction,
        TableStart table,
        CancellationToken cancellationToken)
    {
        var isMigrations = table.Table == MigrationsTable;
        var hasIdentity = table.Columns.Any(column => column.Identity);
        if (hasIdentity)
        {
            await ExecuteAsync(connection, transaction, $"SET IDENTITY_INSERT {table.Table} ON", cancellationToken);
        }

        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText =
            $"INSERT INTO {table.Table} ({string.Join(", ", table.Columns.Select(column => Quote(column.Name)))}) " +
            $"VALUES ({string.Join(", ", table.Columns.Select((_, index) => $"@p{index}"))})";
        var parameters = table.Columns.Select((column, index) =>
        {
            var parameter = insert.CreateParameter();
            parameter.ParameterName = $"@p{index}";
            parameter.DbType = DbTypeOf(column.Type);
            insert.Parameters.Add(parameter);
            return parameter;
        }).ToArray();

        long rows = 0;
        while (true)
        {
            var line = await reader.ReadLineAsync(cancellationToken)
                ?? throw new BackupFormatException($"The dump ends in the middle of {table.Table}.");
            if (line.StartsWith('{'))
            {
                var end = Read<TableEnd>(line, "end of table");
                if (end.End != table.Table || end.Rows != rows)
                {
                    throw new BackupFormatException($"{table.Table}: the dump announces {end.Rows} rows, {rows} were read.");
                }

                break;
            }

            rows++;
            if (isMigrations)
            {
                // The schema is already there, and with it the list of migrations (checked above).
                continue;
            }

            using var row = JsonDocument.Parse(line);
            var index = 0;
            foreach (var value in row.RootElement.EnumerateArray())
            {
                parameters[index].Value = ReadValue(value, table.Columns[index].Type);
                index++;
            }

            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        if (hasIdentity)
        {
            await ExecuteAsync(connection, transaction, $"SET IDENTITY_INSERT {table.Table} OFF", cancellationToken);
        }

        return rows;
    }

    private static async Task<List<string>> ReadMigrationsAsync(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT [MigrationId] FROM {MigrationsTable} ORDER BY [MigrationId]";
        var migrations = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            migrations.Add(reader.GetString(0));
        }

        return migrations;
    }

    /// <summary>All user tables with their columns, in a stable order.</summary>
    private static async Task<List<(string Table, ColumnInfo[] Columns)>> ReadTablesAsync(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            SELECT s.name, t.name, c.name, ty.name, c.is_identity
            FROM sys.tables t
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            JOIN sys.columns c ON c.object_id = t.object_id
            JOIN sys.types ty ON ty.user_type_id = c.user_type_id
            WHERE t.is_ms_shipped = 0 AND c.is_computed = 0
            ORDER BY s.name, t.name, c.column_id
            """;
        var tables = new List<(string Table, List<ColumnInfo> Columns)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var table = $"{Quote(reader.GetString(0))}.{Quote(reader.GetString(1))}";
            if (tables.Count == 0 || tables[^1].Table != table)
            {
                tables.Add((table, []));
            }

            tables[^1].Columns.Add(new ColumnInfo(reader.GetString(2), reader.GetString(3), reader.GetBoolean(4)));
        }

        return [.. tables.Select(entry => (entry.Table, entry.Columns.ToArray()))];
    }

    private static void WriteValue(Utf8JsonWriter writer, object value)
    {
        switch (value)
        {
            case DBNull:
                writer.WriteNullValue();
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case byte or short or int or long:
                writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
                break;
            case decimal number:
                // As text: every digit must come back exactly.
                writer.WriteStringValue(number.ToString(CultureInfo.InvariantCulture));
                break;
            case double or float:
                writer.WriteStringValue(Convert.ToDouble(value, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture));
                break;
            case Guid id:
                writer.WriteStringValue(id);
                break;
            case DateTimeOffset moment:
                writer.WriteStringValue(moment.ToString("o", CultureInfo.InvariantCulture));
                break;
            case DateTime moment:
                writer.WriteStringValue(moment.ToString("o", CultureInfo.InvariantCulture));
                break;
            case DateOnly day:
                writer.WriteStringValue(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                break;
            case TimeSpan time:
                writer.WriteStringValue(time.ToString("c", CultureInfo.InvariantCulture));
                break;
            case TimeOnly time:
                writer.WriteStringValue(time.ToString("o", CultureInfo.InvariantCulture));
                break;
            case byte[] bytes:
                writer.WriteBase64StringValue(bytes);
                break;
            default:
                throw new NotSupportedException($"Values of type {value.GetType().Name} cannot be written to a dump yet.");
        }
    }

    private static object ReadValue(JsonElement value, string sqlType)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return DBNull.Value;
        }

        return sqlType switch
        {
            "bit" => value.GetBoolean(),
            "tinyint" or "smallint" or "int" or "bigint" => value.GetInt64(),
            "decimal" or "numeric" or "money" or "smallmoney" => decimal.Parse(value.GetString()!, CultureInfo.InvariantCulture),
            "float" or "real" => double.Parse(value.GetString()!, CultureInfo.InvariantCulture),
            "uniqueidentifier" => value.GetGuid(),
            "datetimeoffset" => DateTimeOffset.Parse(value.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            // The database driver hands out dates as date-times; both spellings are read.
            "datetime2" or "datetime" or "smalldatetime" or "date" => DateTime.Parse(value.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            "time" => TimeSpan.Parse(value.GetString()!, CultureInfo.InvariantCulture),
            "varbinary" or "binary" or "image" or "timestamp" or "rowversion" => value.GetBytesFromBase64(),
            _ => value.GetString()!,
        };
    }

    private static DbType DbTypeOf(string sqlType) => sqlType switch
    {
        "bit" => DbType.Boolean,
        "tinyint" or "smallint" or "int" or "bigint" => DbType.Int64,
        "decimal" or "numeric" or "money" or "smallmoney" => DbType.Decimal,
        "float" or "real" => DbType.Double,
        "uniqueidentifier" => DbType.Guid,
        "datetimeoffset" => DbType.DateTimeOffset,
        "datetime2" or "datetime" or "smalldatetime" => DbType.DateTime2,
        "date" => DbType.Date,
        "time" => DbType.Time,
        "varbinary" or "binary" or "image" or "timestamp" or "rowversion" => DbType.Binary,
        _ => DbType.String,
    };

    private static string Quote(string name) => $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]";

    private static T Read<T>(string? line, string what)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(line ?? string.Empty, Json)
                ?? throw new BackupFormatException($"The {what} of the dump is empty.");
        }
        catch (JsonException exception)
        {
            throw new BackupFormatException($"The {what} of the dump cannot be read.", exception);
        }
    }

    private static async Task WriteLineAsync<T>(Stream output, T value, CancellationToken cancellationToken)
    {
        await JsonSerializer.SerializeAsync(output, value, Json, cancellationToken);
        await output.WriteAsync(NewLine, cancellationToken);
    }

    private static async Task ExecuteAsync(DbConnection connection, DbTransaction transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<object?> ScalarAsync(DbConnection connection, DbTransaction transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken);
    }
}
