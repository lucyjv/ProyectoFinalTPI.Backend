using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using ProyectoFinalTPI.Backend.Dtos.Publicacion;
using ProyectoFinalTPI.Backend.Interfaces.Repositorio;
using ProyectoFinalTPI.Backend.Interfaces.Servicio;
using ProyectoFinalTPI.Backend.Repositorio.Cache;
using ProyectoFinalTPI.Backend.Servicio;
using Xunit;

namespace ProyectoFinalTPI.Backend.Tests;

public class CachePublicacionesTests
{
    private readonly Mock<IPublicacionRepositorio> _repositorio = new(MockBehavior.Strict);
    private readonly CacheLecturasPublicas _cache = new(
        new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())),
        NullLogger<CacheLecturasPublicas>.Instance);

    private PublicacionServicio Crear() => new(
        _repositorio.Object, Mock.Of<IUsuarioRepositorio>(), Mock.Of<IMultimediaServicio>(),
        Mock.Of<ISesionFypRepositorio>(), Mock.Of<ISeguimientoServicio>(),
        Options.Create(new FeedRecomendacionesOptions()), Mock.Of<INotificacionServicio>(),
        Mock.Of<ILogroServicio>(), cache: _cache);

    [Fact]
    public async Task ElPerfilReutilizaPublicacionesPeroActualizaLasInteraccionesDeCadaVisitante()
    {
        _repositorio.Setup(r => r.ObtenerPorUsuarioId(7, default))
            .ReturnsAsync(() => new List<PublicacionDetalleDto> { new() { Id = 12, Titulo = "Recuerdo" } });
        _repositorio.Setup(r => r.ObtenerRepostsDeSeguidos(It.IsAny<IReadOnlyCollection<int>>(), default))
            .ReturnsAsync(new List<(int PublicacionId, int ReposteadorId, string ReposteadorUsername, DateTime Fecha)>());
        _repositorio.Setup(r => r.ObtenerResumenLikes(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<int>(), default))
            .ReturnsAsync((IReadOnlyCollection<int> _, int visitante, CancellationToken _) =>
                new Dictionary<int, (int Cantidad, bool DioLike)> { [12] = (4, visitante == 8) });
        _repositorio.Setup(r => r.ObtenerResumenPuntuaciones(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<int?>(), default))
            .ReturnsAsync((IReadOnlyCollection<int> _, int? visitante, CancellationToken _) =>
                new Dictionary<int, (int PuntosTotales, int? MiPuntuacion)> { [12] = (10, visitante == 8 ? 5 : null) });
        _repositorio.Setup(r => r.ObtenerResumenReposts(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<int>(), default))
            .ReturnsAsync(new Dictionary<int, (int Cantidad, bool DioRepost)> { [12] = (0, false) });
        _repositorio.Setup(r => r.ObtenerResumenGuardados(It.IsAny<IReadOnlyCollection<int>>(), It.IsAny<int>(), default))
            .ReturnsAsync((IReadOnlyCollection<int> _, int visitante, CancellationToken _) =>
                new Dictionary<int, bool> { [12] = visitante == 8 });

        var primero = Assert.Single(await Crear().ObtenerPorUsuarioId(7, 8));
        primero.Titulo = "Mutado por el consumidor";
        var segundo = Assert.Single(await Crear().ObtenerPorUsuarioId(7, 9));
        var anonimo = Assert.Single(await Crear().ObtenerPorUsuarioId(7, null));

        Assert.True(primero.DioLike);
        Assert.True(primero.Guardada);
        Assert.Equal(5, primero.MiPuntuacion);
        Assert.Equal("Recuerdo", segundo.Titulo);
        Assert.False(segundo.DioLike);
        Assert.False(segundo.Guardada);
        Assert.Null(segundo.MiPuntuacion);
        Assert.False(anonimo.Guardada);
        _repositorio.Verify(r => r.ObtenerPorUsuarioId(7, default), Times.Once);

        await _cache.InvalidarAsync(default);
        await Crear().ObtenerPorUsuarioId(7, 9);
        _repositorio.Verify(r => r.ObtenerPorUsuarioId(7, default), Times.Exactly(2));
    }

    [Fact]
    public async Task ElDetalleSeReutilizaYSeReconstruyeAlInvalidarSinDevolverPublicacionesOcultas()
    {
        var visible = true;
        var titulo = "Original";
        _repositorio.Setup(r => r.ExistePublicacionVisible(12, default)).ReturnsAsync(() => visible);
        _repositorio.Setup(r => r.ObtenerDetallePorId(12, default))
            .ReturnsAsync(() => new PublicacionDetalleDto { Id = 12, Titulo = titulo });

        var primero = await Crear().ObtenerDetallePorId(12);
        primero.DioLike = true;
        primero.Titulo = "Mutado";
        var segundo = await Crear().ObtenerDetallePorId(12);
        Assert.Equal("Original", segundo.Titulo);
        Assert.False(segundo.DioLike);
        _repositorio.Verify(r => r.ObtenerDetallePorId(12, default), Times.Once);

        titulo = "Editado";
        await _cache.InvalidarAsync(default);
        Assert.Equal("Editado", (await Crear().ObtenerDetallePorId(12)).Titulo);
        visible = false;
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Crear().ObtenerDetallePorId(12));
        _repositorio.Verify(r => r.ObtenerDetallePorId(12, default), Times.Exactly(2));
    }
}
