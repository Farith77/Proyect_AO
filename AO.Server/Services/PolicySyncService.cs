using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AO.Core.Models;
using AO.Core.Policies;
using AO.Server.Data;
using AO.Server.DTOs.Regulation;
using AO.Server.Entities;
using AO.Server.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace AO.Server.Services;

/// <summary>
/// Servicio central de gestión, simulación y sincronización versionada de Políticas y Vocabulario Léxico Naive Bayes (RF-10, RF-11, RF-12).
/// </summary>
public partial class PolicySyncService
{
    private static int _catalogVersion = 1;
    private readonly TelemetryDbContext _db;
    private readonly IHubContext<ControlHub> _hubContext;

    // Alias comunes que un padre/tutor puede escribir sin conocer el nombre exacto del ejecutable en Windows
    private static readonly Dictionary<string, string> CommonAppAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["word"] = "winword.exe",
        ["microsoft word"] = "winword.exe",
        ["powerpoint"] = "powerpnt.exe",
        ["excel"] = "excel.exe",
        ["vscode"] = "code.exe",
        ["visual studio code"] = "code.exe",
        ["netbeans"] = "netbeans64.exe",
        ["neatbeans"] = "netbeans64.exe",
        ["geogebra"] = "geogebra.exe",
        ["scratch"] = "scratch.exe",
        ["pseint"] = "pseint.exe",
        ["calculadora"] = "calc.exe",
        ["explorador"] = "explorer.exe",
        ["bloc de notas"] = "notepad.exe",
        ["roblox"] = "robloxplayerbeta.exe",
        ["minecraft"] = "javaw.exe",
        ["fortnite"] = "fortniteclient-win64-shipping.exe",
        ["valorant"] = "valorant.exe",
        ["steam"] = "steam.exe",
        ["discord"] = "discord.exe",
        ["epic games"] = "epicgameslauncher.exe"
    };

    public PolicySyncService(TelemetryDbContext db, IHubContext<ControlHub> hubContext)
    {
        _db = db;
        _hubContext = hubContext;
    }

    public static int CurrentCatalogVersion => _catalogVersion;

    public static void BumpVersion() => Interlocked.Increment(ref _catalogVersion);

    /// <summary>
    /// Construye el paquete completo de sincronización para AO.Agent (RF-10).
    /// </summary>
    public async Task<object> BuildSyncPackageForWorkstationAsync(string? macAddress)
    {
        int? familyId = null;
        if (!string.IsNullOrWhiteSpace(macAddress))
        {
            familyId = await _db.Workstations
                .AsNoTracking()
                .Where(w => w.MacAddress == macAddress)
                .Select(w => w.FamilyId)
                .FirstOrDefaultAsync();
        }

        var rulesQuery = _db.PolicyRules.AsNoTracking().Where(r => r.IsEnabled);
        var tokensQuery = _db.LexicalTokens.AsNoTracking();
        if (familyId.HasValue)
        {
            rulesQuery = rulesQuery.Where(r => r.FamilyId == familyId.Value);
            tokensQuery = tokensQuery.Where(t => t.FamilyId == familyId.Value);
        }
        else
        {
            rulesQuery = rulesQuery.Where(r => r.FamilyId == null);
            tokensQuery = tokensQuery.Where(t => t.FamilyId == null);
        }

        var rules = await rulesQuery
            .OrderByDescending(r => r.Priority)
            .ThenBy(r => r.Id)
            .Select(r => r.ToDomainModel())
            .ToListAsync();

        var tokens = await tokensQuery
            .OrderBy(t => t.Id)
            .Select(t => t.ToDomainModel())
            .ToListAsync();

        WalletStateEntity? wallet = null;
        if (!string.IsNullOrWhiteSpace(macAddress))
        {
            wallet = await _db.WalletStates
                .AsNoTracking()
                .FirstOrDefaultAsync(w => w.WorkstationId == macAddress);
        }

        return new
        {
            version = _catalogVersion,
            rules,
            lexical_tokens = tokens,
            wallet_parameters = new
            {
                conversion_rate_r = wallet?.ConversionRateR ?? 0.5,
                penalty_factor_p = wallet?.PenaltyFactorP ?? 2.0,
                max_overdraft_seconds = wallet?.MaxOverdraftSeconds ?? 600.0,
                is_overdraft_enabled_by_tutor = wallet?.IsOverdraftEnabledByTutor ?? true,
                default_daily_minutes = wallet?.DefaultDailyMinutes ?? 20,
                keep_accumulated_time_across_days = wallet?.KeepAccumulatedTimeAcrossDays ?? false
            }
        };
    }

    /// <summary>
    /// Simula en tiempo real cómo clasificará el motor de 5 niveles + Naive Bayes a partir de una entrada unificada ("Omnibox")
    /// o de campos individuales (RF-11).
    /// </summary>
    public async Task<PolicySimulationResponseDto> SimulateEvaluationAsync(PolicySimulationRequestDto request, int? familyId = null)
    {
        var rulesQuery = _db.PolicyRules.AsNoTracking().Where(r => r.IsEnabled);
        var tokensQuery = _db.LexicalTokens.AsNoTracking();
        if (familyId.HasValue)
        {
            rulesQuery = rulesQuery.Where(r => r.FamilyId == familyId.Value);
            tokensQuery = tokensQuery.Where(t => t.FamilyId == familyId.Value);
        }
        else
        {
            rulesQuery = rulesQuery.Where(r => r.FamilyId == null);
            tokensQuery = tokensQuery.Where(t => t.FamilyId == null);
        }

        var rules = await rulesQuery.Select(r => r.ToDomainModel()).ToListAsync();
        var tokens = await tokensQuery.Select(t => t.ToDomainModel()).ToListAsync();

        var classifier = new NaiveBayesLexicalClassifier(tokens, thresholdTheta: 10.0);
        var evaluator = new PolicyEvaluator(rules, classifier);

        var (context, interpretedContext, lexicalInputText) = BuildSmartContext(request);

        PolicyEvaluationResult evalResult = evaluator.Evaluate(context);
        LexicalEvaluationResult lexDetail = classifier.Evaluate(lexicalInputText);

        return new PolicySimulationResponseDto(
            ColorName: evalResult.Color.ToString().ToUpperInvariant(),
            Color: evalResult.Color,
            LevelNumber: (int)evalResult.Level,
            Level: evalResult.Level,
            MatchedRuleId: evalResult.MatchedRuleId,
            LexicalScore: evalResult.LexicalScore,
            IsGrayZoneFallback: evalResult.IsGrayZoneFallback,
            DiagnosticReason: evalResult.DiagnosticReason,
            MatchedLexicalTokens: lexDetail.MatchedTokens,
            InterpretedContext: interpretedContext);
    }

    /// <summary>
    /// Interpreta una entrada libre del Tutor (ejecutable, nombre de app, URL/dominio o título de video/ventana)
    /// para alimentar los 5 niveles del motor de políticas sin obligar al usuario a llenar 3 campos técnicos.
    /// </summary>
    private static (WindowEvaluationContext Context, string InterpretedSummary, string LexicalInput) BuildSmartContext(
        PolicySimulationRequestDto request)
    {
        // Si no se usó el campo unificado Query, respetar los campos clásicos
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            string p = request.ProcessName ?? string.Empty;
            string w = !string.IsNullOrWhiteSpace(request.WindowTitle)
                ? request.WindowTitle
                : Path.GetFileNameWithoutExtension(p);
            return (
                new WindowEvaluationContext(p, w, request.UrlOrDomain),
                $"Proceso='{p}', Título='{w}', Dominio='{request.UrlOrDomain ?? "—"}'",
                w);
        }

        string raw = request.Query.Trim();
        string? detectedProcess = null;
        string? detectedDomain = null;

        // 1. ¿Coincide con un alias común conocido (ej. "word", "roblox", "netbeans", "geogebra")?
        if (CommonAppAliases.TryGetValue(raw, out string? mappedExe))
        {
            detectedProcess = mappedExe;
        }

        // 2. ¿Menciona explícitamente un archivo .exe en el texto?
        if (detectedProcess == null)
        {
            Match exeMatch = ExeTokenRegex().Match(raw);
            if (exeMatch.Success)
            {
                detectedProcess = exeMatch.Groups[1].Value.ToLowerInvariant();
            }
        }

        // 3. ¿Contiene una URL o dominio web (ej. "khanacademy.org", "https://www.tiktok.com/@user")?
        if (raw.Contains("://", StringComparison.Ordinal))
        {
            detectedDomain = PolicyEvaluator.ExtractCleanDomain(raw);
        }
        else
        {
            Match domMatch = DomainTokenRegex().Match(raw);
            if (domMatch.Success)
            {
                detectedDomain = PolicyEvaluator.ExtractCleanDomain(domMatch.Groups[1].Value);
            }
        }

        // 4. Si es una sola palabra sin espacios ni dominio (ej. "steam", "calc", "pseint"), probarla como <palabra>.exe
        //    y de lo contrario simular contenedor navegador (chrome.exe) para habilitar Reglas Compuestas (Nivel 2).
        if (detectedProcess == null)
        {
            if (detectedDomain == null && !raw.Contains(' '))
            {
                detectedProcess = $"{raw.ToLowerInvariant()}.exe";
            }
            else
            {
                detectedProcess = "chrome.exe";
            }
        }

        // El texto completo (limpiando .exe si lo hubiera) pasa también como título para Nivel 2 y Nivel 4 (Naive Bayes)
        string titleForEvaluation = raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? $"{Path.GetFileNameWithoutExtension(raw)} {raw}"
            : raw;

        string summary = detectedDomain != null
            ? $"Dominio detectado: {detectedDomain} | Contenedor: {detectedProcess} | Texto: \"{raw}\""
            : $"Proceso probado: {detectedProcess} | Texto evaluado: \"{raw}\"";

        return (
            new WindowEvaluationContext(detectedProcess, titleForEvaluation, detectedDomain),
            summary,
            titleForEvaluation);
    }

    [GeneratedRegex(@"\b([a-zA-Z0-9._-]+\.exe)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ExeTokenRegex();

    [GeneratedRegex(@"\b((?:[a-zA-Z0-9-]+\.)+(?:com|org|net|edu|gob|gov|pe|es|mx|co|cl|ar|io|gg|tv|it|me|ai)(?:/[^\s]*)?)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DomainTokenRegex();

    /// <summary>
    /// Cataloga un recurso de la Bandeja de Revisión de Zona Gris en 1 clic (RF-12).
    /// </summary>
    public async Task<UnknownResourceEntity?> ClassifyGrayZoneResourceAsync(int unknownResourceId, GrayZoneClassifyRequestDto request, int? familyId = null)
    {
        UnknownResourceEntity? resource = await _db.UnknownResources.FirstOrDefaultAsync(u => u.Id == unknownResourceId);
        if (resource == null) return null;

        resource.IsResolved = true;
        resource.AssignedColor = request.TargetColor;

        if (request.CreateExplicitRule)
        {
            string? pattern = !string.IsNullOrWhiteSpace(request.CustomPattern)
                ? request.CustomPattern.Trim()
                : (request.RuleScope == MatchScope.Process ? null : $"*{resource.WindowTitle.Trim()}*");

            _db.PolicyRules.Add(new PolicyRuleEntity
            {
                Color = request.TargetColor,
                Scope = request.RuleScope,
                ProcessName = PolicyEvaluator.NormalizeProcessName(resource.ProcessName),
                Pattern = pattern,
                Priority = request.RuleScope == MatchScope.Compound ? 50 : 10,
                IsEnabled = true,
                Description = $"Catalogado desde Zona Gris ({resource.ProcessName})",
                UpdatedAtUtc = DateTime.UtcNow,
                FamilyId = familyId
            });
        }

        if (request.TrainNaiveBayesTokens && request.TargetColor != ListColor.Yellow)
        {
            int weight = Math.Clamp(request.TrainingWeight, 1, 100);
            string normalizedTitle = NaiveBayesLexicalClassifier.NormalizeText(resource.WindowTitle, stripSuffixes: true);
            string[] words = normalizedTitle
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(w => w.Length >= 3)
                .Distinct(StringComparer.Ordinal)
                .Take(6)
                .ToArray();

            foreach (string word in words)
            {
                await UpsertAndIncrementTokenWeightAsync(word, 1, request.TargetColor, weight, familyId);
            }

            if (words.Length >= 2)
            {
                string bigram = $"{words[0]} {words[1]}";
                await UpsertAndIncrementTokenWeightAsync(bigram, 2, request.TargetColor, weight + 5, familyId);
            }
        }

        await _db.SaveChangesAsync();
        await NotifyAgentsPolicyChangedAsync();

        return resource;
    }

    public async Task NotifyAgentsPolicyChangedAsync()
    {
        BumpVersion();
        await _hubContext.Clients.Group(ControlHub.AgentsGroup).SendAsync("SyncPoliciesNow");
    }

    private async Task UpsertAndIncrementTokenWeightAsync(string tokenKey, int wordCount, ListColor color, int weight, int? familyId)
    {
        LexicalTokenEntity? tokenEntity = await _db.LexicalTokens
            .FirstOrDefaultAsync(t => t.Token == tokenKey && t.FamilyId == familyId);

        if (tokenEntity == null)
        {
            tokenEntity = new LexicalTokenEntity
            {
                Token = tokenKey,
                WordCount = wordCount,
                UpdatedAtUtc = DateTime.UtcNow,
                FamilyId = familyId
            };
            _db.LexicalTokens.Add(tokenEntity);
        }

        switch (color)
        {
            case ListColor.White:
                tokenEntity.WhiteCount += weight;
                break;
            case ListColor.Black:
                tokenEntity.BlackCount += weight;
                break;
            case ListColor.Red:
                tokenEntity.RedCount += weight;
                break;
        }

        tokenEntity.UpdatedAtUtc = DateTime.UtcNow;
    }
}
