using AO.Core.Models;
using AO.Core.Policies;
using Xunit;

namespace AO.Test.CoreTests;

public class PolicyEvaluatorTests
{
    private static PolicyEvaluator CreateSampleEvaluator()
    {
        var rules = new List<PolicyRule>
        {
            // Nivel 1: RED Global
            new() { Id = 1, Color = ListColor.Red, Scope = MatchScope.Domain, Pattern = "casino-apuestas.com" },
            new() { Id = 2, Color = ListColor.Red, Scope = MatchScope.Compound, ProcessName = "chrome.exe", Pattern = "*porn*" },
            new() { Id = 3, Color = ListColor.Red, Scope = MatchScope.Process, ProcessName = "cheatengine.exe" },

            // Nivel 2: Reglas Compuestas
            new() { Id = 10, Color = ListColor.White, Scope = MatchScope.Compound, ProcessName = "chrome.exe", Pattern = "*github.com*", Priority = 10 },
            new() { Id = 11, Color = ListColor.Black, Scope = MatchScope.Compound, ProcessName = "chrome.exe", Pattern = "*twitch.tv*", Priority = 10 },

            // Nivel 3: Anclas Exactas O(1)
            new() { Id = 20, Color = ListColor.White, Scope = MatchScope.Process, ProcessName = "Code.exe" },
            new() { Id = 21, Color = ListColor.Black, Scope = MatchScope.Process, ProcessName = "Steam.exe" },
            new() { Id = 22, Color = ListColor.Yellow, Scope = MatchScope.Process, ProcessName = "explorer.exe" },
            new() { Id = 23, Color = ListColor.White, Scope = MatchScope.Domain, Pattern = "wikipedia.org" }
        };

        var tokens = new List<LexicalToken>
        {
            new() { Id = 1, Token = "java spring boot", WordCount = 3, WhiteCount = 15, BlackCount = 0, RedCount = 0 },
            new() { Id = 2, Token = "minecraft java", WordCount = 2, WhiteCount = 0, BlackCount = 18, RedCount = 0 },
            new() { Id = 3, Token = "tutorial c#", WordCount = 2, WhiteCount = 12, BlackCount = 0, RedCount = 0 }
        };

        var classifier = new NaiveBayesLexicalClassifier(tokens, thresholdTheta: 10.0);
        return new PolicyEvaluator(rules, classifier);
    }

    [Fact(DisplayName = "RN-01.1: Nivel 1 (RED Global) prevalece sobre reglas WHITE compuestas o exactas")]
    public void Evaluate_Level1GlobalRed_OverridesAllOtherLevels()
    {
        var evaluator = CreateSampleEvaluator();

        // Aunque el proceso sea Code.exe (WHITE en Nivel 3) o tenga github.com (WHITE en Nivel 2),
        // un dominio RED o proceso RED debe bloquearse en Nivel 1.
        var resDomain = evaluator.Evaluate(new WindowEvaluationContext(
            ProcessName: "chrome.exe",
            WindowTitle: "github.com - Google Chrome",
            UrlOrDomain: "https://sub.casino-apuestas.com/ruleta"));

        Assert.Equal(ListColor.Red, resDomain.Color);
        Assert.Equal(EvaluationLevel.Level1_GlobalRed, resDomain.Level);
        Assert.Equal(1, resDomain.MatchedRuleId);

        var resProc = evaluator.Evaluate(new WindowEvaluationContext(
            ProcessName: "CheatEngine.exe",
            WindowTitle: "Tutorial C# - Documentación"));

        Assert.Equal(ListColor.Red, resProc.Color);
        Assert.Equal(EvaluationLevel.Level1_GlobalRed, resProc.Level);
        Assert.Equal(3, resProc.MatchedRuleId);
    }

    [Fact(DisplayName = "RN-01.2: Nivel 2 (Regla Compuesta) diferencia pestañas WHITE y BLACK dentro del mismo navegador")]
    public void Evaluate_Level2CompoundRule_DifferentiatesBrowserTabs()
    {
        var evaluator = CreateSampleEvaluator();

        var githubTab = evaluator.Evaluate(new WindowEvaluationContext(
            ProcessName: "chrome.exe",
            WindowTitle: "Pull Requests · github.com/proyecto - Google Chrome"));

        var twitchTab = evaluator.Evaluate(new WindowEvaluationContext(
            ProcessName: "chrome.exe",
            WindowTitle: "Torneo en vivo - twitch.tv - Google Chrome"));

        Assert.Equal(ListColor.White, githubTab.Color);
        Assert.Equal(EvaluationLevel.Level2_CompoundRule, githubTab.Level);

        Assert.Equal(ListColor.Black, twitchTab.Color);
        Assert.Equal(EvaluationLevel.Level2_CompoundRule, twitchTab.Level);
    }

    [Fact(DisplayName = "RN-01.3: Nivel 3 (Ancla Exacta O(1)) resuelve procesos dedicados y subdominios")]
    public void Evaluate_Level3ExactAnchor_MatchesProcessAndSubdomain()
    {
        var evaluator = CreateSampleEvaluator();

        var vsCode = evaluator.Evaluate(new WindowEvaluationContext("Code.exe", "Program.cs - Proyecto_AO"));
        var steam = evaluator.Evaluate(new WindowEvaluationContext("steam.exe", "Biblioteca de Juegos"));
        var explorer = evaluator.Evaluate(new WindowEvaluationContext("explorer.exe", "Descargas"));
        var wiki = evaluator.Evaluate(new WindowEvaluationContext("msedge.exe", "Teoría de Control", "https://es.wikipedia.org/wiki/Control"));

        Assert.Equal(ListColor.White, vsCode.Color);
        Assert.Equal(EvaluationLevel.Level3_ExactAnchor, vsCode.Level);

        Assert.Equal(ListColor.Black, steam.Color);
        Assert.Equal(EvaluationLevel.Level3_ExactAnchor, steam.Level);

        Assert.Equal(ListColor.Yellow, explorer.Color);
        Assert.Equal(EvaluationLevel.Level3_ExactAnchor, explorer.Level);

        Assert.Equal(ListColor.White, wiki.Color);
        Assert.Equal(EvaluationLevel.Level3_ExactAnchor, wiki.Level);
    }

    [Fact(DisplayName = "RN-01.4 y RN-01.5: Nivel 4 (Inferencia Léxica) y Nivel 5 (Fallback YELLOW Zona Gris)")]
    public void Evaluate_Level4LexicalAndLevel5Fallback()
    {
        var evaluator = CreateSampleEvaluator();

        // Nivel 4: Resuelto por N-grama del diccionario léxico
        var springVideo = evaluator.Evaluate(new WindowEvaluationContext(
            ProcessName: "chrome.exe",
            WindowTitle: "Curso de Java Spring Boot desde cero - YouTube - Google Chrome"));

        Assert.Equal(ListColor.White, springVideo.Color);
        Assert.Equal(EvaluationLevel.Level4_LexicalInference, springVideo.Level);
        Assert.False(springVideo.IsGrayZoneFallback);

        // Nivel 5: Aplicación o pestaña desconocida que no supera Theta -> Fallback YELLOW (Zona Gris)
        var unknownApp = evaluator.Evaluate(new WindowEvaluationContext(
            ProcessName: "Obsidian.exe",
            WindowTitle: "Notas de arquitectura de software"));

        Assert.Equal(ListColor.Yellow, unknownApp.Color);
        Assert.Equal(EvaluationLevel.Level5_DefaultFallback, unknownApp.Level);
        Assert.True(unknownApp.IsGrayZoneFallback);
    }
}
