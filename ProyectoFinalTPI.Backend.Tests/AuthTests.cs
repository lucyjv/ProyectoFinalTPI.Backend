using System.Net;
using System.Net.Http.Json;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Moq;
using ProyectoFinalTPI.Backend.Dtos.Auth;
using ProyectoFinalTPI.Backend.Entidades;
using ProyectoFinalTPI.Backend.Interfaces.Repositorio;
using ProyectoFinalTPI.Backend.Interfaces.Servicio;
using ProyectoFinalTPI.Backend.Interfaces.Configuracion;
using ProyectoFinalTPI.Backend.Repositorio.Data;
using ProyectoFinalTPI.Backend.Servicio;
using Xunit;

namespace ProyectoFinalTPI.Backend.Tests;

public class AuthServicioTests
{
    private readonly Mock<IUsuarioRepositorio> _repositorioMock = new();
    private readonly Mock<ISesionUsuarioRepositorio> _sesionesMock = new();
    private readonly Mock<IUsuarioServicio> _usuarioServicioMock = new();
    private readonly IConfiguration _configuracion;

    public AuthServicioTests()
    {
        _configuracion = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Clave"]     = "clave-de-testing-no-usar-en-produccion-32ch",
                ["Jwt:Emisor"]    = "nostalgia-backend",
                ["Jwt:Audiencia"] = "nostalgia-frontend"
            })
            .Build();

        _sesionesMock
            .Setup(r => r.AgregarAsync(It.IsAny<SesionUsuario>(), default))
            .Returns(Task.CompletedTask);
    }

    #region Registro

    [Fact]
    public async Task QueSeHasheeLaContraseniaAntesDePersistir()
    {
        //Arrange
        _repositorioMock
            .Setup(r => r.ExistePorEmailAsync("test@example.com", default))
            .ReturnsAsync(false);
        _repositorioMock
            .Setup(r => r.ExistePorUsernameAsync("testuser", default))
            .ReturnsAsync(false);

        Usuario? usuarioGuardado = null;
        _repositorioMock
            .Setup(r => r.AgregarAsync(It.IsAny<Usuario>(), default))
            .Callback<Usuario, CancellationToken>((u, _) => usuarioGuardado = u)
            .Returns(Task.CompletedTask);

        var dto = CrearRegistroDto("testuser", "test@example.com", "contraseña123");

        //Act
        await CrearServicio().RegistrarAsync(dto);

        //Assert
        Assert.NotNull(usuarioGuardado);
        Assert.NotEqual("contraseña123", usuarioGuardado.Contraseña);
        Assert.Matches(@"^\$2[ab]\$", usuarioGuardado.Contraseña);
    }

    [Fact]
    public async Task QueFalleElRegistroConEmailDuplicado()
    {
        //Arrange
        _repositorioMock
            .Setup(r => r.ExistePorEmailAsync("duplicado@example.com", default))
            .ReturnsAsync(true);

        var dto = CrearRegistroDto("testuser", "duplicado@example.com", "contraseña123");

        //Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CrearServicio().RegistrarAsync(dto));

        _repositorioMock.Verify(r => r.AgregarAsync(It.IsAny<Usuario>(), default), Times.Never);
    }

    [Fact]
    public async Task QueFalleElRegistroConUsernameDuplicado()
    {
        //Arrange
        _repositorioMock
            .Setup(r => r.ExistePorEmailAsync("nuevo@example.com", default))
            .ReturnsAsync(false);
        _repositorioMock
            .Setup(r => r.ExistePorUsernameAsync("duplicado", default))
            .ReturnsAsync(true);

        var dto = CrearRegistroDto("duplicado", "nuevo@example.com", "contraseña123");

        //Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CrearServicio().RegistrarAsync(dto));

        _repositorioMock.Verify(r => r.AgregarAsync(It.IsAny<Usuario>(), default), Times.Never);
    }

    [Fact]
    public async Task QueNoSeConsulteUsernameSiEmailYaEstaDuplicado()
    {
        //Arrange
        _repositorioMock
            .Setup(r => r.ExistePorEmailAsync("duplicado@example.com", default))
            .ReturnsAsync(true);

        var dto = CrearRegistroDto("cualquiera", "duplicado@example.com", "contraseña123");

        //Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CrearServicio().RegistrarAsync(dto));

        _repositorioMock.Verify(
            r => r.ExistePorUsernameAsync(It.IsAny<string>(), default),
            Times.Never);
    }

    [Fact]
    public async Task QueElMensajeDeErrorIdentifiqueElCampoCuandoUsernameEstaDuplicado()
    {
        //Arrange
        _repositorioMock
            .Setup(r => r.ExistePorEmailAsync("nuevo@example.com", default))
            .ReturnsAsync(false);
        _repositorioMock
            .Setup(r => r.ExistePorUsernameAsync("duplicado", default))
            .ReturnsAsync(true);

        var dto = CrearRegistroDto("duplicado", "nuevo@example.com", "contraseña123");

        //Act
        var excepcion = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CrearServicio().RegistrarAsync(dto));

        //Assert
        Assert.Contains("nombre de usuario", excepcion.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task QueElRegistroExitosoDevuelvaTokenJwtValido()
    {
        //Arrange
        _repositorioMock
            .Setup(r => r.ExistePorEmailAsync(It.IsAny<string>(), default))
            .ReturnsAsync(false);
        _repositorioMock
            .Setup(r => r.ExistePorUsernameAsync(It.IsAny<string>(), default))
            .ReturnsAsync(false);
        _repositorioMock
            .Setup(r => r.AgregarAsync(It.IsAny<Usuario>(), default))
            .Returns(Task.CompletedTask);

        var dto = CrearRegistroDto("testuser", "test@example.com", "contraseña123");

        //Act
        var resultado = await CrearServicio().RegistrarAsync(dto);

        //Assert
        Assert.False(string.IsNullOrEmpty(resultado.Respuesta.Token));
        var handler = new JwtSecurityTokenHandler();
        Assert.True(handler.CanReadToken(resultado.Respuesta.Token));
        var jwt = handler.ReadJwtToken(resultado.Respuesta.Token);
        Assert.Equal("nostalgia-backend", jwt.Issuer);
        Assert.NotNull(jwt.Claims.SingleOrDefault(claim => claim.Type == "sid"));
        Assert.False(string.IsNullOrWhiteSpace(resultado.RefreshToken));
    }

    #endregion

    #region Login

    [Fact]
    public async Task QueFalleElLoginConEmailInexistente()
    {
        //Arrange
        _repositorioMock
            .Setup(r => r.ObtenerPorEmailAsync("noexiste@example.com", default))
            .ReturnsAsync((Usuario?)null);

        var dto = CrearLoginDto("noexiste@example.com", "contraseña123");

        //Act & Assert
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            CrearServicio().LoginAsync(dto));
    }

    [Fact]
    public async Task QueFalleElLoginConContraseniaIncorrecta()
    {
        //Arrange
        var hashCorrecto = BCrypt.Net.BCrypt.HashPassword("contraseña_correcta");
        _repositorioMock
            .Setup(r => r.ObtenerPorEmailAsync("test@example.com", default))
            .ReturnsAsync(new Usuario_Personal
            {
                Id = 1,
                Username = "testuser",
                Email = "test@example.com",
                Contraseña = hashCorrecto
            });

        var dto = CrearLoginDto("test@example.com", "contraseña_incorrecta");

        //Act & Assert
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            CrearServicio().LoginAsync(dto));
    }

    [Fact]
    public async Task QueFalleElLoginDeUsuarioDadoDeBaja()
    {
        _repositorioMock.Setup(r => r.ObtenerPorEmailAsync("baja@example.com", default))
            .ReturnsAsync(new Usuario_Personal
            {
                Email = "baja@example.com", Contraseña = "hash", EstaEliminado = true
            });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            CrearServicio().LoginAsync(CrearLoginDto("baja@example.com", "cualquiera")));
    }

    [Fact]
    public async Task QueFalleElLoginDeUsuarioSuspendido()
    {
        _repositorioMock.Setup(r => r.ObtenerPorEmailAsync("suspendido@example.com", default))
            .ReturnsAsync(new Usuario_Personal
            {
                Email = "suspendido@example.com", Contraseña = "hash",
                SuspendidoHasta = DateTime.UtcNow.AddDays(1)
            });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            CrearServicio().LoginAsync(CrearLoginDto("suspendido@example.com", "cualquiera")));
    }

    [Fact]
    public async Task QueElLoginExitosoDevuelvaDatosDelUsuario()
    {
        //Arrange
        var hash = BCrypt.Net.BCrypt.HashPassword("contraseña123");
        _repositorioMock
            .Setup(r => r.ObtenerPorEmailAsync("test@example.com", default))
            .ReturnsAsync(new Usuario_Personal
            {
                Id = 5,
                Username = "testuser",
                Email = "test@example.com",
                Contraseña = hash
            });

        var dto = CrearLoginDto("test@example.com", "contraseña123");

        //Act
        var resultado = await CrearServicio().LoginAsync(dto);

        //Assert
        Assert.Equal(5, resultado.Respuesta.UsuarioId);
        Assert.Equal("testuser", resultado.Respuesta.Username);
        Assert.False(string.IsNullOrEmpty(resultado.Respuesta.Token));
    }

    #endregion

    #region Sesiones y Refresh

    [Fact]
    public async Task QueGoogleExijaLaContrasenaAntesDeVincularUnaCuentaExistente()
    {
        var identidad = new IdentidadGoogleDto("google-test", "test@example.com");
        var usuario = new Usuario_Personal
        {
            Id = 42, Username = "Mati", Email = identidad.Email, Contraseña = "contrasena-actual"
        };
        _repositorioMock.Setup(r => r.ObtenerPorEmailAsync(identidad.Email, default)).ReturnsAsync(usuario);
        _repositorioMock.Setup(r => r.VincularGoogleAsync(usuario.Id, identidad.Subject, default)).ReturnsAsync(true);
        var servicio = CrearServicio();

        await Assert.ThrowsAsync<VinculacionGoogleRequeridaException>(() =>
            servicio.LoginGoogleAsync(identidad, null, false, null, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            servicio.LoginGoogleAsync(identidad, "contrasena-incorrecta", false, null, default));
        _repositorioMock.Verify(r => r.VincularGoogleAsync(usuario.Id, identidad.Subject, default), Times.Never);

        var resultado = await servicio.LoginGoogleAsync(identidad, "contrasena-actual", false, null, default);
        Assert.Equal(usuario.Id, resultado.Respuesta.UsuarioId);
        Assert.Equal("Mati", resultado.Respuesta.Username);
        Assert.Equal("Mati", usuario.Username);
        _repositorioMock.Verify(r => r.VincularGoogleAsync(usuario.Id, identidad.Subject, default), Times.Once);
    }

    [Fact]
    public async Task QueGoogleUseLaIdentidadVinculadaAunqueCambieElEmail()
    {
        var usuario = new Usuario_Personal
        {
            Id = 42, Username = "Matute", Email = "anterior@example.com", GoogleSubject = "google-test"
        };
        _repositorioMock.Setup(r => r.ObtenerPorGoogleAsync(usuario.GoogleSubject, default)).ReturnsAsync(usuario);
        var identidad = new IdentidadGoogleDto(usuario.GoogleSubject, "nuevo@example.com");

        var resultado = await CrearServicio().LoginGoogleAsync(identidad, null, false, null, default);

        Assert.Equal(usuario.Id, resultado.Respuesta.UsuarioId);
        Assert.Equal("Matute", resultado.Respuesta.Username);
        _repositorioMock.Verify(r => r.ObtenerPorEmailAsync(It.IsAny<string>(), default), Times.Never);
    }

    [Fact]
    public async Task QueGoogleNoInicieSesionConUnaCuentaSuspendida()
    {
        var usuario = new Usuario_Personal
        {
            Id = 42, Email = "test@example.com", GoogleSubject = "google-test", SuspendidoHasta = DateTime.UtcNow.AddDays(1)
        };
        _repositorioMock.Setup(r => r.ObtenerPorGoogleAsync(usuario.GoogleSubject, default)).ReturnsAsync(usuario);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => CrearServicio()
            .LoginGoogleAsync(new(usuario.GoogleSubject, usuario.Email), null, false, null, default));
        _sesionesMock.Verify(r => r.AgregarAsync(It.IsAny<SesionUsuario>(), default), Times.Never);
    }

    [Fact]
    public async Task QueElRefreshRoteElTokenEInvalideElAnterior()
    {
        //Arrange
        var usuario = new Usuario_Personal
        {
            Id = 5,
            Username = "testuser",
            Email = "test@example.com",
            Contraseña = BCrypt.Net.BCrypt.HashPassword("contraseña123")
        };
        _repositorioMock
            .Setup(r => r.ObtenerPorEmailAsync("test@example.com", default))
            .ReturnsAsync(usuario);

        SesionUsuario? sesion = null;
        _sesionesMock
            .Setup(r => r.AgregarAsync(It.IsAny<SesionUsuario>(), default))
            .Callback<SesionUsuario, CancellationToken>((valor, _) => sesion = valor)
            .Returns(Task.CompletedTask);

        var login = await CrearServicio().LoginAsync(CrearLoginDto("test@example.com", "contraseña123"));
        Assert.NotNull(sesion);

        _sesionesMock
            .Setup(r => r.ObtenerPorIdAsync(sesion.Id, default))
            .ReturnsAsync(sesion);
        _sesionesMock
            .Setup(r => r.RotarAsync(sesion, It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), default))
            .Callback<SesionUsuario, string, DateTime, DateTime, CancellationToken>((valor, hash, expiracion, ultimoUso, _) =>
            {
                valor.RefreshTokenHash = hash;
                valor.FechaExpiracion = expiracion;
                valor.UltimoUso = ultimoUso;
            })
            .ReturnsAsync(true);

        //Act
        var renovada = await CrearServicio().RenovarAsync(login.RefreshToken);

        //Assert
        Assert.NotEqual(login.RefreshToken, renovada.RefreshToken);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            CrearServicio().RenovarAsync(login.RefreshToken));
    }

    [Fact]
    public async Task QueElLogoutRevoqueLaSesionPersistida()
    {
        //Arrange
        var usuario = new Usuario_Personal
        {
            Id = 5,
            Username = "testuser",
            Email = "test@example.com",
            Contraseña = BCrypt.Net.BCrypt.HashPassword("contraseña123")
        };
        _repositorioMock
            .Setup(r => r.ObtenerPorEmailAsync("test@example.com", default))
            .ReturnsAsync(usuario);

        SesionUsuario? sesion = null;
        _sesionesMock
            .Setup(r => r.AgregarAsync(It.IsAny<SesionUsuario>(), default))
            .Callback<SesionUsuario, CancellationToken>((valor, _) => sesion = valor)
            .Returns(Task.CompletedTask);

        var login = await CrearServicio().LoginAsync(CrearLoginDto("test@example.com", "contraseña123"));
        Assert.NotNull(sesion);
        _sesionesMock
            .Setup(r => r.ObtenerPorIdAsync(sesion.Id, default))
            .ReturnsAsync(sesion);

        //Act
        await CrearServicio().CerrarSesionAsync(login.RefreshToken);

        //Assert
        _sesionesMock.Verify(
            r => r.RevocarAsync(sesion, It.IsAny<DateTime>(), default),
            Times.Once);
    }

    #endregion

    #region Métodos Auxiliares Privados

    private AuthServicio CrearServicio() =>
        new(_repositorioMock.Object, _sesionesMock.Object, _configuracion, _usuarioServicioMock.Object,
            Mock.Of<IRecuperacionContrasenaRepositorio>(), Mock.Of<IColaRecuperacionContrasena>(),
            Options.Create(new RecuperacionContrasenaOptions()), TimeProvider.System);

    private static RegistroDto CrearRegistroDto(string username, string email, string password) =>
        new() { Username = username, Email = email, Contraseña = password };

    private static LoginDto CrearLoginDto(string email, string password) =>
        new() { Email = email, Contraseña = password };

    #endregion
}

public class AuthIntegracionTests
{
    #region Registro HTTP

    [Fact]
    public async Task QueElRegistroExitosoDevuelva201()
    {
        //Arrange
        await using var factory = new AuthFactory();
        using var client = factory.CreateClient();

        //Act
        var response = await client.PostAsJsonAsync("/api/auth/registro", new
        {
            Username = "testuser",
            Email = "test@example.com",
            Contraseña = "contraseña123"
        });

        //Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<AuthRespuesta>();
        Assert.NotNull(body);
        Assert.True(body.UsuarioId > 0);
        Assert.Equal("testuser", body.Username);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task QueElRegistroConEmailDuplicadoDevuelva409()
    {
        //Arrange
        await using var factory = new AuthFactory();
        using var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/auth/registro", new
        {
            Username = "testuser",
            Email = "test@example.com",
            Contraseña = "contraseña123"
        });

        //Act
        var response = await client.PostAsJsonAsync("/api/auth/registro", new
        {
            Username = "otrouser",
            Email = "test@example.com",
            Contraseña = "otracontraseña123"
        });

        //Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task QueElRegistroConUsernameDuplicadoDevuelva409()
    {
        //Arrange
        await using var factory = new AuthFactory();
        using var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/auth/registro", new
        {
            Username = "testuser",
            Email = "primero@example.com",
            Contraseña = "contraseña123"
        });

        //Act
        var response = await client.PostAsJsonAsync("/api/auth/registro", new
        {
            Username = "testuser",
            Email = "segundo@example.com",
            Contraseña = "contraseña456"
        });

        //Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task QueElRegistroConUsernameDuplicadoEnDistintoCaseDevuelva409()
    {
        //Arrange
        await using var factory = new AuthFactory();
        using var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/auth/registro", new
        {
            Username = "TestUser",
            Email = "primero@example.com",
            Contraseña = "contraseña123"
        });

        //Act
        var response = await client.PostAsJsonAsync("/api/auth/registro", new
        {
            Username = "testuser",
            Email = "segundo@example.com",
            Contraseña = "contraseña456"
        });

        //Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData("", "test@example.com", "contraseña123")]
    [InlineData("ab", "test@example.com", "contraseña123")]
    [InlineData("user", "no-es-email", "contraseña123")]
    [InlineData("user", "", "contraseña123")]
    [InlineData("user", "test@example.com", "corta")]
    [InlineData("user", "test@example.com", "")]
    public async Task QueElRegistroConDatosInvalidosDevuelva400(
        string username, string email, string contraseña)
    {
        //Arrange
        await using var factory = new AuthFactory();
        using var client = factory.CreateClient();

        //Act
        var response = await client.PostAsJsonAsync("/api/auth/registro", new
        {
            Username = username,
            Email = email,
            Contraseña = contraseña
        });

        //Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    #endregion

    #region Login y Sesiones HTTP

    [Fact]
    public async Task QueGoogleValideLaAudienciaYElDesafioYDevuelvaLaSesionDeNostalgiar()
    {
        using var rsa = RSA.Create(2048);
        var clave = new RsaSecurityKey(rsa) { KeyId = "google-test" };
        await using var factory = new AuthFactory(clave);
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            HandleCookies = false
        });
        client.DefaultRequestHeaders.Add("X-Nostalgiar-Request", "1");

        using var desafio = await client.PostAsync("/api/auth/google/nonce", null);
        desafio.EnsureSuccessStatusCode();
        var nonce = (await desafio.Content.ReadFromJsonAsync<DesafioGoogle>())!.Nonce;
        var cookie = Assert.Single(desafio.Headers.GetValues("Set-Cookie")).Split(';')[0];

        using var otraAudiencia = await EnviarGoogleAsync(client, cookie, clave, "otro-cliente", nonce);
        using var otroDesafio = await EnviarGoogleAsync(client, cookie, clave, "google-client", "otro-nonce");
        Assert.Equal(HttpStatusCode.Unauthorized, otraAudiencia.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, otroDesafio.StatusCode);

        using var sinConfirmar = await EnviarGoogleAsync(client, cookie, clave, "google-client", nonce);
        Assert.Equal(HttpStatusCode.Conflict, sinConfirmar.StatusCode);
        Assert.Equal("GOOGLE_CREACION_REQUERIDA",
            (await sinConfirmar.Content.ReadFromJsonAsync<ErrorGoogle>())?.Codigo);
        Assert.False(sinConfirmar.Headers.Contains("Set-Cookie"));
        using (var scope = factory.Services.CreateScope())
        {
            Assert.Empty(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Usuarios.ToListAsync());
        }

        using var contratoAnterior = await EnviarGoogleAsync(client, cookie, clave, "google-client", nonce,
            usernameAnterior: "Mati");
        Assert.Equal(HttpStatusCode.Conflict, contratoAnterior.StatusCode);
        Assert.Equal("GOOGLE_CREACION_REQUERIDA",
            (await contratoAnterior.Content.ReadFromJsonAsync<ErrorGoogle>())?.Codigo);
        Assert.False(contratoAnterior.Headers.Contains("Set-Cookie"));

        using var cuentaExistente = await client.PostAsJsonAsync("/api/auth/registro",
            new { Username = "OCUPADO@example.com", Email = "otro@example.com", Contraseña = "contrasena-de-prueba" });
        Assert.Equal(HttpStatusCode.Created, cuentaExistente.StatusCode);

        using var nombreOcupado = await EnviarGoogleAsync(client, cookie, clave, "google-client", nonce,
            confirmarCreacionConCorreo: true, email: "ocupado@example.com");
        Assert.Equal(HttpStatusCode.Conflict, nombreOcupado.StatusCode);
        Assert.False(nombreOcupado.Headers.Contains("Set-Cookie"));

        var correo = $"Cuenta.{new string('a', 46)}@example.com";
        using var login = await EnviarGoogleAsync(client, cookie, clave, "google-client", nonce,
            confirmarCreacionConCorreo: true, email: correo);
        login.EnsureSuccessStatusCode();
        var sesion = (await login.Content.ReadFromJsonAsync<AuthRespuesta>())!;
        Assert.True(sesion.UsuarioId > 0);
        Assert.Equal(correo.ToLowerInvariant(), sesion.Email);
        Assert.Equal(sesion.Email, sesion.Username);
        Assert.False(sesion.EsAdmin);
        var cookies = login.Headers.GetValues("Set-Cookie");
        Assert.Contains(cookies, valor => valor.StartsWith("__Host-Nostalgiar.Refresh=") &&
            valor.Contains("httponly", StringComparison.OrdinalIgnoreCase));

        var falloPassword = await client.PostAsJsonAsync("/api/auth/login",
            new { Email = sesion.Email, Contrasena = "no-hay-contrasena-local" });
        Assert.Equal(HttpStatusCode.Unauthorized, falloPassword.StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", sesion.Token);
        using var edicion = await client.PatchAsJsonAsync("/api/usuario/me/username", new { Username = "Mati" });
        edicion.EnsureSuccessStatusCode();
        var perfil = await edicion.Content.ReadFromJsonAsync<ProyectoFinalTPI.Backend.Dtos.Usuario.UsuarioPerfilDto>();
        Assert.Equal("Mati", perfil?.Username);
    }

    private static async Task<HttpResponseMessage> EnviarGoogleAsync(HttpClient client, string cookie,
        SecurityKey clave, string audiencia, string nonce, bool confirmarCreacionConCorreo = false,
        string email = "test@example.com", string? usernameAnterior = null)
    {
        var token = new JwtSecurityToken("https://accounts.google.com", audiencia,
            [
                new Claim("sub", "identidad-estable-de-pruebas"),
                new Claim("email", email),
                new Claim("email_verified", "true", ClaimValueTypes.Boolean),
                new Claim("nonce", nonce)
            ], expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new(clave, SecurityAlgorithms.RsaSha256));
        using var solicitud = new HttpRequestMessage(HttpMethod.Post, "/api/auth/google");
        solicitud.Headers.Add("Cookie", cookie);
        var credential = new JwtSecurityTokenHandler().WriteToken(token);
        solicitud.Content = usernameAnterior is null
            ? JsonContent.Create(new { Credential = credential, ConfirmarCreacionConCorreo = confirmarCreacionConCorreo })
            : JsonContent.Create(new { Credential = credential, ConfirmarCreacion = true, Username = usernameAnterior });
        return await client.SendAsync(solicitud);
    }

    [Fact]
    public async Task QueElLoginExitosoDevuelva200()
    {
        //Arrange
        await using var factory = new AuthFactory();
        using var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/auth/registro", new
        {
            Username = "testuser",
            Email = "test@example.com",
            Contraseña = "contraseña123"
        });

        //Act
        var response = await client.PostAsJsonAsync("/api/auth/login", new
        {
            Email = "test@example.com",
            Contraseña = "contraseña123"
        });

        //Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<AuthRespuesta>();
        Assert.NotNull(body);
        Assert.False(string.IsNullOrEmpty(body.Token));
    }

    [Fact]
    public async Task QueElRefreshRoteCookieYLogoutImpidaVolverAUsarla()
    {
        //Arrange
        await using var factory = new AuthFactory();
        using var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            HandleCookies = false
        });
        var registro = await client.PostAsJsonAsync("/api/auth/registro", new
        {
            Username = "testuser",
            Email = "test@example.com",
            Contraseña = "contraseña123"
        });
        var primeraCookie = Assert.Single(registro.Headers.GetValues("Set-Cookie")).Split(';')[0];

        //Act & Assert - Refresh
        using var refreshRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        refreshRequest.Headers.Add("Cookie", primeraCookie);
        var refresh = await client.SendAsync(refreshRequest);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        var segundaCookie = Assert.Single(refresh.Headers.GetValues("Set-Cookie")).Split(';')[0];
        Assert.NotEqual(primeraCookie, segundaCookie);

        //Act & Assert - Logout
        using var logoutRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logoutRequest.Headers.Add("Cookie", segundaCookie);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(logoutRequest)).StatusCode);

        //Act & Assert - Refresh revocado
        using var refreshRevocadoRequest = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        refreshRevocadoRequest.Headers.Add("Cookie", segundaCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(refreshRevocadoRequest)).StatusCode);
    }

    [Fact]
    public async Task QueElLoginConContraseniaIncorrectaDevuelva401()
    {
        //Arrange
        await using var factory = new AuthFactory();
        using var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/auth/registro", new
        {
            Username = "testuser",
            Email = "test@example.com",
            Contraseña = "contraseña123"
        });

        //Act
        var response = await client.PostAsJsonAsync("/api/auth/login", new
        {
            Email = "test@example.com",
            Contraseña = "contraseña_incorrecta"
        });

        //Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task QueElLoginConEmailInexistenteDevuelva401()
    {
        //Arrange
        await using var factory = new AuthFactory();
        using var client = factory.CreateClient();

        //Act
        var response = await client.PostAsJsonAsync("/api/auth/login", new
        {
            Email = "noexiste@example.com",
            Contraseña = "contraseña123"
        });

        //Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("", "contraseña123")]
    [InlineData("no-es-email", "contraseña123")]
    [InlineData("test@example.com", "")]
    public async Task QueElLoginConDatosInvalidosDevuelva400(string email, string contraseña)
    {
        //Arrange
        await using var factory = new AuthFactory();
        using var client = factory.CreateClient();

        //Act
        var response = await client.PostAsJsonAsync("/api/auth/login", new
        {
            Email = email,
            Contraseña = contraseña
        });

        //Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    #endregion

    #region Clases Auxiliares

    private sealed class AuthFactory(SecurityKey? claveGoogle = null)
        : Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:Clave"]     = "clave-de-testing-no-usar-en-produccion-32ch",
                    ["Jwt:Emisor"]    = "nostalgia-backend",
                    ["Jwt:Audiencia"] = "nostalgia-frontend",
                    ["GoogleAuth:ClientId"] = claveGoogle is null ? null : "google-client"
                });
            });
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
                var nombre = Guid.NewGuid().ToString();
                services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(nombre));
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                if (claveGoogle is not null)
                {
                    var metadata = new OpenIdConnectConfiguration();
                    metadata.SigningKeys.Add(claveGoogle);
                    services.AddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(
                        new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata));
                }
            });
        }
    }

    private record AuthRespuesta(string Token, int UsuarioId, string Username, string Email, bool EsAdmin);
    private record DesafioGoogle(string Nonce);
    private record ErrorGoogle(string Codigo);

    #endregion
}
