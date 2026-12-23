using System;
using AO.Core.Models;

namespace AO.Server.Entities;

/// <summary>
/// Entidad de vocabulario y frecuencias para el clasificador Multinomial Naive Bayes (RF-04, RF-11, RF-12).
/// </summary>
public class LexicalTokenEntity
{
    public int Id { get; set; }
    public string Token { get; set; } = string.Empty;
    public int WordCount { get; set; } = 1;
    public int WhiteCount { get; set; }
    public int BlackCount { get; set; }
    public int RedCount { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public LexicalToken ToDomainModel() => new()
    {
        Id = Id,
        Token = Token,
        WordCount = WordCount,
        WhiteCount = WhiteCount,
        BlackCount = BlackCount,
        RedCount = RedCount
    };
}
