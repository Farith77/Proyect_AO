using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace AO.Server.DTOs.Ingestion;

public class TelemetryBatchRequest
{
    [JsonPropertyName("mac_address")]
    public string MacAddress { get; set; } = string.Empty;

    [JsonPropertyName("device_timestamp")]
    public string DeviceTimestamp { get; set; } = string.Empty;

    [JsonPropertyName("wallet_balance_seconds")]
    public double? WalletBalanceSeconds { get; set; }

    [JsonPropertyName("wallet_status")]
    public int? WalletStatus { get; set; }

    [JsonPropertyName("telemetry_data")]
    public List<TelemetryItemDto> TelemetryData { get; set; } = new();

    [JsonPropertyName("wallet_transactions")]
    public List<WalletTransactionItemDto> WalletTransactions { get; set; } = new();

    [JsonPropertyName("unknown_resources")]
    public List<UnknownResourceIngestionDto> UnknownResources { get; set; } = new();
}

public class WalletTransactionItemDto
{
    [JsonPropertyName("transaction_id")]
    public Guid TransactionId { get; set; }

    [JsonPropertyName("timestamp_utc")]
    public string TimestampUtc { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public int Type { get; set; }

    [JsonPropertyName("delta_seconds")]
    public double DeltaSeconds { get; set; }

    [JsonPropertyName("balance_after_seconds")]
    public double BalanceAfterSeconds { get; set; }

    [JsonPropertyName("process_name")]
    public string ProcessName { get; set; } = string.Empty;

    [JsonPropertyName("window_title")]
    public string WindowTitle { get; set; } = string.Empty;

    [JsonPropertyName("applied_color")]
    public int AppliedColor { get; set; }

    [JsonPropertyName("applied_level")]
    public int AppliedLevel { get; set; }
}

public class UnknownResourceIngestionDto
{
    [JsonPropertyName("process_name")]
    public string ProcessName { get; set; } = string.Empty;

    [JsonPropertyName("window_title")]
    public string WindowTitle { get; set; } = string.Empty;

    [JsonPropertyName("total_seconds_used")]
    public double TotalSecondsUsed { get; set; }

    [JsonPropertyName("last_seen_utc")]
    public string LastSeenUtc { get; set; } = string.Empty;
}
