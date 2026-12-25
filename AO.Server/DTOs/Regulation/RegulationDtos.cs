using System;
using System.Collections.Generic;
using AO.Core.Models;

namespace AO.Server.DTOs.Regulation;

// =========================================================================
// 1. Autenticaci��n y Control de Roles (RF-13)
// =========================================================================

public record LoginRequestDto(string Email, string Password);

public record RegisterRequestDto(string Email, string Password);

public record GoogleLoginRequestDto(string Credential);

public record AuthResponseDto(
    string Token,
    string Username,
    string Role,
    string DisplayName,
    DateTime ExpiresAtUtc,
    int? FamilyId = null,
    string? FamilyRole = null,
    string? FamilyName = null);

public record FamilyInviteCreateResponseDto(string Code, DateTime ExpiresAtUtc);
public record FamilyJoinRequestDto(string Code);
public record FamilyMemberDto(int Id, string Username, string DisplayName, string? Email, string? FamilyRole, bool IsCurrentUser);
public record FamilyInfoDto(int Id, string Name, string MyRole, bool CanManageMembers, List<FamilyMemberDto> Members);

// =========================================================================
// 2. Pol��ticas, Diccionario LǸxico Naive Bayes y Simulador (RF-11)
// =========================================================================

public record PolicyRuleUpsertDto(
    ListColor Color,
    MatchScope Scope,
    string? ProcessName,
    string? Pattern,
    int Priority = 10,
    bool IsEnabled = true,
    string? Description = null);

public record LexicalTokenUpsertDto(
    string Token,
    int WhiteCount,
    int BlackCount,
    int RedCount);

public record PolicySimulationRequestDto(
    string? Query = null,
    string? ProcessName = null,
    string? WindowTitle = null,
    string? UrlOrDomain = null);

public record PolicySimulationResponseDto(
    string ColorName,
    ListColor Color,
    int LevelNumber,
    EvaluationLevel Level,
    int? MatchedRuleId,
    double LexicalScore,
    bool IsGrayZoneFallback,
    string DiagnosticReason,
    IReadOnlyList<string> MatchedLexicalTokens,
    string InterpretedContext = "");

// =========================================================================
// 3. Bandeja de Revisi��n de Zona Gris en 1 Clic (RF-12)
// =========================================================================

public record GrayZoneClassifyRequestDto(
    ListColor TargetColor,
    bool CreateExplicitRule = true,
    MatchScope RuleScope = MatchScope.Compound,
    string? CustomPattern = null,
    bool TrainNaiveBayesTokens = true,
    int TrainingWeight = 15);

// =========================================================================
// 4. Billetera de Tiempo y Econom��a Conductual (RF-06, RF-13)
// =========================================================================

public record WalletParametersUpdateDto(
    double ConversionRateR,
    double PenaltyFactorP,
    double MaxOverdraftSeconds,
    bool IsOverdraftEnabledByTutor,
    int DefaultDailyMinutes = 20,
    bool KeepAccumulatedTimeAcrossDays = false);

public record ForceUnlockRequestDto(
    double GrantedSeconds = 900.0,
    string Reason = "Desbloqueo remoto de emergencia del Tutor");

public record WalletHistoryPointDto(
    string Time,
    DateTime TimestampUtc,
    string Type,
    double DeltaSeconds,
    double BalanceAfterSeconds,
    string ProcessName,
    string WindowTitle,
    string Color);

public record ColorUsageDistributionDto(
    string Color,
    double TimeSpentMinutes,
    double Percentage);

// =========================================================================
// 5. Vinculación de Equipos (Device Code Flow inverso - RFC 8628)
// =========================================================================

public record DevicePairRequestDto(
    string MacAddress,
    string? Hostname = null);

public record DevicePairApproveDto(
    string Code,
    string StudentProfile);
