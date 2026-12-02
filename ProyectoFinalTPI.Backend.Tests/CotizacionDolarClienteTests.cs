using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ProyectoFinalTPI.Backend.Infraestructura;
using ProyectoFinalTPI.Backend.Interfaces.Configuracion;
using ProyectoFinalTPI.Backend.Interfaces.Servicio;
using Xunit;

namespace ProyectoFinalTPI.Backend.Tests;

public sealed class CotizacionDolarClienteTests
{
    private const string UrlPrueba = "https://cotizaciones.example/actual";

    [Fact]
    public async Task DevuelveCotizacionDeVentaCuandoLaRespuestaEsValida()
    {
        using var handler = new ProveedorSimulado(() =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { venta = 1300.25m }) });
        using var http = new HttpClient(handler);
        var cliente = CrearCliente(http);

        var resultado = await cliente.ObtenerCotizacionVentaAsync();

        Assert.Equal(1300.25m, resultado);
        Assert.Equal(HttpMethod.Get, Assert.Single(handler.Metodos));
        Assert.Equal(new Uri(UrlPrueba), Assert.Single(handler.Consultas));
    }

    [Theory]
    [InlineData("{\"venta\": 0}")]
    [InlineData("{\"venta\": -1}")]
    [InlineData("{\"compra\": 1200}")]
    [InlineData("[]")]
    [InlineData("no-es-json")]
    public async Task DevuelveNullCuandoElCuerpoNoTieneUnaVentaPositiva(string cuerpo)
    {
        using var handler = new ProveedorSimulado(() =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(cuerpo, Encoding.UTF8, "application/json")
            });
        using var http = new HttpClient(handler);

        var resultado = await CrearCliente(http).ObtenerCotizacionVentaAsync();

        Assert.Null(resultado);
    }

    [Fact]
    public async Task DevuelveNullAnteErrorHttpOFallaDeRed()
    {
        using var handler = new ProveedorSimulado(
            () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            () => throw new HttpRequestException("Proveedor no disponible"));
        using var http = new HttpClient(handler);
        var cliente = CrearCliente(http);

        Assert.Null(await cliente.ObtenerCotizacionVentaAsync());
        Assert.Null(await cliente.ObtenerCotizacionVentaAsync());
        Assert.Equal(2, handler.Consultas.Count);
    }

    [Fact]
    public async Task SinUrlConfiguradaNoEnviaSolicitudes()
    {
        using var handler = new ProveedorSimulado(() => new HttpResponseMessage(HttpStatusCode.OK));
        using var http = new HttpClient(handler);

        var resultado = await CrearCliente(http, url: "").ObtenerCotizacionVentaAsync();

        Assert.Null(resultado);
        Assert.Empty(handler.Consultas);
    }

    [Fact]
    public void ClienteSeResuelveConLaSeccionEconomiaYTimeoutConfigurado()
    {
        var configuracion = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Economia:DolarApiUrl"] = UrlPrueba,
            ["Economia:CotizacionDolarFallback"] = "1250",
            ["Economia:CacheMinutos"] = "120"
        }).Build();
        var servicios = new ServiceCollection();
        servicios.Configure<EconomiaOptions>(configuracion.GetSection(EconomiaOptions.Seccion));
        servicios.AddHttpClient<ICotizacionDolarCliente, CotizacionDolarCliente>(cliente =>
            cliente.Timeout = TimeSpan.FromSeconds(4));

        using var proveedor = servicios.BuildServiceProvider();
        Assert.IsType<CotizacionDolarCliente>(proveedor.GetRequiredService<ICotizacionDolarCliente>());
        var opciones = proveedor.GetRequiredService<IOptions<EconomiaOptions>>().Value;
        Assert.Equal(UrlPrueba, opciones.DolarApiUrl);
        Assert.Equal(1250m, opciones.CotizacionDolarFallback);
        Assert.Equal(120, opciones.CacheMinutos);
    }

    private static CotizacionDolarCliente CrearCliente(HttpClient http, string url = UrlPrueba) =>
        new(http, Options.Create(new EconomiaOptions { DolarApiUrl = url }),
            NullLogger<CotizacionDolarCliente>.Instance);

    private sealed class ProveedorSimulado(params Func<HttpResponseMessage>[] respuestas) : HttpMessageHandler
    {
        public List<HttpMethod> Metodos { get; } = [];
        public List<Uri> Consultas { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Metodos.Add(request.Method);
            Consultas.Add(request.RequestUri!);
            return Task.FromResult(respuestas[Consultas.Count - 1]());
        }
    }
}
