using System.Collections.Generic;

namespace AO.Server.DTOs.Dashboard;

public class TelemetryLogDto
{
    public string Time { get; set; } = string.Empty;
    public string Process { get; set; } = string.Empty;
    public string Window { get; set; } = string.Empty;
    public string Color { get; set; } = "YELLOW";
    public int Level { get; set; } = 5;
    public string Cpu { get; set; } = string.Empty;
    public string Ram { get; set; } = string.Empty;
    public string Idle { get; set; } = string.Empty;
    public List<string> BackgroundWindows { get; set; } = new();
}
