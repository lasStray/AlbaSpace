using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using AlbaSpace.Models;

namespace AlbaSpace.Services;

public partial class DatabaseService
{
    private sealed class ChatTokenCountRow
    {
        public int ChatId { get; set; }
        public int TokenCount { get; set; }
    }

    private readonly string _connectionString;
    private readonly string _dbPath;

    public DatabaseService()
    {
        SqlMapper.AddTypeHandler(new DateTimeHandler());

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var folder = Path.Combine(appData, "AlbaSpace");
        Directory.CreateDirectory(folder);

        _dbPath = Path.Combine(folder, "app.db");
        _connectionString = $"Data Source={_dbPath}";
    }

    public string GetDbPath() => _dbPath;

    private async Task<SqliteConnection> OpenConnectionAsync()
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();
        await connection.ExecuteAsync("PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;");
        return connection;
    }

    private class DateTimeHandler : SqlMapper.TypeHandler<DateTime>
    {
        public override void SetValue(IDbDataParameter parameter, DateTime value)
            => parameter.Value = value.ToString("O");

        public override DateTime Parse(object value)
            => DateTime.Parse((string)value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    }
}
