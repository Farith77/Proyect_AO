using System.Diagnostics;
using AO.Core.Models;
using AO.Core.Policies;
using Xunit;

namespace AO.Test.CoreTests;

public class NaiveBayesLexicalClassifierTests
{
    [Fact(DisplayName = "RF-04 / Sección 1.3: Desambiguación de N-gramas evita falsos positivos ('minecraft java' vs 'java spring boot')")]
    public void Evaluate_NGramDisambiguation_CorrectlyClassifiesAmbiguousTerms()
    {
        var tokens = new List<LexicalToken>
        {
            new() { Id = 1, Token = "java", WordCount = 1, WhiteCount = 12, BlackCount = 4, RedCount = 0 },
            new() { Id = 2, Token = "minecraft java", WordCount = 2, WhiteCount = 0, BlackCount = 20, RedCount = 0 },
            new() { Id = 3, Token = "java spring boot", WordCount = 3, WhiteCount = 25, BlackCount = 0, RedCount = 0 }
        };

        var classifier = new NaiveBayesLexicalClassifier(tokens, thresholdTheta: 10.0);

        // Caso 1: "minecraft java" debe consumir la palabra "java" como bigrama BLACK (20 pts) sin sumar el unigrama WHITE "java"
        var resMinecraft = classifier.Evaluate("Jugando Minecraft Java Edition 1.21 - YouTube - Google Chrome");
        Assert.Equal(ListColor.Black, resMinecraft.InferredColor);
        Assert.Equal(20.0, resMinecraft.BlackScore);
        Assert.Equal(0.0, resMinecraft.WhiteScore);
        Assert.True(resMinecraft.BlackLogProbability > resMinecraft.WhiteLogProbability);

        // Caso 2: "java spring boot" debe evaluarse como trigrama WHITE (25 pts)
        var resSpring = classifier.Evaluate("Microservicios con Java Spring Boot - Mozilla Firefox");
        Assert.Equal(ListColor.White, resSpring.InferredColor);
        Assert.Equal(25.0, resSpring.WhiteScore);
        Assert.Equal(0.0, resSpring.BlackScore);
        Assert.True(resSpring.WhiteLogProbability > resSpring.BlackLogProbability);
    }

    [Fact(DisplayName = "RN-05: Si el puntaje no alcanza Theta o existe empate, retorna null para pasar a Nivel 5 (YELLOW)")]
    public void Evaluate_BelowThresholdOrTie_ReturnsNullForYellowFallback()
    {
        var tokens = new List<LexicalToken>
        {
            new() { Id = 1, Token = "podcast", WordCount = 1, WhiteCount = 6, BlackCount = 4, RedCount = 0 },
            new() { Id = 2, Token = "debate", WordCount = 1, WhiteCount = 12, BlackCount = 12, RedCount = 0 }
        };

        var classifier = new NaiveBayesLexicalClassifier(tokens, thresholdTheta: 10.0);

        // Debajo del umbral Theta = 10
        var lowScore = classifier.Evaluate("Escuchando podcast diario - Google Chrome");
        Assert.Null(lowScore.InferredColor);
        Assert.Equal(6.0, lowScore.WinningScore);

        // Empate exacto en 12 puntos (>= Theta, pero empatado)
        var tieScore = classifier.Evaluate("Debate universitario en vivo - Microsoft Edge");
        Assert.Null(tieScore.InferredColor);
        Assert.Equal(12.0, tieScore.WinningScore);
    }

    [Fact(DisplayName = "RNF-06: Escalabilidad del diccionario (5,000 términos y N-gramas evaluados en < 5 ms)")]
    public void Evaluate_5000TermsDictionary_ExecutesUnder5Milliseconds()
    {
        var tokens = new List<LexicalToken>(capacity: 5000);
        for (int i = 0; i < 4998; i++)
        {
            tokens.Add(new LexicalToken
            {
                Id = i + 1,
                Token = $"termino_sintetico_{i} sub_{i % 50}",
                WordCount = 2,
                WhiteCount = i % 15,
                BlackCount = (i + 5) % 15,
                RedCount = 0
            });
        }

        tokens.Add(new LexicalToken { Id = 4999, Token = "algoritmos estructuras datos", WordCount = 3, WhiteCount = 18 });
        tokens.Add(new LexicalToken { Id = 5000, Token = "gameplay partida clasificatoria", WordCount = 3, BlackCount = 22 });

        var classifier = new NaiveBayesLexicalClassifier(tokens, thresholdTheta: 10.0);

        // Calentamiento JIT
        _ = classifier.Evaluate("Curso de Algoritmos Estructuras Datos en C# - Google Chrome");

        var sw = Stopwatch.StartNew();
        const int runs = 100;
        LexicalEvaluationResult lastResult = default;
        for (int i = 0; i < runs; i++)
        {
            lastResult = classifier.Evaluate("Curso Avanzado de Algoritmos Estructuras Datos en C# - Visual Studio Code");
        }
        sw.Stop();

        double avgMs = sw.Elapsed.TotalMilliseconds / runs;

        Assert.Equal(ListColor.White, lastResult.InferredColor);
        Assert.True(avgMs < 5.0, $"El tiempo medio de evaluación ({avgMs:F4} ms) excedió el límite RNF-06 de 5 ms.");
    }
}
