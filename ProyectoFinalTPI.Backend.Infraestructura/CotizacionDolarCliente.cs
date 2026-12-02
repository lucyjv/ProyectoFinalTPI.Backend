using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ProyectoFinalTPI.Backend.Interfaces.Configuracion;
using ProyectoFinalTPI.Backend.Interfaces.Servicio;

namespace ProyectoFinalTPI.Backend.Infraestructura;

public sealed class CotizacionDolarCliente(
    HttpClient cliente,
    IOptions<EconomiaOptions> opciones,
    ILogger<CotizacionDolarCliente>? logger = null) : ICotizacionDolarCliente
{
    public async Task<decimal?> ObtenerCotizacionVentaAsync(CancellationToken ct = default)
    {
        var url = opciones.Value.DolarApiUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            logger?.LogWarning("No se configuró Economia:DolarApiUrl para consultar la cotización del dólar.");
            return null;
        }

        try
        {
            using var respuesta = await cliente.GetAsync(url, ct);
            if (!respuesta.IsSuccessStatusCode)
            {
                logger?.LogWarning("La API del dólar respondió con código de estado {StatusCode}.", (int)respuesta.StatusCode);
                return null;
            }

            await using var stream = await respuesta.Content.ReadAsStreamAsync(ct);
            using var jsonDoc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

            if (jsonDoc.RootElement.ValueKind == JsonValueKind.Object
                && jsonDoc.RootElement.TryGetProperty("venta", out var ventaProp)
                && ventaProp.TryGetDecimal(out var cotizacionApi)
                && cotizacionApi > 0)
            {
                return cotizacionApi;
            }

            logger?.LogWarning("La API del dólar no devolvió un valor de venta válido.");
            return null;
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Falla al consultar la API del dólar en vivo.");
            return null;
        }
    }
}
