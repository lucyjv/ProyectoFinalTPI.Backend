using System.Text;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using ProyectoFinalTPI.Backend.Interfaces.Configuracion;
using ProyectoFinalTPI.Backend.Interfaces.Servicio;
using ProyectoFinalTPI.Backend.Servicio;
using Xunit;

namespace ProyectoFinalTPI.Backend.Tests;

public sealed class CotizacionDolarServicioTests
{
    [Fact]
    public async Task UsaRespaldoAnteFallosYReutilizaLaCotizacionValida()
    {
        const string clave = "nostalgiar:economia:cotizacion_dolar";
        var cache = new Mock<IDistributedCache>();
        cache.SetupSequence(c => c.GetAsync(clave, default))
            .ThrowsAsync(new InvalidOperationException("Redis no disponible"))
            .ReturnsAsync(Encoding.UTF8.GetBytes("invalida"))
            .ReturnsAsync((byte[]?)null)
            .ReturnsAsync((byte[]?)null);
        cache.Setup(c => c.SetAsync(clave, It.IsAny<byte[]>(), It.IsAny<DistributedCacheEntryOptions>(), default))
            .ThrowsAsync(new InvalidOperationException("Redis no disponible"));
        var cliente = new Mock<ICotizacionDolarCliente>(MockBehavior.Strict);
        cliente.SetupSequence(c => c.ObtenerCotizacionVentaAsync(default))
            .ReturnsAsync((decimal?)null)
            .ReturnsAsync(-1m)
            .ThrowsAsync(new HttpRequestException("Proveedor no disponible"))
            .ReturnsAsync(1300.25m);
        var opciones = new EconomiaOptions { DolarApiUrl = "https://cotizaciones.example/actual", CotizacionDolarFallback = 0, CacheMinutos = 1 };
        var servicio = new CotizacionDolarServicio(cliente.Object, Options.Create(opciones), cache.Object,
            NullLogger<CotizacionDolarServicio>.Instance);

        Assert.Equal(1200m, await servicio.ObtenerCotizacionAsync());
        opciones.CotizacionDolarFallback = 1250m;
        Assert.Equal(1250m, await servicio.ObtenerCotizacionAsync());
        Assert.Equal(1250m, await servicio.ObtenerCotizacionAsync());
        Assert.Equal(1300.25m, await servicio.ObtenerCotizacionAsync());
        Assert.Equal(1300.25m, await servicio.ObtenerCotizacionAsync());
        opciones.CotizacionDolarFallback = 1400m;
        Assert.Equal(1400m, await servicio.ObtenerCotizacionAsync());

        cliente.Verify(c => c.ObtenerCotizacionVentaAsync(default), Times.Exactly(4));
        cache.Verify(c => c.GetAsync(clave, default), Times.Exactly(4));
        cache.Verify(c => c.SetAsync(clave,
            It.Is<byte[]>(datos => Encoding.UTF8.GetString(datos) == "1300.25"),
            It.Is<DistributedCacheEntryOptions>(o => o.AbsoluteExpirationRelativeToNow == TimeSpan.FromMinutes(5)),
            default), Times.Once);
    }
}
