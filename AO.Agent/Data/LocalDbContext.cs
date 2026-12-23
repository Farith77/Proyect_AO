using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;
using AO.Core.Models;
using Microsoft.Data.Sqlite;

namespace AO.Agent.Data;

/// <summary>
/// Gestor de persistencia local SQLite en modo WAL (RNF-04, RNF-05, RF-05, RF-10, RF-12).
/// Almacena políticas, vocabulario léxico Naive Bayes, estado y transacciones de la billetera,
/// bandeja local de Zona Gris (Fallback YELLOW) y cola de telemetría.
/// </summary>
public class LocalDbContext
{
    public static string DatabaseFilePath { get; }
    private static readonly string ConnectionString;
    private static readonly object DbLock = new();

    static LocalDbContext()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string folderPath = Path.Combine(appData, "AutorreguladorOcio");

        if (!Directory.Exists(folderPath))
        {
            Directory.CreateDirectory(folderPath);
        }

        DatabaseFilePath = Path.Combine(folderPath, "ao_agent_local.db");
        ConnectionString = $"Data Source={DatabaseFilePath};Mode=ReadWriteCreate;Cache=Shared";
    }

    private static SqliteConnection OpenWalConnection()
    {
        var connection = new SqliteConnection(ConnectionString);
        connection.Open();

        // RNF-05: Operar en modo WAL (Write-Ahead Logging) para evitar corrupción ante apagados abruptos
        using var pragmaCmd = connection.CreateCommand();
        pragmaCmd.CommandText = @"
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            PRAGMA busy_timeout = 3000;";
        pragmaCmd.ExecuteNonQuery();

        return connection;
    }

    /// <summary>
    /// Inicializa el esquema de 6 tablas locales en modo WAL y siembra reglas/vocabulario base si está vacío (RNF-04).
    /// </summary>
    public static void InicializarBaseDatos()
    {
        lock (DbLock)
        {
            using var connection = OpenWalConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"
                -- 1. Catálogo local de Políticas (Nivel 1, 2 y 3)
                CREATE TABLE IF NOT EXISTS Local_Policies (
                    Id INTEGER PRIMARY KEY,
                    Color INTEGER NOT NULL,
                    Scope INTEGER NOT NULL,
                    ProcessName TEXT,
                    Pattern TEXT,
                    Priority INTEGER NOT NULL DEFAULT 0,
                    IsEnabled INTEGER NOT NULL DEFAULT 1,
                    Description TEXT
                );

                -- 2. Diccionario Léxico Ponderado / Multinomial Naive Bayes (Nivel 4)
                CREATE TABLE IF NOT EXISTS Local_Lexical_Tokens (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Token TEXT NOT NULL UNIQUE,
                    WordCount INTEGER NOT NULL DEFAULT 1,
                    WhiteCount INTEGER NOT NULL DEFAULT 0,
                    BlackCount INTEGER NOT NULL DEFAULT 0,
                    RedCount INTEGER NOT NULL DEFAULT 0
                );

                -- 3. Estado Persistente de la Billetera de Tiempo (Fila única Id = 1)
                CREATE TABLE IF NOT EXISTS Local_Wallet_State (
                    Id INTEGER PRIMARY KEY CHECK (Id = 1),
                    BalanceSeconds REAL NOT NULL DEFAULT 1200.0,
                    DefaultDailyMinutes INTEGER NOT NULL DEFAULT 20,
                    KeepAccumulatedTimeAcrossDays INTEGER NOT NULL DEFAULT 0,
                    Status INTEGER NOT NULL DEFAULT 2,
                    ConversionRateR REAL NOT NULL DEFAULT 0.5,
                    PenaltyFactorP REAL NOT NULL DEFAULT 2.0,
                    MaxOverdraftSeconds REAL NOT NULL DEFAULT 600.0,
                    MaxBalanceSeconds REAL NOT NULL DEFAULT 14400.0,
                    AfkThresholdSeconds REAL NOT NULL DEFAULT 60.0,
                    AlertThresholdSeconds REAL NOT NULL DEFAULT 300.0,
                    IsOverdraftEnabledByTutor INTEGER NOT NULL DEFAULT 1,
                    IsOverdraftActiveByStudent INTEGER NOT NULL DEFAULT 0,
                    LastDailyResetDate TEXT NOT NULL,
                    LastUpdatedUtc TEXT NOT NULL
                );

                -- 4. Transacciones de Billetera con Guid único para sincronización idempotente (RF-05, RF-10)
                CREATE TABLE IF NOT EXISTS Local_Wallet_Transactions (
                    TransactionId TEXT PRIMARY KEY,
                    TimestampUtc TEXT NOT NULL,
                    Type INTEGER NOT NULL,
                    DeltaSeconds REAL NOT NULL,
                    BalanceAfterSeconds REAL NOT NULL,
                    ProcessName TEXT NOT NULL,
                    WindowTitle TEXT NOT NULL,
                    AppliedColor INTEGER NOT NULL,
                    AppliedLevel INTEGER NOT NULL,
                    IsSynced INTEGER NOT NULL DEFAULT 0
                );

                -- 5. Recursos desconocidos de Zona Gris / Nivel 5 Fallback YELLOW (RF-12)
                CREATE TABLE IF NOT EXISTS Local_Unknown_Resources (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ProcessName TEXT NOT NULL,
                    WindowTitle TEXT NOT NULL,
                    TotalSecondsUsed REAL NOT NULL DEFAULT 0.0,
                    LastSeenUtc TEXT NOT NULL,
                    IsSynced INTEGER NOT NULL DEFAULT 0,
                    UNIQUE(ProcessName, WindowTitle)
                );

                -- 6. Registro de Telemetría de Actividad (RF-10)
                CREATE TABLE IF NOT EXISTS Local_Telemetry_Log (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Timestamp TEXT NOT NULL,
                    ProcessName TEXT NOT NULL,
                    WindowTitle TEXT,
                    EvaluatedColor INTEGER NOT NULL DEFAULT 1,
                    EvaluatedLevel INTEGER NOT NULL DEFAULT 5,
                    CpuUsage REAL NOT NULL DEFAULT 0.0,
                    RamUsageMB INTEGER NOT NULL DEFAULT 0,
                    IdleSeconds REAL NOT NULL DEFAULT 0.0,
                    BackgroundWindows TEXT DEFAULT '[]',
                    IsSynced INTEGER NOT NULL DEFAULT 0
                );

                -- 7. Credencial de vinculación del equipo (Device Code Flow inverso)
                CREATE TABLE IF NOT EXISTS Local_Device_Auth (
                    Id INTEGER PRIMARY KEY CHECK (Id = 1),
                    DeviceToken TEXT,
                    PairingCode TEXT,
                    StudentProfile TEXT,
                    PairedAtUtc TEXT
                );";
            command.ExecuteNonQuery();

            TryAddMissingTelemetryColumns(connection);
            EnsureSeedWalletState(connection);
            EnsureSeedPolicies(connection);
            EnsureSeedLexicalTokens(connection);
        }
    }

    private static void TryAddMissingTelemetryColumns(SqliteConnection connection)
    {
        string[] migrations =
        [
            "ALTER TABLE Local_Telemetry_Log ADD COLUMN BackgroundWindows TEXT DEFAULT '[]';",
            "ALTER TABLE Local_Telemetry_Log ADD COLUMN EvaluatedColor INTEGER NOT NULL DEFAULT 1;",
            "ALTER TABLE Local_Telemetry_Log ADD COLUMN EvaluatedLevel INTEGER NOT NULL DEFAULT 5;",
            "ALTER TABLE Local_Wallet_State ADD COLUMN DefaultDailyMinutes INTEGER NOT NULL DEFAULT 20;",
            "ALTER TABLE Local_Wallet_State ADD COLUMN KeepAccumulatedTimeAcrossDays INTEGER NOT NULL DEFAULT 0;"
        ];

        foreach (string sql in migrations)
        {
            try
            {
                using var alterCmd = connection.CreateCommand();
                alterCmd.CommandText = sql;
                alterCmd.ExecuteNonQuery();
            }
            catch (SqliteException)
            {
                // Columna ya existe
            }
        }
    }

    private static void EnsureSeedWalletState(SqliteConnection connection)
    {
        using var checkCmd = connection.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM Local_Wallet_State WHERE Id = 1;";
        long count = Convert.ToInt64(checkCmd.ExecuteScalar());
        if (count > 0) return;

        using var insertCmd = connection.CreateCommand();
        insertCmd.CommandText = @"
            INSERT INTO Local_Wallet_State
            (Id, BalanceSeconds, DefaultDailyMinutes, KeepAccumulatedTimeAcrossDays, Status, ConversionRateR, PenaltyFactorP,
             MaxOverdraftSeconds, MaxBalanceSeconds, AfkThresholdSeconds, AlertThresholdSeconds,
             IsOverdraftEnabledByTutor, IsOverdraftActiveByStudent, LastDailyResetDate, LastUpdatedUtc)
            VALUES
            (1, 1200.0, 20, 0, 2, 0.5, 2.0, 600.0, 14400.0, 60.0, 300.0, 1, 0, $resetDate, $nowUtc);";
        insertCmd.Parameters.AddWithValue("$resetDate", DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        insertCmd.Parameters.AddWithValue("$nowUtc", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        insertCmd.ExecuteNonQuery();
    }

    private static void EnsureSeedPolicies(SqliteConnection connection)
    {
        using var checkCmd = connection.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM Local_Policies;";
        if (Convert.ToInt64(checkCmd.ExecuteScalar()) > 0) return;

        var seeds = new List<PolicyRule>
        {
            // Nivel 1: RED Global (Seguridad Infantil y Adolescente)
            new() { Id = 1, Color = ListColor.Red, Scope = MatchScope.Process, ProcessName = "cheatengine.exe", Priority = 100, Description = "Herramienta de trucos / evasión" },
            new() { Id = 2, Color = ListColor.Red, Scope = MatchScope.Domain, Pattern = "pornhub.com", Priority = 100, Description = "Sitio adulto vetado" },
            new() { Id = 3, Color = ListColor.Red, Scope = MatchScope.Domain, Pattern = "omegle.com", Priority = 100, Description = "Videochat anónimo riesgoso" },
            new() { Id = 4, Color = ListColor.Red, Scope = MatchScope.Domain, Pattern = "betano.com", Priority = 100, Description = "Sitio de apuestas vetado" },

            // Nivel 2: Reglas Compuestas en Navegadores (Primaria y Secundaria)
            new() { Id = 10, Color = ListColor.White, Scope = MatchScope.Compound, ProcessName = "chrome.exe", Pattern = "*classroom.google.com*", Priority = 50, Description = "Google Classroom en Chrome" },
            new() { Id = 11, Color = ListColor.White, Scope = MatchScope.Compound, ProcessName = "msedge.exe", Pattern = "*classroom.google.com*", Priority = 50, Description = "Google Classroom en Edge" },
            new() { Id = 12, Color = ListColor.White, Scope = MatchScope.Compound, ProcessName = "chrome.exe", Pattern = "*khanacademy.org*", Priority = 50, Description = "Khan Academy en Chrome" },
            new() { Id = 13, Color = ListColor.Black, Scope = MatchScope.Compound, ProcessName = "chrome.exe", Pattern = "*roblox.com*", Priority = 50, Description = "Roblox en Chrome" },
            new() { Id = 14, Color = ListColor.Black, Scope = MatchScope.Compound, ProcessName = "chrome.exe", Pattern = "*tiktok.com*", Priority = 50, Description = "TikTok en Chrome" },
            new() { Id = 15, Color = ListColor.Black, Scope = MatchScope.Compound, ProcessName = "chrome.exe", Pattern = "*twitch.tv*", Priority = 50, Description = "Twitch en Chrome" },
            new() { Id = 16, Color = ListColor.Black, Scope = MatchScope.Compound, ProcessName = "chrome.exe", Pattern = "*netflix.com*", Priority = 50, Description = "Netflix en Chrome" },

            // Nivel 3: Anclas Exactas O(1) Escolares (10–17 años)
            new() { Id = 20, Color = ListColor.White, Scope = MatchScope.Process, ProcessName = "winword.exe", Priority = 10, Description = "Microsoft Word" },
            new() { Id = 21, Color = ListColor.White, Scope = MatchScope.Process, ProcessName = "powerpnt.exe", Priority = 10, Description = "Microsoft PowerPoint" },
            new() { Id = 22, Color = ListColor.White, Scope = MatchScope.Process, ProcessName = "excel.exe", Priority = 10, Description = "Microsoft Excel" },
            new() { Id = 23, Color = ListColor.White, Scope = MatchScope.Process, ProcessName = "geogebra.exe", Priority = 10, Description = "GeoGebra" },
            new() { Id = 24, Color = ListColor.White, Scope = MatchScope.Process, ProcessName = "scratch.exe", Priority = 10, Description = "Scratch" },
            new() { Id = 25, Color = ListColor.White, Scope = MatchScope.Process, ProcessName = "pseint.exe", Priority = 10, Description = "PSeInt" },
            new() { Id = 26, Color = ListColor.White, Scope = MatchScope.Domain, Pattern = "classroom.google.com", Priority = 10, Description = "Google Classroom" },
            new() { Id = 27, Color = ListColor.White, Scope = MatchScope.Domain, Pattern = "khanacademy.org", Priority = 10, Description = "Khan Academy" },
            new() { Id = 28, Color = ListColor.White, Scope = MatchScope.Domain, Pattern = "wikipedia.org", Priority = 10, Description = "Wikipedia" },
            new() { Id = 29, Color = ListColor.White, Scope = MatchScope.Domain, Pattern = "canva.com", Priority = 10, Description = "Canva Escolar" },

            new() { Id = 30, Color = ListColor.Yellow, Scope = MatchScope.Process, ProcessName = "explorer.exe", Priority = 10, Description = "Explorador de Windows" },
            new() { Id = 31, Color = ListColor.Yellow, Scope = MatchScope.Process, ProcessName = "calc.exe", Priority = 10, Description = "Calculadora" },
            new() { Id = 32, Color = ListColor.Yellow, Scope = MatchScope.Process, ProcessName = "notepad.exe", Priority = 10, Description = "Bloc de notas" },

            new() { Id = 40, Color = ListColor.Black, Scope = MatchScope.Process, ProcessName = "robloxplayerbeta.exe", Priority = 10, Description = "Roblox" },
            new() { Id = 41, Color = ListColor.Black, Scope = MatchScope.Process, ProcessName = "javaw.exe", Priority = 10, Description = "Minecraft" },
            new() { Id = 42, Color = ListColor.Black, Scope = MatchScope.Process, ProcessName = "fortniteclient-win64-shipping.exe", Priority = 10, Description = "Fortnite" },
            new() { Id = 43, Color = ListColor.Black, Scope = MatchScope.Process, ProcessName = "steam.exe", Priority = 10, Description = "Steam" },
            new() { Id = 44, Color = ListColor.Black, Scope = MatchScope.Domain, Pattern = "roblox.com", Priority = 10, Description = "Roblox Web" },
            new() { Id = 45, Color = ListColor.Black, Scope = MatchScope.Domain, Pattern = "poki.com", Priority = 10, Description = "Juegos Poki" },
            new() { Id = 46, Color = ListColor.Black, Scope = MatchScope.Domain, Pattern = "tiktok.com", Priority = 10, Description = "TikTok" },
            new() { Id = 47, Color = ListColor.Black, Scope = MatchScope.Domain, Pattern = "twitch.tv", Priority = 10, Description = "Twitch" },
            new() { Id = 48, Color = ListColor.Black, Scope = MatchScope.Domain, Pattern = "netflix.com", Priority = 10, Description = "Netflix" }
        };

        using var tx = connection.BeginTransaction();
        foreach (var r in seeds)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO Local_Policies (Id, Color, Scope, ProcessName, Pattern, Priority, IsEnabled, Description)
                VALUES ($id, $color, $scope, $proc, $pat, $prio, $enabled, $desc);";
            cmd.Parameters.AddWithValue("$id", r.Id);
            cmd.Parameters.AddWithValue("$color", (int)r.Color);
            cmd.Parameters.AddWithValue("$scope", (int)r.Scope);
            cmd.Parameters.AddWithValue("$proc", (object?)r.ProcessName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$pat", (object?)r.Pattern ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$prio", r.Priority);
            cmd.Parameters.AddWithValue("$enabled", r.IsEnabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$desc", (object?)r.Description ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static void EnsureSeedLexicalTokens(SqliteConnection connection)
    {
        using var checkCmd = connection.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(*) FROM Local_Lexical_Tokens;";
        if (Convert.ToInt64(checkCmd.ExecuteScalar()) > 0) return;

        var seeds = new (string Token, int Words, int White, int Black, int Red)[]
        {
            ("historia del peru", 3, 24, 0, 0),
            ("ciencias naturales", 2, 20, 0, 0),
            ("comprension lectora", 2, 20, 0, 0),
            ("razonamiento matematico", 2, 22, 0, 0),
            ("tarea escolar", 2, 18, 0, 0),
            ("google classroom", 2, 22, 0, 0),
            ("classroom", 1, 20, 0, 0),
            ("khan academy", 2, 22, 0, 0),
            ("matematicas", 1, 16, 0, 0),
            ("fracciones", 1, 16, 0, 0),
            ("ecuaciones", 1, 16, 0, 0),
            ("geogebra", 1, 20, 0, 0),
            ("scratch", 1, 18, 0, 0),
            ("duolingo", 1, 18, 0, 0),
            ("roblox", 1, 0, 24, 0),
            ("blox fruits", 2, 0, 25, 0),
            ("free fire", 2, 0, 25, 0),
            ("brawl stars", 2, 0, 25, 0),
            ("minecraft", 1, 0, 22, 0),
            ("fortnite", 1, 0, 24, 0),
            ("gameplay", 1, 0, 18, 0),
            ("poki", 1, 0, 20, 0),
            ("casino online", 2, 0, 0, 30),
            ("apuestas deportivas", 2, 0, 0, 30)
        };

        using var tx = connection.BeginTransaction();
        foreach (var s in seeds)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO Local_Lexical_Tokens (Token, WordCount, WhiteCount, BlackCount, RedCount)
                VALUES ($tok, $wc, $w, $b, $r);";
            cmd.Parameters.AddWithValue("$tok", s.Token);
            cmd.Parameters.AddWithValue("$wc", s.Words);
            cmd.Parameters.AddWithValue("$w", s.White);
            cmd.Parameters.AddWithValue("$b", s.Black);
            cmd.Parameters.AddWithValue("$r", s.Red);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    // =========================================================================
    // LECTURA Y ACTUALIZACIÓN DE POLÍTICAS Y DICCIONARIO (RF-03, RF-04, RF-10)
    // =========================================================================

    public static List<PolicyRule> ObtenerPoliticasLocales()
    {
        lock (DbLock)
        {
            var list = new List<PolicyRule>();
            using var conn = OpenWalConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, Color, Scope, ProcessName, Pattern, Priority, IsEnabled, Description FROM Local_Policies WHERE IsEnabled = 1;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new PolicyRule
                {
                    Id = reader.GetInt32(0),
                    Color = (ListColor)reader.GetInt32(1),
                    Scope = (MatchScope)reader.GetInt32(2),
                    ProcessName = reader.IsDBNull(3) ? null : reader.GetString(3),
                    Pattern = reader.IsDBNull(4) ? null : reader.GetString(4),
                    Priority = reader.GetInt32(5),
                    IsEnabled = reader.GetInt32(6) != 0,
                    Description = reader.IsDBNull(7) ? null : reader.GetString(7)
                });
            }
            return list;
        }
    }

    public static List<LexicalToken> ObtenerTokensLexicosLocales()
    {
        lock (DbLock)
        {
            var list = new List<LexicalToken>();
            using var conn = OpenWalConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Id, Token, WordCount, WhiteCount, BlackCount, RedCount FROM Local_Lexical_Tokens;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new LexicalToken
                {
                    Id = reader.GetInt32(0),
                    Token = reader.GetString(1),
                    WordCount = reader.GetInt32(2),
                    WhiteCount = reader.GetInt32(3),
                    BlackCount = reader.GetInt32(4),
                    RedCount = reader.GetInt32(5)
                });
            }
            return list;
        }
    }

    public static void ReemplazarCatalogoPoliticasYTokens(
        IEnumerable<PolicyRule>? newRules,
        IEnumerable<LexicalToken>? newTokens)
    {
        lock (DbLock)
        {
            using var conn = OpenWalConnection();
            using var tx = conn.BeginTransaction();

            if (newRules != null)
            {
                using (var clearRules = conn.CreateCommand())
                {
                    clearRules.CommandText = "DELETE FROM Local_Policies;";
                    clearRules.ExecuteNonQuery();
                }

                foreach (var r in newRules)
                {
                    using var ins = conn.CreateCommand();
                    ins.CommandText = @"
                        INSERT INTO Local_Policies (Id, Color, Scope, ProcessName, Pattern, Priority, IsEnabled, Description)
                        VALUES ($id, $color, $scope, $proc, $pat, $prio, $enabled, $desc);";
                    ins.Parameters.AddWithValue("$id", r.Id);
                    ins.Parameters.AddWithValue("$color", (int)r.Color);
                    ins.Parameters.AddWithValue("$scope", (int)r.Scope);
                    ins.Parameters.AddWithValue("$proc", (object?)r.ProcessName ?? DBNull.Value);
                    ins.Parameters.AddWithValue("$pat", (object?)r.Pattern ?? DBNull.Value);
                    ins.Parameters.AddWithValue("$prio", r.Priority);
                    ins.Parameters.AddWithValue("$enabled", r.IsEnabled ? 1 : 0);
                    ins.Parameters.AddWithValue("$desc", (object?)r.Description ?? DBNull.Value);
                    ins.ExecuteNonQuery();
                }
            }

            if (newTokens != null)
            {
                using (var clearTokens = conn.CreateCommand())
                {
                    clearTokens.CommandText = "DELETE FROM Local_Lexical_Tokens;";
                    clearTokens.ExecuteNonQuery();
                }

                foreach (var t in newTokens)
                {
                    using var ins = conn.CreateCommand();
                    ins.CommandText = @"
                        INSERT OR REPLACE INTO Local_Lexical_Tokens (Token, WordCount, WhiteCount, BlackCount, RedCount)
                        VALUES ($tok, $wc, $w, $b, $r);";
                    ins.Parameters.AddWithValue("$tok", t.Token);
                    ins.Parameters.AddWithValue("$wc", t.GetEffectiveWordCount());
                    ins.Parameters.AddWithValue("$w", t.WhiteCount);
                    ins.Parameters.AddWithValue("$b", t.BlackCount);
                    ins.Parameters.AddWithValue("$r", t.RedCount);
                    ins.ExecuteNonQuery();
                }
            }

            tx.Commit();
        }
    }

    // =========================================================================
    // BILLETERA DE TIEMPO Y TRANSACCIONES ATÓMICAS (RF-05)
    // =========================================================================

    public static WalletState CargarEstadoBilletera()
    {
        lock (DbLock)
        {
            using var conn = OpenWalConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT BalanceSeconds, Status, ConversionRateR, PenaltyFactorP, MaxOverdraftSeconds, MaxBalanceSeconds,
                       AfkThresholdSeconds, AlertThresholdSeconds, IsOverdraftEnabledByTutor, IsOverdraftActiveByStudent,
                       LastDailyResetDate, LastUpdatedUtc, DefaultDailyMinutes, KeepAccumulatedTimeAcrossDays
                FROM Local_Wallet_State WHERE Id = 1;";

            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                DateOnly.TryParse(reader.GetString(10), CultureInfo.InvariantCulture, out DateOnly resetDate);
                DateTime.TryParse(reader.GetString(11), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime lastUtc);

                return new WalletState
                {
                    BalanceSeconds = reader.GetDouble(0),
                    Status = (WalletStatus)reader.GetInt32(1),
                    ConversionRateR = reader.GetDouble(2),
                    PenaltyFactorP = reader.GetDouble(3),
                    MaxOverdraftSeconds = reader.GetDouble(4),
                    MaxBalanceSeconds = reader.GetDouble(5),
                    AfkThresholdSeconds = reader.GetDouble(6),
                    AlertThresholdSeconds = reader.GetDouble(7),
                    IsOverdraftEnabledByTutor = reader.GetInt32(8) != 0,
                    IsOverdraftActiveByStudent = reader.GetInt32(9) != 0,
                    LastDailyResetDate = resetDate == default ? DateOnly.FromDateTime(DateTime.Now) : resetDate,
                    LastUpdatedUtc = lastUtc == default ? DateTime.UtcNow : lastUtc,
                    DefaultDailyMinutes = reader.IsDBNull(12) ? 20 : Math.Max(1, reader.GetInt32(12)),
                    KeepAccumulatedTimeAcrossDays = !reader.IsDBNull(13) && reader.GetInt32(13) != 0
                };
            }

            return new WalletState();
        }
    }

    /// <summary>
    /// Persiste atómicamente el estado de la billetera, la transacción generada (si existe)
    /// y la acumulación de Zona Gris (si el recurso fue Nivel 5 Fallback YELLOW) en una sola transacción SQLite (RF-05, RF-12).
    /// </summary>
    public static void PersistirCicloRegulacion(
        WalletState state,
        WalletTransaction? transaction,
        bool isGrayZoneResource = false,
        string? processName = null,
        string? windowTitle = null,
        double elapsedSeconds = 0.0)
    {
        lock (DbLock)
        {
            using var conn = OpenWalConnection();
            using var dbTx = conn.BeginTransaction();

            using (var updateState = conn.CreateCommand())
            {
                updateState.CommandText = @"
                    UPDATE Local_Wallet_State
                    SET BalanceSeconds = $bal,
                        DefaultDailyMinutes = $dailyMin,
                        KeepAccumulatedTimeAcrossDays = $keepAcc,
                        Status = $status,
                        ConversionRateR = $r,
                        PenaltyFactorP = $p,
                        MaxOverdraftSeconds = $maxOd,
                        MaxBalanceSeconds = $maxBal,
                        AfkThresholdSeconds = $afk,
                        AlertThresholdSeconds = $alert,
                        IsOverdraftEnabledByTutor = $odTutor,
                        IsOverdraftActiveByStudent = $odStudent,
                        LastDailyResetDate = $resetDate,
                        LastUpdatedUtc = $nowUtc
                    WHERE Id = 1;";

                updateState.Parameters.AddWithValue("$bal", state.BalanceSeconds);
                updateState.Parameters.AddWithValue("$dailyMin", Math.Max(1, state.DefaultDailyMinutes));
                updateState.Parameters.AddWithValue("$keepAcc", state.KeepAccumulatedTimeAcrossDays ? 1 : 0);
                updateState.Parameters.AddWithValue("$status", (int)state.Status);
                updateState.Parameters.AddWithValue("$r", state.ConversionRateR);
                updateState.Parameters.AddWithValue("$p", state.PenaltyFactorP);
                updateState.Parameters.AddWithValue("$maxOd", state.MaxOverdraftSeconds);
                updateState.Parameters.AddWithValue("$maxBal", state.MaxBalanceSeconds);
                updateState.Parameters.AddWithValue("$afk", state.AfkThresholdSeconds);
                updateState.Parameters.AddWithValue("$alert", state.AlertThresholdSeconds);
                updateState.Parameters.AddWithValue("$odTutor", state.IsOverdraftEnabledByTutor ? 1 : 0);
                updateState.Parameters.AddWithValue("$odStudent", state.IsOverdraftActiveByStudent ? 1 : 0);
                updateState.Parameters.AddWithValue("$resetDate", state.LastDailyResetDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                updateState.Parameters.AddWithValue("$nowUtc", state.LastUpdatedUtc.ToString("O", CultureInfo.InvariantCulture));
                updateState.ExecuteNonQuery();
            }

            if (transaction != null)
            {
                using var insTx = conn.CreateCommand();
                insTx.CommandText = @"
                    INSERT OR IGNORE INTO Local_Wallet_Transactions
                    (TransactionId, TimestampUtc, Type, DeltaSeconds, BalanceAfterSeconds, ProcessName, WindowTitle, AppliedColor, AppliedLevel, IsSynced)
                    VALUES ($id, $ts, $type, $delta, $after, $proc, $title, $color, $level, 0);";
                insTx.Parameters.AddWithValue("$id", transaction.TransactionId.ToString("D"));
                insTx.Parameters.AddWithValue("$ts", transaction.TimestampUtc.ToString("O", CultureInfo.InvariantCulture));
                insTx.Parameters.AddWithValue("$type", (int)transaction.Type);
                insTx.Parameters.AddWithValue("$delta", transaction.DeltaSeconds);
                insTx.Parameters.AddWithValue("$after", transaction.BalanceAfterSeconds);
                insTx.Parameters.AddWithValue("$proc", transaction.ProcessName ?? string.Empty);
                insTx.Parameters.AddWithValue("$title", transaction.WindowTitle ?? string.Empty);
                insTx.Parameters.AddWithValue("$color", (int)transaction.AppliedColor);
                insTx.Parameters.AddWithValue("$level", (int)transaction.AppliedLevel);
                insTx.ExecuteNonQuery();
            }

            if (isGrayZoneResource && !string.IsNullOrWhiteSpace(processName) && !string.IsNullOrWhiteSpace(windowTitle) && elapsedSeconds > 0)
            {
                using var upsertGray = conn.CreateCommand();
                upsertGray.CommandText = @"
                    INSERT INTO Local_Unknown_Resources (ProcessName, WindowTitle, TotalSecondsUsed, LastSeenUtc, IsSynced)
                    VALUES ($proc, $title, $sec, $now, 0)
                    ON CONFLICT(ProcessName, WindowTitle) DO UPDATE SET
                        TotalSecondsUsed = Local_Unknown_Resources.TotalSecondsUsed + $sec,
                        LastSeenUtc = $now,
                        IsSynced = 0;";
                upsertGray.Parameters.AddWithValue("$proc", processName);
                upsertGray.Parameters.AddWithValue("$title", windowTitle);
                upsertGray.Parameters.AddWithValue("$sec", elapsedSeconds);
                upsertGray.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                upsertGray.ExecuteNonQuery();
            }

            dbTx.Commit();
        }
    }

    public static List<WalletTransaction> ObtenerTransaccionesNoSincronizadas(int limit = 200)
    {
        lock (DbLock)
        {
            var list = new List<WalletTransaction>();
            using var conn = OpenWalConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT TransactionId, TimestampUtc, Type, DeltaSeconds, BalanceAfterSeconds, ProcessName, WindowTitle, AppliedColor, AppliedLevel
                FROM Local_Wallet_Transactions
                WHERE IsSynced = 0
                ORDER BY TimestampUtc ASC
                LIMIT $lim;";
            cmd.Parameters.AddWithValue("$lim", limit);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                Guid.TryParse(reader.GetString(0), out Guid txId);
                DateTime.TryParse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime ts);

                list.Add(new WalletTransaction
                {
                    TransactionId = txId,
                    TimestampUtc = ts,
                    Type = (TransactionType)reader.GetInt32(2),
                    DeltaSeconds = reader.GetDouble(3),
                    BalanceAfterSeconds = reader.GetDouble(4),
                    ProcessName = reader.GetString(5),
                    WindowTitle = reader.GetString(6),
                    AppliedColor = (ListColor)reader.GetInt32(7),
                    AppliedLevel = (EvaluationLevel)reader.GetInt32(8)
                });
            }
            return list;
        }
    }

    public static void MarcarTransaccionesComoSincronizadas(IEnumerable<Guid> transactionIds)
    {
        lock (DbLock)
        {
            using var conn = OpenWalConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Local_Wallet_Transactions SET IsSynced = 1 WHERE TransactionId = $id;";
            var idParam = cmd.Parameters.Add("$id", SqliteType.Text);

            foreach (Guid id in transactionIds)
            {
                idParam.Value = id.ToString("D");
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public static List<UnknownResourceItemDto> ObtenerRecursosZonaGrisNoSincronizados()
    {
        lock (DbLock)
        {
            var list = new List<UnknownResourceItemDto>();
            using var conn = OpenWalConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT Id, ProcessName, WindowTitle, TotalSecondsUsed, LastSeenUtc
                FROM Local_Unknown_Resources
                WHERE IsSynced = 0;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new UnknownResourceItemDto
                {
                    Id = reader.GetInt32(0),
                    process_name = reader.GetString(1),
                    window_title = reader.GetString(2),
                    total_seconds_used = reader.GetDouble(3),
                    last_seen_utc = reader.GetString(4)
                });
            }
            return list;
        }
    }

    public static void MarcarRecursosZonaGrisComoSincronizados(IEnumerable<int> ids)
    {
        lock (DbLock)
        {
            using var conn = OpenWalConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE Local_Unknown_Resources SET IsSynced = 1 WHERE Id = $id;";
            var pId = cmd.Parameters.Add("$id", SqliteType.Integer);
            foreach (int id in ids)
            {
                pId.Value = id;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // =========================================================================
    // TELEMETRÍA DE ACTIVIDAD (RF-10 + Compatibilidad con pruebas existentes)
    // =========================================================================

    public static void GuardarTelemetriaRegulada(
        string ventanaActiva,
        string ejecutableName,
        ListColor colorEvaluado,
        EvaluationLevel nivelEvaluado,
        double segundosInactivo)
    {
        GuardarTelemetria(
            ventanaActiva,
            ejecutableName,
            cpuUsage: 0.0,
            memoriaTotal: 0,
            segundosInactivo: segundosInactivo,
            backgroundWindowsJson: "[]",
            evaluatedColor: colorEvaluado,
            evaluatedLevel: nivelEvaluado);
    }

    public static void GuardarTelemetria(
        string ventanaActiva,
        string ejecutableName,
        double cpuUsage,
        long memoriaTotal,
        double segundosInactivo,
        string backgroundWindowsJson,
        ListColor evaluatedColor = ListColor.Yellow,
        EvaluationLevel evaluatedLevel = EvaluationLevel.Level5_DefaultFallback)
    {
        try
        {
            lock (DbLock)
            {
                using var connection = OpenWalConnection();
                using var command = connection.CreateCommand();
                command.CommandText = @"
                    INSERT INTO Local_Telemetry_Log 
                    (Timestamp, ProcessName, WindowTitle, EvaluatedColor, EvaluatedLevel, CpuUsage, RamUsageMB, IdleSeconds, BackgroundWindows, IsSynced)
                    VALUES 
                    ($timestamp, $processName, $windowTitle, $color, $level, $cpuUsage, $ramUsageMB, $idleSeconds, $backgroundWindows, 0);";

                command.Parameters.AddWithValue("$timestamp", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("$processName", ejecutableName ?? string.Empty);
                command.Parameters.AddWithValue("$windowTitle", string.IsNullOrEmpty(ventanaActiva) ? DBNull.Value : ventanaActiva);
                command.Parameters.AddWithValue("$color", (int)evaluatedColor);
                command.Parameters.AddWithValue("$level", (int)evaluatedLevel);
                command.Parameters.AddWithValue("$cpuUsage", cpuUsage);
                command.Parameters.AddWithValue("$ramUsageMB", memoriaTotal);
                command.Parameters.AddWithValue("$idleSeconds", segundosInactivo);
                command.Parameters.AddWithValue("$backgroundWindows", string.IsNullOrEmpty(backgroundWindowsJson) ? "[]" : backgroundWindowsJson);

                command.ExecuteNonQuery();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] [ERROR SQLITE] {ex.Message}");
        }
    }

    public static List<TelemetryItemDto> ObtenerTelemetriaNoSincronizada(int limit = 500)
    {
        lock (DbLock)
        {
            var lista = new List<TelemetryItemDto>();
            using var connection = OpenWalConnection();
            using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT Id, Timestamp, ProcessName, WindowTitle, CpuUsage, RamUsageMB, IdleSeconds, BackgroundWindows, EvaluatedColor, EvaluatedLevel
                FROM Local_Telemetry_Log
                WHERE IsSynced = 0
                LIMIT $lim;";
            command.Parameters.AddWithValue("$lim", limit);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                lista.Add(new TelemetryItemDto
                {
                    Id = reader.GetInt32(0),
                    timestamp = reader.GetString(1),
                    process_name = reader.GetString(2),
                    window_title = reader.IsDBNull(3) ? "" : reader.GetString(3),
                    cpu_percentage = reader.GetDouble(4),
                    ram_usage_mb = reader.GetInt32(5),
                    idle_seconds = reader.GetDouble(6),
                    background_windows = reader.IsDBNull(7) ? "[]" : reader.GetString(7),
                    evaluated_color = reader.IsDBNull(8) ? (int)ListColor.Yellow : reader.GetInt32(8),
                    evaluated_level = reader.IsDBNull(9) ? (int)EvaluationLevel.Level5_DefaultFallback : reader.GetInt32(9)
                });
            }
            return lista;
        }
    }

    public static void MarcarComoSincronizados(List<int> ids)
    {
        if (ids == null || ids.Count == 0) return;

        lock (DbLock)
        {
            using var connection = OpenWalConnection();
            using (var transaction = connection.BeginTransaction())
            {
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE Local_Telemetry_Log SET IsSynced = 1 WHERE Id = $id;";
                var idParam = command.Parameters.Add("$id", SqliteType.Integer);

                foreach (var id in ids)
                {
                    idParam.Value = id;
                    command.ExecuteNonQuery();
                }
                transaction.Commit();
            }

            try
            {
                using var purgeCommand = connection.CreateCommand();
                purgeCommand.CommandText = @"
                    DELETE FROM Local_Telemetry_Log WHERE IsSynced = 1 AND datetime(Timestamp) <= datetime('now', '-3 days');
                    DELETE FROM Local_Wallet_Transactions WHERE IsSynced = 1 AND datetime(TimestampUtc) <= datetime('now', '-7 days');";
                purgeCommand.ExecuteNonQuery();
            }
            catch
            {
                // Ignorar error de purga
            }
        }
    }

    // =========================================================================
    // VINCULACIÓN DE DISPOSITIVO (Device Code Flow inverso - RFC 8628)
    // =========================================================================

    public static (string? DeviceToken, string? PairingCode, string? StudentProfile) ObtenerEstadoVinculacion()
    {
        lock (DbLock)
        {
            using var conn = OpenWalConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT DeviceToken, PairingCode, StudentProfile FROM Local_Device_Auth WHERE Id = 1;";
            using var reader = cmd.ExecuteReader();
            if (reader.Read())
            {
                return (
                    reader.IsDBNull(0) ? null : reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2));
            }
            return (null, null, null);
        }
    }

    public static string? ObtenerDeviceToken() => ObtenerEstadoVinculacion().DeviceToken;

    public static void GuardarCodigoPendiente(string pairingCode)
    {
        lock (DbLock)
        {
            using var conn = OpenWalConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO Local_Device_Auth (Id, PairingCode)
                VALUES (1, $code)
                ON CONFLICT(Id) DO UPDATE SET PairingCode = $code;";
            cmd.Parameters.AddWithValue("$code", pairingCode);
            cmd.ExecuteNonQuery();
        }
    }

    public static void GuardarDeviceToken(string deviceToken, string studentProfile)
    {
        lock (DbLock)
        {
            using var conn = OpenWalConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO Local_Device_Auth (Id, DeviceToken, PairingCode, StudentProfile, PairedAtUtc)
                VALUES (1, $token, NULL, $profile, $now)
                ON CONFLICT(Id) DO UPDATE SET
                    DeviceToken = $token,
                    PairingCode = NULL,
                    StudentProfile = $profile,
                    PairedAtUtc = $now;";
            cmd.Parameters.AddWithValue("$token", deviceToken);
            cmd.Parameters.AddWithValue("$profile", studentProfile ?? "Estudiante");
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
        }
    }

    public static void LimpiarDeviceToken()
    {
        lock (DbLock)
        {
            using var conn = OpenWalConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM Local_Device_Auth WHERE Id = 1;";
            cmd.ExecuteNonQuery();
        }
    }
}

public class TelemetryItemDto
{
    [JsonIgnore]
    public int Id { get; set; }
    public string timestamp { get; set; } = "";
    public string process_name { get; set; } = "";
    public string window_title { get; set; } = "";
    public double cpu_percentage { get; set; }
    public int ram_usage_mb { get; set; }
    public double idle_seconds { get; set; }
    public string background_windows { get; set; } = "[]";
    public int evaluated_color { get; set; }
    public int evaluated_level { get; set; }
}

public class UnknownResourceItemDto
{
    [JsonIgnore]
    public int Id { get; set; }
    public string process_name { get; set; } = "";
    public string window_title { get; set; } = "";
    public double total_seconds_used { get; set; }
    public string last_seen_utc { get; set; } = "";
}
