using System;
using AO.Server.Data;
using AO.Server.Endpoints;
using AO.Server.Hubs;
using AO.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

// 1. Configurar la fuente de datos PostgreSQL habilitando JSON Dinámico
var connectionString = builder.Configuration.GetConnectionString("PostgreSqlConnection");
var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString);
dataSourceBuilder.EnableDynamicJson();
var dataSource = dataSourceBuilder.Build();

builder.Services.AddDbContext<TelemetryDbContext>(options =>
    options.UseNpgsql(dataSource));
builder.Services.AddScoped<AppDbContext>(sp => new AppDbContext(
    sp.GetRequiredService<DbContextOptions<TelemetryDbContext>>()));

// 2. Inyección de dependencias de Servicios y SignalR
builder.Services.AddMemoryCache();
builder.Services.AddSignalR();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<PolicySyncService>();
builder.Services.AddScoped<ITelemetryIngestionService, TelemetryIngestionService>();
builder.Services.AddScoped<IMetricsAnalyticsService, MetricsAnalyticsService>();
builder.Services.AddHostedService<DataRetentionBackgroundService>();

// 3. Habilitar CORS para el Dashboard React (Vite / Vercel / orígenes múltiples) y SignalR
var allowedOrigin = builder.Configuration["AllowedFrontendOrigin"] ?? "http://localhost:5173";
var configuredOrigins = (builder.Configuration["AllowedFrontendOrigins"] ?? "")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var origins = new[] { "http://localhost:5173", "http://localhost:3000", allowedOrigin }
    .Concat(configuredOrigins)
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray();

builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendPolicy", policy =>
        policy.WithOrigins(origins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials());
});

var app = builder.Build();

// 4. Inicializar esquema y datos semilla si la base de datos está accesible
try
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<TelemetryDbContext>();
    await db.Database.EnsureCreatedAsync();
    await AppDbContext.EnsureSeedDataAsync(db);
}
catch (Exception ex)
{
    Console.WriteLine($"[WARN] No se pudo inicializar PostgreSQL en el arranque ({ex.Message}).");
}

// 5. Aplicar Middlewares
app.UseCors("FrontendPolicy");

// 6. Mapeo modular de Endpoints REST y Hub SignalR
app.MapGroup("/api/auth").MapAuthEndpoints();
app.MapGroup("/api/telemetria").MapTelemetriaEndpoints();
app.MapGroup("/api/dispositivos").MapDispositivosEndpoints();
app.MapGroup("/api/dashboard").MapDashboardEndpoints();
app.MapGroup("/api/policies").MapPoliciesEndpoints();
app.MapGroup("/api/grayzone").MapGrayZoneEndpoints();
app.MapGroup("/api/wallet").MapWalletEndpoints();

app.MapHub<ControlHub>("/hubs/control");

app.Run();
