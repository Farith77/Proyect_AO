using System.Threading.Tasks;
using AO.Server.DTOs.Ingestion;

namespace AO.Server.Services;

public interface ITelemetryIngestionService
{
    Task ProcesarLoteAsync(TelemetryBatchRequest request);
}