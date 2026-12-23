using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace AO.Agent.Capture;

/// <summary>
/// Extractor de dominio/URL bajo demanda para navegadores web (UI Automation + Inferencia de respaldo).
/// Solo consulta el árbol de accesibilidad cuando cambia el par (HWND, WindowTitle) para mantener CPU &lt; 2% (RNF-02).
/// </summary>
public sealed partial class BrowserUrlExtractor
{
    private static readonly FrozenSet<string> SupportedBrowsers = new[]
    {
        "chrome.exe",
        "msedge.exe",
        "brave.exe",
        "firefox.exe",
        "opera.exe",
        "vivaldi.exe"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    // Respaldo instantáneo de sitios educativos y de ocio frecuentes en títulos de pestaña
    private static readonly (string Keyword, string Domain)[] KnownSiteHints =
    [
        ("google classroom", "classroom.google.com"),
        ("classroom", "classroom.google.com"),
        ("documentos de google", "docs.google.com"),
        ("presentaciones de google", "docs.google.com"),
        ("hojas de calculo de google", "docs.google.com"),
        ("hojas de cálculo de google", "docs.google.com"),
        ("google docs", "docs.google.com"),
        ("khan academy", "khanacademy.org"),
        ("duolingo", "duolingo.com"),
        ("canva", "canva.com"),
        ("quizlet", "quizlet.com"),
        ("kahoot", "kahoot.it"),
        ("wordwall", "wordwall.net"),
        ("geogebra", "geogebra.org"),
        ("scratch", "scratch.mit.edu"),
        ("wikipedia", "wikipedia.org"),
        ("github", "github.com"),
        ("gitlab", "gitlab.com"),
        ("stack overflow", "stackoverflow.com"),
        ("stackoverflow", "stackoverflow.com"),
        ("youtube", "youtube.com"),
        ("roblox", "roblox.com"),
        ("poki", "poki.com"),
        ("crazygames", "crazygames.com"),
        ("friv", "friv.com"),
        ("twitch", "twitch.tv"),
        ("kick", "kick.com"),
        ("netflix", "netflix.com"),
        ("disney+", "disneyplus.com"),
        ("crunchyroll", "crunchyroll.com"),
        ("chatgpt", "chatgpt.com"),
        ("claude", "claude.ai"),
        ("tiktok", "tiktok.com"),
        ("instagram", "instagram.com"),
        ("facebook", "facebook.com"),
        ("reddit", "reddit.com"),
        ("discord", "discord.com"),
        ("whatsapp", "web.whatsapp.com"),
        ("omegle", "omegle.com"),
        ("betano", "betano.com"),
        ("bet365", "bet365.com"),
        ("apuesta total", "apuestatotal.com")
    ];

    private IntPtr _lastHwnd = IntPtr.Zero;
    private string _lastWindowTitle = string.Empty;
    private string? _cachedDomainOrUrl;

    /// <summary>
    /// Determina si un nombre de proceso corresponde a un navegador web soportado.
    /// </summary>
    public static bool IsBrowserProcess(string? processName)
    {
        return !string.IsNullOrWhiteSpace(processName) && SupportedBrowsers.Contains(processName.Trim());
    }

    /// <summary>
    /// Extrae la URL o dominio real del navegador activo solo cuando cambia el HWND o el título de ventana.
    /// 1. Intenta leer la barra de direcciones (Omnibox) vía Windows UI Automation acotado.
    /// 2. Si el navegador oculta la barra (ej. pantalla completa F11), usa inferencia por título como respaldo.
    /// </summary>
    public string? ExtractIfBrowser(IntPtr hwnd, string processName, string windowTitle)
    {
        if (!IsBrowserProcess(processName))
        {
            _lastHwnd = IntPtr.Zero;
            _lastWindowTitle = string.Empty;
            _cachedDomainOrUrl = null;
            return null;
        }

        if (hwnd == _lastHwnd && string.Equals(windowTitle, _lastWindowTitle, StringComparison.Ordinal))
        {
            return _cachedDomainOrUrl;
        }

        _lastHwnd = hwnd;
        _lastWindowTitle = windowTitle ?? string.Empty;

        string? uiaUrl = TryExtractUrlViaUiAutomation(hwnd);
        _cachedDomainOrUrl = !string.IsNullOrWhiteSpace(uiaUrl)
            ? uiaUrl
            : InferDomainFromTitle(_lastWindowTitle);

        return _cachedDomainOrUrl;
    }

    /// <summary>
    /// Recorre de forma superficial únicamente la barra superior del navegador (omitiendo ControlType.Document)
    /// para leer el ValuePattern de la barra de direcciones (Omnibox) en &lt; 5 ms sin tocar el DOM web.
    /// </summary>
    private static string? TryExtractUrlViaUiAutomation(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;

        try
        {
            AutomationElement root = AutomationElement.FromHandle(hwnd);
            if (root == null) return null;

            TreeWalker walker = TreeWalker.ControlViewWalker;
            var queue = new Queue<(AutomationElement Element, int Depth)>(32);
            queue.Enqueue((root, 0));

            int visitedNodes = 0;
            const int maxDepth = 8;
            const int maxVisitedNodes = 120;

            while (queue.Count > 0 && visitedNodes < maxVisitedNodes)
            {
                var (current, depth) = queue.Dequeue();
                visitedNodes++;

                ControlType? ctrlType;
                try
                {
                    ctrlType = current.Current.ControlType;
                }
                catch
                {
                    continue;
                }

                // Jamás descender al documento HTML de la página web (evita costo de CPU/RAM)
                if (ctrlType == ControlType.Document)
                {
                    continue;
                }

                if (ctrlType == ControlType.Edit)
                {
                    if (current.TryGetCurrentPattern(ValuePattern.Pattern, out object? patternObj) &&
                        patternObj is ValuePattern valuePattern)
                    {
                        string? rawVal = valuePattern.Current.Value?.Trim();
                        if (LooksLikeBrowserUrlOrDomain(rawVal))
                        {
                            return rawVal;
                        }
                    }
                }

                if (depth >= maxDepth) continue;

                AutomationElement? child = walker.GetFirstChild(current);
                while (child != null)
                {
                    queue.Enqueue((child, depth + 1));
                    child = walker.GetNextSibling(child);
                }
            }
        }
        catch
        {
            // Si la ventana se cerró o UIA no está disponible en ese instante, caer silenciosamente al respaldo por título
        }

        return null;
    }

    private static bool LooksLikeBrowserUrlOrDomain(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || candidate.Contains(' '))
        {
            return false;
        }

        if (candidate.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ExplicitDomainRegex().IsMatch(candidate);
    }

    /// <summary>
    /// Extrae un dominio explícito presente en el título o resuelve pistas de sitios conocidos como respaldo.
    /// </summary>
    public static string? InferDomainFromTitle(string windowTitle)
    {
        if (string.IsNullOrWhiteSpace(windowTitle)) return null;

        Match m = ExplicitDomainRegex().Match(windowTitle);
        if (m.Success)
        {
            return m.Groups[1].Value.ToLowerInvariant();
        }

        string lower = windowTitle.ToLowerInvariant();
        foreach (var (keyword, domain) in KnownSiteHints)
        {
            if (lower.Contains(keyword, StringComparison.Ordinal))
            {
                return domain;
            }
        }

        return null;
    }

    [GeneratedRegex(@"\b((?:[a-zA-Z0-9-]+\.)+(?:com|org|net|edu|gob|gov|io|dev|ai|tv|gg|it|es|pe|mx|co|cl|ar))\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ExplicitDomainRegex();
}
