using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.Caching.Memory;
using AO.Server.Data;
using AO.Server.Entities;
using AO.Server.Services;

namespace AO.Test.Infrastructure;

/// <summary>
/// Subclase de TelemetryDbContext para pruebas relacionales en memoria con SQLite.
/// Convierte de forma transparente la propiedad JSONB (List&lt;BackgroundWindow&gt;) a texto JSON
/// sin alterar el código de producción del servidor.
/// </summary>
public class SqliteTestTelemetryDbContext : TelemetryDbContext
{
    public SqliteTestTelemetryDbContext(DbContextOptions<TelemetryDbContext> options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var converter = new ValueConverter<List<BackgroundWindow>, string>(
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
            v => string.IsNullOrWhiteSpace(v)
                ? new List<BackgroundWindow>()
                : JsonSerializer.Deserialize<List<BackgroundWindow>>(v, (JsonSerializerOptions?)null) ?? new List<BackgroundWindow>());

        var comparer = new ValueComparer<List<BackgroundWindow>>(
            (c1, c2) => JsonSerializer.Serialize(c1, (JsonSerializerOptions?)null) == JsonSerializer.Serialize(c2, (JsonSerializerOptions?)null),
            c => c == null ? 0 : JsonSerializer.Serialize(c, (JsonSerializerOptions?)null).GetHashCode(),
            c => c == null ? new List<BackgroundWindow>() : JsonSerializer.Deserialize<List<BackgroundWindow>>(JsonSerializer.Serialize(c, (JsonSerializerOptions?)null), (JsonSerializerOptions?)null)!);

        modelBuilder.Entity<TelemetryRecord>()
            .Property(t => t.BackgroundWindows)
            .HasColumnType("TEXT")
            .HasConversion(converter, comparer);
    }
}

/// <summary>
/// Interceptor ADO.NET que adapta la sintaxis de casteo "::float8" de PostgreSQL
/// a SQLite para que las consultas SQL crudas de MetricsAnalyticsService se ejecuten
/// de forma nativa en el banco de pruebas automatizado.
/// </summary>
public sealed class PostgresToSqliteCommandInterceptor : DbCommandInterceptor
{
    private static void NormalizeCommand(DbCommand command)
    {
        if (command.CommandText.Contains("::float8", StringComparison.OrdinalIgnoreCase))
        {
            command.CommandText = command.CommandText.Replace("::float8", string.Empty, StringComparison.OrdinalIgnoreCase);
        }
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        NormalizeCommand(command);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        NormalizeCommand(command);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}

/// <summary>
/// Fixture reutilizable que crea una base de datos relacional SQLite en memoria
/// con soporte para la función escalar jsonb_array_length de PostgreSQL.
/// </summary>
public sealed class SqliteTestDatabase : IDisposable
{
    private readonly SqliteConnection _connection;
    public TelemetryDbContext Context { get; }
    public IMemoryCache Cache { get; }
    public MetricsAnalyticsService AnalyticsService { get; }
    public TelemetryIngestionService IngestionService { get; }

    public SqliteTestDatabase()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        // Emula la función nativa jsonb_array_length de PostgreSQL 17
        _connection.CreateFunction<string?, int>("jsonb_array_length", json =>
        {
            if (string.IsNullOrWhiteSpace(json) || json == "[]") return 0;
            try
            {
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.GetArrayLength() : 0;
            }
            catch
            {
                return 0;
            }
        });

        var options = new DbContextOptionsBuilder<TelemetryDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(new PostgresToSqliteCommandInterceptor())
            .Options;

        Context = new SqliteTestTelemetryDbContext(options);
        Context.Database.EnsureCreated();

        Cache = new MemoryCache(new MemoryCacheOptions());
        AnalyticsService = new MetricsAnalyticsService(Context, Cache);
        IngestionService = new TelemetryIngestionService(Context);
    }

    public void Dispose()
    {
        Cache.Dispose();
        Context.Dispose();
        _connection.Dispose();
    }
}
