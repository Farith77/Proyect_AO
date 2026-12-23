using System.Collections.Frozen;
using AO.Core.Models;

namespace AO.Core.Policies;

/// <summary>
/// Contexto capturado de la ventana en primer plano para evaluar en el pipeline de 5 niveles (RF-01, RF-03).
/// </summary>
public readonly record struct WindowEvaluationContext(
    string ProcessName,
    string WindowTitle,
    string? UrlOrDomain = null);

/// <summary>
/// Resultado determinista del Pipeline de Evaluación por Especificidad y Precedencia (RN-01).
/// </summary>
public readonly record struct PolicyEvaluationResult(
    ListColor Color,
    EvaluationLevel Level,
    int? MatchedRuleId,
    double LexicalScore,
    bool IsGrayZoneFallback,
    string DiagnosticReason);

/// <summary>
/// Motor de evaluación de políticas en cascada estricta de 5 niveles (Sección 1.2, RN-01, RF-03):
/// Nivel 1 (RED Global) -> Nivel 2 (Regla Compuesta) -> Nivel 3 (Ancla Exacta O(1))
/// -> Nivel 4 (Diccionario Léxico / Naive Bayes) -> Nivel 5 (Fallback YELLOW / Zona Gris).
/// </summary>
public sealed class PolicyEvaluator
{
    // Nivel 1: Vetos RED Globales
    private readonly FrozenDictionary<string, PolicyRule> _redProcesses;
    private readonly FrozenDictionary<string, PolicyRule> _redDomains;
    private readonly PolicyRule[] _redPatternRules;

    // Nivel 2: Reglas Compuestas (Proceso + Patrón de Título/URL) ordenadas por prioridad descendente
    private readonly FrozenDictionary<string, PolicyRule[]> _compoundRulesByProcess;

    // Nivel 3: Anclas Exactas O(1) por Proceso o Dominio
    private readonly FrozenDictionary<string, PolicyRule> _exactProcessRules;
    private readonly FrozenDictionary<string, PolicyRule> _exactDomainRules;

    // Nivel 4: Clasificador Léxico Ponderado / Multinomial Naive Bayes
    private readonly NaiveBayesLexicalClassifier _lexicalClassifier;

    public PolicyEvaluator(
        IEnumerable<PolicyRule>? rules,
        NaiveBayesLexicalClassifier? lexicalClassifier = null)
    {
        _lexicalClassifier = lexicalClassifier ?? new NaiveBayesLexicalClassifier(null);

        var redProcs = new Dictionary<string, PolicyRule>(StringComparer.OrdinalIgnoreCase);
        var redDoms = new Dictionary<string, PolicyRule>(StringComparer.OrdinalIgnoreCase);
        var redPatterns = new List<PolicyRule>();

        var compoundByProc = new Dictionary<string, List<PolicyRule>>(StringComparer.OrdinalIgnoreCase);
        var exactProcs = new Dictionary<string, PolicyRule>(StringComparer.OrdinalIgnoreCase);
        var exactDoms = new Dictionary<string, PolicyRule>(StringComparer.OrdinalIgnoreCase);

        if (rules != null)
        {
            foreach (var rule in rules)
            {
                if (!rule.IsEnabled) continue;

                string? proc = NormalizeProcessName(rule.ProcessName);
                string? pattern = rule.Pattern?.Trim();

                // Nivel 1: Toda regla marcada como RED tiene precedencia absoluta global
                if (rule.Color == ListColor.Red)
                {
                    if (rule.Scope == MatchScope.Process && !string.IsNullOrEmpty(proc))
                    {
                        redProcs[proc] = rule;
                    }
                    else if (rule.Scope == MatchScope.Domain && !string.IsNullOrEmpty(pattern))
                    {
                        string cleanDom = ExtractCleanDomain(pattern);
                        if (!string.IsNullOrEmpty(cleanDom) && !pattern.Contains('*'))
                        {
                            redDoms[cleanDom] = rule;
                        }
                        redPatterns.Add(rule);
                    }
                    else
                    {
                        redPatterns.Add(rule);
                    }
                    continue;
                }

                // Nivel 2: Reglas Compuestas (Proceso + Patrón de Título/URL)
                if (rule.Scope == MatchScope.Compound && !string.IsNullOrEmpty(proc) && !string.IsNullOrEmpty(pattern))
                {
                    if (!compoundByProc.TryGetValue(proc, out var list))
                    {
                        list = [];
                        compoundByProc[proc] = list;
                    }
                    list.Add(rule);
                }
                // Nivel 3: Ancla Exacta por Proceso
                else if (rule.Scope == MatchScope.Process && !string.IsNullOrEmpty(proc))
                {
                    if (!exactProcs.TryGetValue(proc, out var existing) || rule.Priority >= existing.Priority)
                    {
                        exactProcs[proc] = rule;
                    }
                }
                // Nivel 3: Ancla Exacta por Dominio
                else if (rule.Scope == MatchScope.Domain && !string.IsNullOrEmpty(pattern))
                {
                    string cleanDomain = ExtractCleanDomain(pattern);
                    if (!string.IsNullOrEmpty(cleanDomain))
                    {
                        if (!exactDoms.TryGetValue(cleanDomain, out var existing) || rule.Priority >= existing.Priority)
                        {
                            exactDoms[cleanDomain] = rule;
                        }
                    }
                }
            }
        }

        _redProcesses = redProcs.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        _redDomains = redDoms.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        _redPatternRules = [.. redPatterns.OrderByDescending(r => r.Priority).ThenBy(r => r.Id)];

        _compoundRulesByProcess = compoundByProc.ToFrozenDictionary(
            kvp => kvp.Key,
            kvp => kvp.Value.OrderByDescending(r => r.Priority).ThenBy(r => r.Id).ToArray(),
            StringComparer.OrdinalIgnoreCase);

        _exactProcessRules = exactProcs.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        _exactDomainRules = exactDoms.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Evalúa una ventana activa aplicando estrictamente la cascada de 5 niveles (RN-01).
    /// </summary>
    public PolicyEvaluationResult Evaluate(WindowEvaluationContext context)
    {
        string proc = NormalizeProcessName(context.ProcessName) ?? string.Empty;
        string title = context.WindowTitle ?? string.Empty;
        string urlOrDomain = context.UrlOrDomain ?? string.Empty;
        string cleanDomain = ExtractCleanDomain(urlOrDomain);

        // =====================================================================
        // NIVEL 1: Veto de Seguridad (RED Global) — Precedencia Absoluta
        // =====================================================================
        if (!string.IsNullOrEmpty(proc) && _redProcesses.TryGetValue(proc, out PolicyRule? redProcRule))
        {
            return new PolicyEvaluationResult(
                ListColor.Red,
                EvaluationLevel.Level1_GlobalRed,
                redProcRule.Id,
                0,
                IsGrayZoneFallback: false,
                $"Nivel 1 (RED Global): Proceso vetado '{proc}'.");
        }

        if (!string.IsNullOrEmpty(cleanDomain) && TryMatchDomainDictionary(_redDomains, cleanDomain, out PolicyRule? redDomRule))
        {
            return new PolicyEvaluationResult(
                ListColor.Red,
                EvaluationLevel.Level1_GlobalRed,
                redDomRule!.Id,
                0,
                IsGrayZoneFallback: false,
                $"Nivel 1 (RED Global): Dominio vetado '{cleanDomain}'.");
        }

        foreach (var redRule in _redPatternRules)
        {
            bool procMatches = string.IsNullOrWhiteSpace(redRule.ProcessName) ||
                              string.Equals(NormalizeProcessName(redRule.ProcessName), proc, StringComparison.OrdinalIgnoreCase);

            if (procMatches && !string.IsNullOrWhiteSpace(redRule.Pattern) &&
                (MatchesWildcardPattern(title, redRule.Pattern) || MatchesWildcardPattern(urlOrDomain, redRule.Pattern)))
            {
                return new PolicyEvaluationResult(
                    ListColor.Red,
                    EvaluationLevel.Level1_GlobalRed,
                    redRule.Id,
                    0,
                    IsGrayZoneFallback: false,
                    $"Nivel 1 (RED Global): Patrón vetado '{redRule.Pattern}'.");
            }
        }

        // =====================================================================
        // NIVEL 2: Regla Compuesta de Contexto (Proceso + Patrón de Título/URL)
        // =====================================================================
        if (!string.IsNullOrEmpty(proc))
        {
            if (_compoundRulesByProcess.TryGetValue(proc, out PolicyRule[]? compoundRules) &&
                TryMatchCompoundList(compoundRules, proc, title, urlOrDomain, out PolicyEvaluationResult compoundMatch))
            {
                return compoundMatch;
            }

            // Si es un navegador web alternativo (ej. brave.exe, msedge.exe, firefox.exe),
            // heredar también las reglas compuestas de navegador definidas sobre chrome.exe o comodín *.exe
            if (IsCommonWebBrowser(proc) &&
                !string.Equals(proc, "chrome.exe", StringComparison.OrdinalIgnoreCase) &&
                _compoundRulesByProcess.TryGetValue("chrome.exe", out PolicyRule[]? sharedBrowserRules) &&
                TryMatchCompoundList(sharedBrowserRules, proc, title, urlOrDomain, out PolicyEvaluationResult sharedMatch))
            {
                return sharedMatch;
            }
        }

        // =====================================================================
        // NIVEL 3: Ancla Exacta O(1) (Dominio Exacto o Proceso Exacto)
        // =====================================================================
        if (!string.IsNullOrEmpty(cleanDomain) && TryMatchDomainDictionary(_exactDomainRules, cleanDomain, out PolicyRule? domRule))
        {
            return new PolicyEvaluationResult(
                domRule!.Color,
                EvaluationLevel.Level3_ExactAnchor,
                domRule.Id,
                0,
                IsGrayZoneFallback: false,
                $"Nivel 3 (Ancla Exacta Dominio): '{cleanDomain}' -> {domRule.Color}.");
        }

        if (!string.IsNullOrEmpty(proc) && _exactProcessRules.TryGetValue(proc, out PolicyRule? procRule))
        {
            return new PolicyEvaluationResult(
                procRule.Color,
                EvaluationLevel.Level3_ExactAnchor,
                procRule.Id,
                0,
                IsGrayZoneFallback: false,
                $"Nivel 3 (Ancla Exacta Proceso): '{proc}' -> {procRule.Color}.");
        }

        // =====================================================================
        // NIVEL 4: Diccionario Léxico Ponderado / Multinomial Naive Bayes
        // =====================================================================
        LexicalEvaluationResult lexical = _lexicalClassifier.Evaluate(title);
        if (lexical.InferredColor.HasValue)
        {
            return new PolicyEvaluationResult(
                lexical.InferredColor.Value,
                EvaluationLevel.Level4_LexicalInference,
                MatchedRuleId: null,
                lexical.WinningScore,
                IsGrayZoneFallback: false,
                $"Nivel 4 (Inferencia Léxica): Score={lexical.WinningScore:F1} >= Theta={_lexicalClassifier.ThresholdTheta:F1} -> {lexical.InferredColor.Value}.");
        }

        // =====================================================================
        // NIVEL 5: Fallback por Defecto (YELLOW - Zona Gris para Auditoría)
        // =====================================================================
        return new PolicyEvaluationResult(
            ListColor.Yellow,
            EvaluationLevel.Level5_DefaultFallback,
            MatchedRuleId: null,
            lexical.WinningScore,
            IsGrayZoneFallback: true,
            "Nivel 5 (Fallback por Defecto): Recurso no catalogado -> YELLOW (Zona Gris).");
    }

    /// <summary>
    /// Evalúa coincidencia de patrones con comodines '*' (ej. "*github.com*", "*spring*boot*") sin alocaciones de Regex.
    /// </summary>
    public static bool MatchesWildcardPattern(string? input, string? pattern)
    {
        if (string.IsNullOrEmpty(input) || string.IsNullOrWhiteSpace(pattern)) return false;

        ReadOnlySpan<char> patSpan = pattern.AsSpan().Trim();
        if (patSpan.SequenceEqual("*".AsSpan())) return true;

        // Caso más frecuente: *subcadena* o subcadena simple
        string[] parts = pattern.Trim().Split('*', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return true;

        bool startsWithStar = patSpan[0] == '*';
        bool endsWithStar = patSpan[^1] == '*';

        // Si el patrón no contiene comodines '*', igualmente buscamos coincidencia de subcadena insensible a mayúsculas
        if (!startsWithStar && !endsWithStar && parts.Length == 1)
        {
            return input.Contains(parts[0], StringComparison.OrdinalIgnoreCase);
        }

        int currentIndex = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            int foundIndex = input.IndexOf(part, currentIndex, StringComparison.OrdinalIgnoreCase);
            if (foundIndex < 0) return false;

            if (i == 0 && !startsWithStar && foundIndex != 0)
            {
                return false;
            }

            currentIndex = foundIndex + part.Length;
        }

        if (!endsWithStar)
        {
            return input.EndsWith(parts[^1], StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    public static string? NormalizeProcessName(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return null;
        string clean = Path.GetFileName(processName.Trim());
        if (!clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            clean += ".exe";
        }
        return clean.ToLowerInvariant();
    }

    public static string ExtractCleanDomain(string? urlOrDomain)
    {
        if (string.IsNullOrWhiteSpace(urlOrDomain)) return string.Empty;

        string raw = urlOrDomain.Trim().Trim('*').ToLowerInvariant();
        if (Uri.TryCreate(raw.Contains("://", StringComparison.Ordinal) ? raw : $"https://{raw}", UriKind.Absolute, out Uri? uri)
            && !string.IsNullOrEmpty(uri.Host))
        {
            string host = uri.Host;
            return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
        }

        int slashIdx = raw.IndexOf('/');
        if (slashIdx > 0) raw = raw[..slashIdx];
        return raw.StartsWith("www.", StringComparison.Ordinal) ? raw[4..] : raw;
    }

    private static bool TryMatchDomainDictionary(
        FrozenDictionary<string, PolicyRule> domainDict,
        string candidateDomain,
        out PolicyRule? matchedRule)
    {
        if (domainDict.TryGetValue(candidateDomain, out matchedRule))
        {
            return true;
        }

        // Verificar si es subdominio de un dominio registrado (ej. "es.wikipedia.org" -> "wikipedia.org")
        int dotIndex = candidateDomain.IndexOf('.');
        while (dotIndex > 0 && dotIndex < candidateDomain.Length - 1)
        {
            string parentDomain = candidateDomain[(dotIndex + 1)..];
            if (domainDict.TryGetValue(parentDomain, out matchedRule))
            {
                return true;
            }
            dotIndex = candidateDomain.IndexOf('.', dotIndex + 1);
        }

        matchedRule = null;
        return false;
    }

    private static bool TryMatchCompoundList(
        PolicyRule[] rules,
        string activeProcess,
        string title,
        string urlOrDomain,
        out PolicyEvaluationResult result)
    {
        foreach (var rule in rules)
        {
            if (!string.IsNullOrWhiteSpace(rule.Pattern) &&
                (MatchesWildcardPattern(title, rule.Pattern) || MatchesWildcardPattern(urlOrDomain, rule.Pattern)))
            {
                result = new PolicyEvaluationResult(
                    rule.Color,
                    EvaluationLevel.Level2_CompoundRule,
                    rule.Id,
                    0,
                    IsGrayZoneFallback: false,
                    $"Nivel 2 (Regla Compuesta): '{activeProcess}' + '{rule.Pattern}' -> {rule.Color}.");
                return true;
            }
        }

        result = default;
        return false;
    }

    private static bool IsCommonWebBrowser(string normalizedProc) =>
        normalizedProc is "chrome.exe" or "brave.exe" or "msedge.exe" or "firefox.exe" or "opera.exe" or "vivaldi.exe";
}
