using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using AO.Core.Models;

namespace AO.Core.Policies;

/// <summary>
/// Resultado detallado de la evaluación léxica e inferencia bayesiana (Nivel 4 - RF-04, RN-05).
/// </summary>
public readonly record struct LexicalEvaluationResult(
    ListColor? InferredColor,
    double WinningScore,
    double WhiteScore,
    double BlackScore,
    double RedScore,
    double WhiteLogProbability,
    double BlackLogProbability,
    double RedLogProbability,
    string NormalizedText,
    IReadOnlyList<string> MatchedTokens);

/// <summary>
/// Clasificador Léxico Ponderado + Multinomial Naive Bayes con desambiguación de N-gramas (1 a 3 palabras)
/// y umbral de decisión configurable Theta (Sección 1.3, RN-05, RF-04, RNF-06).
/// </summary>
public sealed class NaiveBayesLexicalClassifier
{
    private static readonly string[] ContainerSuffixes =
    [
        " - google chrome",
        " - mozilla firefox",
        " - microsoft\u00a0edge",
        " - microsoft edge",
        " - brave",
        " - opera",
        " - vivaldi",
        " - visual studio code",
        " - youtube"
    ];

    private readonly FrozenDictionary<string, LexicalToken> _vocabulary;
    private readonly double _totalWhiteWeight;
    private readonly double _totalBlackWeight;
    private readonly double _totalRedWeight;
    private readonly int _vocabSize;

    /// <summary>
    /// Umbral mínimo de confianza Theta (por defecto 10.0 puntos según RN-05).
    /// </summary>
    public double ThresholdTheta { get; }

    public NaiveBayesLexicalClassifier(IEnumerable<LexicalToken>? tokens, double thresholdTheta = 10.0)
    {
        ThresholdTheta = thresholdTheta > 0 ? thresholdTheta : 10.0;

        var dict = new Dictionary<string, LexicalToken>(StringComparer.Ordinal);
        double whiteSum = 0, blackSum = 0, redSum = 0;

        if (tokens != null)
        {
            foreach (var raw in tokens)
            {
                if (string.IsNullOrWhiteSpace(raw.Token)) continue;

                string normalizedKey = NormalizeText(raw.Token, stripSuffixes: false);
                if (string.IsNullOrEmpty(normalizedKey)) continue;

                var cleanToken = new LexicalToken
                {
                    Id = raw.Id,
                    Token = normalizedKey,
                    WordCount = CountWords(normalizedKey),
                    WhiteCount = Math.Max(0, raw.WhiteCount),
                    BlackCount = Math.Max(0, raw.BlackCount),
                    RedCount = Math.Max(0, raw.RedCount)
                };

                dict[normalizedKey] = cleanToken;
                whiteSum += cleanToken.WhiteCount;
                blackSum += cleanToken.BlackCount;
                redSum += cleanToken.RedCount;
            }
        }

        _vocabulary = dict.ToFrozenDictionary(StringComparer.Ordinal);
        _vocabSize = Math.Max(1, _vocabulary.Count);
        _totalWhiteWeight = whiteSum;
        _totalBlackWeight = blackSum;
        _totalRedWeight = redSum;
    }

    /// <summary>
    /// Evalúa el título de ventana aplicando normalización, extracción greedy de N-gramas (3 -> 2 -> 1 palabras),
    /// cálculo de afinidad ponderada y log-verosimilitud Multinomial Naive Bayes con suavizado de Laplace.
    /// </summary>
    public LexicalEvaluationResult Evaluate(string? windowTitle)
    {
        if (string.IsNullOrWhiteSpace(windowTitle) || _vocabulary.Count == 0)
        {
            return new LexicalEvaluationResult(null, 0, 0, 0, 0, 0, 0, 0, string.Empty, []);
        }

        string normalized = NormalizeText(windowTitle, stripSuffixes: true);
        if (string.IsNullOrEmpty(normalized))
        {
            return new LexicalEvaluationResult(null, 0, 0, 0, 0, 0, 0, 0, string.Empty, []);
        }

        string[] words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return new LexicalEvaluationResult(null, 0, 0, 0, 0, 0, 0, 0, normalized, []);
        }

        // Desambiguación Greedy: buscamos primero 3-gramas, luego 2-gramas y finalmente 1-gramas,
        // marcando las palabras consumidas para que unigramas ambiguos (ej. "java") no contaminen frases compuestas.
        bool[] consumed = new bool[words.Length];
        var matchedTokens = new List<LexicalToken>(capacity: Math.Min(words.Length, 16));
        var matchedStrings = new List<string>(capacity: Math.Min(words.Length, 16));

        for (int n = 3; n >= 1; n--)
        {
            if (words.Length < n) continue;

            for (int i = 0; i <= words.Length - n; i++)
            {
                if (IsRangeConsumed(consumed, i, n)) continue;

                string candidate = BuildNGram(words, i, n);
                if (_vocabulary.TryGetValue(candidate, out LexicalToken? lexToken))
                {
                    MarkRangeConsumed(consumed, i, n);
                    matchedTokens.Add(lexToken);
                    matchedStrings.Add(candidate);
                }
            }
        }

        if (matchedTokens.Count == 0)
        {
            return new LexicalEvaluationResult(null, 0, 0, 0, 0, 0, 0, 0, normalized, []);
        }

        // Multinomial Naive Bayes con suavizado de Laplace (alpha = 1.0) + Acumuladores de Afinidad (RN-05)
        const double alpha = 1.0;
        double totalAll = Math.Max(1.0, _totalWhiteWeight + _totalBlackWeight + _totalRedWeight);

        double logProbWhite = Math.Log((_totalWhiteWeight + alpha) / (totalAll + 3 * alpha));
        double logProbBlack = Math.Log((_totalBlackWeight + alpha) / (totalAll + 3 * alpha));
        double logProbRed = Math.Log((_totalRedWeight + alpha) / (totalAll + 3 * alpha));

        double denomWhite = _totalWhiteWeight + alpha * _vocabSize;
        double denomBlack = _totalBlackWeight + alpha * _vocabSize;
        double denomRed = _totalRedWeight + alpha * _vocabSize;

        double scoreWhite = 0, scoreBlack = 0, scoreRed = 0;

        foreach (var token in matchedTokens)
        {
            scoreWhite += token.WhiteCount;
            scoreBlack += token.BlackCount;
            scoreRed += token.RedCount;

            logProbWhite += Math.Log((token.WhiteCount + alpha) / denomWhite);
            logProbBlack += Math.Log((token.BlackCount + alpha) / denomBlack);
            logProbRed += Math.Log((token.RedCount + alpha) / denomRed);
        }

        // Selección de clase ganadora: max(S) >= Theta sin empate en el puntaje máximo (Sección 1.3 y RN-05)
        double maxScore = Math.Max(scoreWhite, Math.Max(scoreBlack, scoreRed));
        if (maxScore < ThresholdTheta)
        {
            return new LexicalEvaluationResult(
                null, maxScore, scoreWhite, scoreBlack, scoreRed,
                logProbWhite, logProbBlack, logProbRed, normalized, matchedStrings);
        }

        int winnersAtMax = 0;
        if (Math.Abs(scoreWhite - maxScore) < 1e-6) winnersAtMax++;
        if (Math.Abs(scoreBlack - maxScore) < 1e-6) winnersAtMax++;
        if (Math.Abs(scoreRed - maxScore) < 1e-6) winnersAtMax++;

        // Si hay empate en el puntaje máximo, pasa al Nivel 5 (Fallback YELLOW) según Sección 1.3
        if (winnersAtMax > 1)
        {
            return new LexicalEvaluationResult(
                null, maxScore, scoreWhite, scoreBlack, scoreRed,
                logProbWhite, logProbBlack, logProbRed, normalized, matchedStrings);
        }

        ListColor winner = scoreRed >= scoreWhite && scoreRed >= scoreBlack
            ? ListColor.Red
            : (scoreWhite > scoreBlack ? ListColor.White : ListColor.Black);

        return new LexicalEvaluationResult(
            winner, maxScore, scoreWhite, scoreBlack, scoreRed,
            logProbWhite, logProbBlack, logProbRed, normalized, matchedStrings);
    }

    /// <summary>
    /// Normaliza un título de ventana eliminando sufijos de contenedor, convirtiendo a minúsculas,
    /// removiendo acentos/diacríticos y reemplazando caracteres especiales por espacios simples.
    /// </summary>
    public static string NormalizeText(string? input, bool stripSuffixes = true)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        string lower = input.Trim().ToLowerInvariant();

        if (stripSuffixes)
        {
            bool stripped;
            do
            {
                stripped = false;
                foreach (string suffix in ContainerSuffixes)
                {
                    if (lower.EndsWith(suffix, StringComparison.Ordinal))
                    {
                        lower = lower[..^suffix.Length].TrimEnd();
                        stripped = true;
                        break;
                    }
                }
            } while (stripped);
        }

        string decomposed = lower.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        bool lastWasSpace = true;

        for (int i = 0; i < decomposed.Length; i++)
        {
            char c = decomposed[i];
            UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);

            if (cat == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(c) || c == '#' || c == '+')
            {
                sb.Append(c);
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                sb.Append(' ');
                lastWasSpace = true;
            }
        }

        if (sb.Length > 0 && sb[^1] == ' ')
        {
            sb.Length--;
        }

        return sb.ToString();
    }

    private static bool IsRangeConsumed(bool[] consumed, int start, int length)
    {
        for (int i = 0; i < length; i++)
        {
            if (consumed[start + i]) return true;
        }
        return false;
    }

    private static void MarkRangeConsumed(bool[] consumed, int start, int length)
    {
        for (int i = 0; i < length; i++)
        {
            consumed[start + i] = true;
        }
    }

    private static string BuildNGram(string[] words, int start, int length)
    {
        return length switch
        {
            1 => words[start],
            2 => string.Concat(words[start], " ", words[start + 1]),
            3 => string.Concat(words[start], " ", words[start + 1], " ", words[start + 2]),
            _ => string.Join(' ', words, start, length)
        };
    }

    private static int CountWords(string normalizedToken)
    {
        int spaces = 0;
        for (int i = 0; i < normalizedToken.Length; i++)
        {
            if (normalizedToken[i] == ' ') spaces++;
        }
        return spaces + 1;
    }
}
