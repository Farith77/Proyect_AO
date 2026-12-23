namespace AO.Core.Models;

/// <summary>
/// Representa un token o N-grama (1 a 3 palabras) del diccionario léxico ponderado,
/// almacenando conteos/pesos de afinidad por categoría para el clasificador Multinomial Naive Bayes (RF-04, RN-05).
/// </summary>
public class LexicalToken
{
    public int Id { get; set; }

    /// <summary>
    /// Término o frase compuesta normalizada en minúsculas (ej. "java", "minecraft java", "java spring boot").
    /// </summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>
    /// Cantidad de palabras del término (1 = unigrama, 2 = bigrama, 3 = trigrama).
    /// </summary>
    public int WordCount { get; set; } = 1;

    /// <summary>
    /// Frecuencia o peso acumulado asociado a herramientas/contenido productivo (WHITE).
    /// </summary>
    public int WhiteCount { get; set; }

    /// <summary>
    /// Frecuencia o peso acumulado asociado a ocio/entretenimiento (BLACK).
    /// </summary>
    public int BlackCount { get; set; }

    /// <summary>
    /// Frecuencia o peso acumulado asociado a contenido vetado (RED).
    /// </summary>
    public int RedCount { get; set; }

    /// <summary>
    /// Calcula la cantidad de palabras del token si no fue asignada explícitamente.
    /// </summary>
    public int GetEffectiveWordCount()
    {
        if (WordCount > 0 && !string.IsNullOrWhiteSpace(Token))
        {
            int spaces = 0;
            ReadOnlySpan<char> span = Token.AsSpan().Trim();
            for (int i = 0; i < span.Length; i++)
            {
                if (span[i] == ' ') spaces++;
            }
            return spaces + 1;
        }
        return WordCount > 0 ? WordCount : 1;
    }
}
