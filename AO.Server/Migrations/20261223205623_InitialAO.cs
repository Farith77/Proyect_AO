using System;
using System.Collections.Generic;
using AO.Server.Entities;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace AO.Server.Migrations
{
    /// <inheritdoc />
    public partial class InitialAO : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DevicePairings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PairingCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    MacAddress = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Hostname = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    StudentProfile = table.Column<string>(type: "text", nullable: true),
                    ApprovedByTutor = table.Column<string>(type: "text", nullable: true),
                    IssuedDeviceToken = table.Column<string>(type: "text", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ApprovedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DevicePairings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LexicalTokens",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Token = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    WordCount = table.Column<int>(type: "integer", nullable: false),
                    WhiteCount = table.Column<int>(type: "integer", nullable: false),
                    BlackCount = table.Column<int>(type: "integer", nullable: false),
                    RedCount = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LexicalTokens", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PolicyRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Color = table.Column<int>(type: "integer", nullable: false),
                    Scope = table.Column<int>(type: "integer", nullable: false),
                    ProcessName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    Pattern = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PolicyRules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "UnknownResources",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WorkstationId = table.Column<string>(type: "text", nullable: false),
                    ProcessName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    WindowTitle = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    TotalSecondsUsed = table.Column<double>(type: "double precision", nullable: false),
                    LastSeenUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsResolved = table.Column<bool>(type: "boolean", nullable: false),
                    AssignedColor = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UnknownResources", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "UserAccounts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Username = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    PasswordHash = table.Column<string>(type: "text", nullable: false),
                    Role = table.Column<string>(type: "text", nullable: false),
                    DisplayName = table.Column<string>(type: "text", nullable: false),
                    Email = table.Column<string>(type: "text", nullable: true),
                    GoogleSubject = table.Column<string>(type: "text", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserAccounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WalletStates",
                columns: table => new
                {
                    WorkstationId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    BalanceSeconds = table.Column<double>(type: "double precision", nullable: false),
                    DefaultDailyMinutes = table.Column<int>(type: "integer", nullable: false),
                    KeepAccumulatedTimeAcrossDays = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ConversionRateR = table.Column<double>(type: "double precision", nullable: false),
                    PenaltyFactorP = table.Column<double>(type: "double precision", nullable: false),
                    MaxOverdraftSeconds = table.Column<double>(type: "double precision", nullable: false),
                    IsOverdraftEnabledByTutor = table.Column<bool>(type: "boolean", nullable: false),
                    LastUpdatedUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WalletStates", x => x.WorkstationId);
                });

            migrationBuilder.CreateTable(
                name: "WalletTransactions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TransactionId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkstationId = table.Column<string>(type: "text", nullable: false),
                    TimestampUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    DeltaSeconds = table.Column<double>(type: "double precision", nullable: false),
                    BalanceAfterSeconds = table.Column<double>(type: "double precision", nullable: false),
                    ProcessName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    WindowTitle = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    AppliedColor = table.Column<int>(type: "integer", nullable: false),
                    AppliedLevel = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WalletTransactions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Workstations",
                columns: table => new
                {
                    MacAddress = table.Column<string>(type: "text", nullable: false),
                    Hostname = table.Column<string>(type: "text", nullable: false),
                    RolAsignado = table.Column<string>(type: "text", nullable: false),
                    DeviceToken = table.Column<string>(type: "text", nullable: true),
                    LinkedByTutor = table.Column<string>(type: "text", nullable: true),
                    LinkedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workstations", x => x.MacAddress);
                });

            migrationBuilder.CreateTable(
                name: "TelemetryRecords",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DeviceTimestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ProcessName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    WindowTitle = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CpuPercentage = table.Column<double>(type: "double precision", nullable: false),
                    RamUsageMb = table.Column<int>(type: "integer", nullable: false),
                    IdleSeconds = table.Column<double>(type: "double precision", nullable: false),
                    EvaluatedColor = table.Column<int>(type: "integer", nullable: false),
                    EvaluatedLevel = table.Column<int>(type: "integer", nullable: false),
                    BackgroundWindows = table.Column<List<BackgroundWindow>>(type: "jsonb", nullable: false),
                    WorkstationId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TelemetryRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TelemetryRecords_Workstations_WorkstationId",
                        column: x => x.WorkstationId,
                        principalTable: "Workstations",
                        principalColumn: "MacAddress",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DevicePairings_PairingCode",
                table: "DevicePairings",
                column: "PairingCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LexicalTokens_Token",
                table: "LexicalTokens",
                column: "Token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PolicyRules_Color_Scope",
                table: "PolicyRules",
                columns: new[] { "Color", "Scope" });

            migrationBuilder.CreateIndex(
                name: "IX_TelemetryRecords_WorkstationId_DeviceTimestamp",
                table: "TelemetryRecords",
                columns: new[] { "WorkstationId", "DeviceTimestamp" });

            migrationBuilder.CreateIndex(
                name: "IX_UnknownResources_WorkstationId_ProcessName_WindowTitle",
                table: "UnknownResources",
                columns: new[] { "WorkstationId", "ProcessName", "WindowTitle" });

            migrationBuilder.CreateIndex(
                name: "IX_UserAccounts_Username",
                table: "UserAccounts",
                column: "Username",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WalletTransactions_TransactionId",
                table: "WalletTransactions",
                column: "TransactionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WalletTransactions_WorkstationId_TimestampUtc",
                table: "WalletTransactions",
                columns: new[] { "WorkstationId", "TimestampUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DevicePairings");

            migrationBuilder.DropTable(
                name: "LexicalTokens");

            migrationBuilder.DropTable(
                name: "PolicyRules");

            migrationBuilder.DropTable(
                name: "TelemetryRecords");

            migrationBuilder.DropTable(
                name: "UnknownResources");

            migrationBuilder.DropTable(
                name: "UserAccounts");

            migrationBuilder.DropTable(
                name: "WalletStates");

            migrationBuilder.DropTable(
                name: "WalletTransactions");

            migrationBuilder.DropTable(
                name: "Workstations");
        }
    }
}
