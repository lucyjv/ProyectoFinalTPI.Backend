namespace ProyectoFinalTPI.Backend.Interfaces.Servicio;

public interface ICotizacionDolarCliente
{
    Task<decimal?> ObtenerCotizacionVentaAsync(CancellationToken ct = default);
}
