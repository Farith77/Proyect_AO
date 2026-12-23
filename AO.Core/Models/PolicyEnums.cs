namespace AO.Core.Models;

/// <summary>
/// Taxonomía de estados de clasificación (Las 4 Listas Figurativas - Sección 1.1).
/// </summary>
public enum ListColor
{
    /// <summary>
    /// Herramientas productivas y de estudio. Acumula saldo si hay actividad real.
    /// </summary>
    White = 0,

    /// <summary>
    /// Herramientas neutras o de soporte al flujo de trabajo. Pausa acumulación y consumo.
    /// </summary>
    Yellow = 1,

    /// <summary>
    /// Aplicaciones y contenido de ocio/entretenimiento. Consume saldo 1:1 o genera deuda en sobregiro.
    /// </summary>
    Black = 2,

    /// <summary>
    /// Contenido vetado permanentemente. Bloqueo inmediato e incondicional.
    /// </summary>
    Red = 3
}

/// <summary>
/// Alcance de coincidencia de una regla de política (IL-01).
/// </summary>
public enum MatchScope
{
    /// <summary>
    /// Coincidencia por nombre de ejecutable (ej. Code.exe, Steam.exe).
    /// </summary>
    Process = 0,

    /// <summary>
    /// Coincidencia por dominio web o subdominio (ej. github.com, twitch.tv).
    /// </summary>
    Domain = 1,

    /// <summary>
    /// Regla compuesta: Proceso contenedor + patrón de título o URL (ej. chrome.exe + *github.com*).
    /// </summary>
    Compound = 2
}

/// <summary>
/// Nivel de la cascada de evaluación que resolvió la clasificación (Sección 1.2 / RN-01).
/// </summary>
public enum EvaluationLevel
{
    /// <summary>
    /// Nivel 1: Veto de seguridad global (RED). Precedencia absoluta.
    /// </summary>
    Level1_GlobalRed = 1,

    /// <summary>
    /// Nivel 2: Regla compuesta de contexto (Proceso + Patrón de Título/URL).
    /// </summary>
    Level2_CompoundRule = 2,

    /// <summary>
    /// Nivel 3: Ancla exacta O(1) por proceso o dominio.
    /// </summary>
    Level3_ExactAnchor = 3,

    /// <summary>
    /// Nivel 4: Inferencia contextual mediante Diccionario Léxico / Multinomial Naive Bayes.
    /// </summary>
    Level4_LexicalInference = 4,

    /// <summary>
    /// Nivel 5: Fallback por defecto (YELLOW - Zona Gris para auditoría).
    /// </summary>
    Level5_DefaultFallback = 5
}

/// <summary>
/// Máquina de 6 estados de la Billetera de Tiempo (Sección 1.4).
/// </summary>
public enum WalletStatus
{
    /// <summary>
    /// Usuario sin actividad de teclado/ratón (Idle >= U_AFK) o en ventana no activa.
    /// </summary>
    InactiveAfk = 0,

    /// <summary>
    /// En ventana WHITE con actividad física comprobada. Acumulando saldo o amortizando deuda.
    /// </summary>
    Accumulating = 1,

    /// <summary>
    /// En ventana YELLOW. Pausa acumulación y consumo manteniendo el saldo intacto.
    /// </summary>
    Neutral = 2,

    /// <summary>
    /// En ventana BLACK con saldo positivo superior al umbral de alerta.
    /// </summary>
    Consuming = 3,

    /// <summary>
    /// En ventana BLACK con saldo positivo menor o igual al umbral de alerta (0 < S <= Umbral).
    /// </summary>
    GraceAlert = 4,

    /// <summary>
    /// En ventana BLACK consumiendo crédito de sobregiro (-D_max < S <= 0) con penalización P.
    /// </summary>
    OverdraftDebt = 5,

    /// <summary>
    /// Saldo agotado (S <= 0 sin sobregiro activo o S <= -D_max) o recurso RED. Ejecuta Enforcement.
    /// </summary>
    Blocked = 6
}

/// <summary>
/// Tipos de transacción de la billetera para trazabilidad e idempotencia (RF-05, RF-10).
/// </summary>
public enum TransactionType
{
    Accumulation = 0,
    Consumption = 1,
    OverdraftUsage = 2,
    DebtAmortization = 3,
    DailyReset = 4,
    RemoteTutorAdjustment = 5
}

/// <summary>
/// Política de reinicio diario para saldos positivos (RN-06).
/// </summary>
public enum DailyResetMode
{
    /// <summary>
    /// Expiración total: todo saldo positivo vuelve a 0 al iniciar un nuevo día.
    /// </summary>
    TotalExpiration = 0,

    /// <summary>
    /// Arrastre parcial: conserva hasta un tope máximo S_rollover; el excedente expira.
    /// </summary>
    PartialRollover = 1
}
