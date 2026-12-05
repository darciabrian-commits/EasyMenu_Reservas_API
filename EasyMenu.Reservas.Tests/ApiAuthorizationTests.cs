using System.Security.Claims;
using System.Net;
using System.Text.Encodings.Web;
using System.Net.Http.Json;
using EasyMenu.Reservas.API.Data;
using EasyMenu.Reservas.API.Models;
using EasyMenu.Reservas.API.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;

namespace EasyMenu.Reservas.Tests;

public class ApiAuthorizationTests
{
    static ApiAuthorizationTests()
    {
        Environment.SetEnvironmentVariable(
            "ConnectionStrings__DefaultConnection",
            "Server=reservas-test.invalid;Database=NotConnected;User Id=unused;Password=unused;Encrypt=True;Connect Timeout=1;");
    }

    [Fact]
    public async Task SinCredenciales_ConsultaDeDatosPersonalesDevuelve401()
    {
        using var factory = new ReservasApiFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/Reservas");

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SinCredenciales_CrearMesaDevuelve401()
    {
        using var factory = new ReservasApiFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/api/Mesas",
            new { numero = 1, capacidad = 4 });

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ClaveDeServicioValida_PermiteAccesoDesdeBackend()
    {
        using var factory = new ReservasApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(
            ServiceApiKeyAuthenticationHandler.HeaderName,
            factory.ServiceKey);

        var response = await client.GetAsync("/api/Mesas");

        Assert.True(
            response.StatusCode == System.Net.HttpStatusCode.OK,
            $"Respuesta: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task ReservaDuplicada_Devuelve409SinExponerErrorSql()
    {
        using var factory = new ReservasApiFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(
            ServiceApiKeyAuthenticationHandler.HeaderName,
            factory.ServiceKey);

        var mesaResponse = await client.PostAsJsonAsync(
            "/api/Mesas",
            new { numero = 1, capacidad = 4 });
        Assert.Equal(System.Net.HttpStatusCode.Created, mesaResponse.StatusCode);

        var payload = new
        {
            nombreCliente = "Cliente HTTP",
            telefono = "70000000",
            fechaReserva = DateOnly.FromDateTime(DateTime.Now.AddDays(5)),
            horaReserva = new TimeOnly(18, 0),
            cantidadPersonas = 2,
            mesaId = 1,
            observaciones = (string?)null
        };

        var primera = await client.PostAsJsonAsync("/api/Reservas", payload);
        var duplicada = await client.PostAsJsonAsync("/api/Reservas", payload);
        var cuerpo = await duplicada.Content.ReadAsStringAsync();

        Assert.Equal(System.Net.HttpStatusCode.Created, primera.StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Conflict, duplicada.StatusCode);
        Assert.DoesNotContain("SqlException", cuerpo, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("reserva", cuerpo, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MesaConReservaFutura_NoPuedeDesactivarseYDevuelve409()
    {
        using var factory = new ReservasApiFactory();
        using var client = CrearClienteAutenticado(factory);

        var mesa = await client.PostAsJsonAsync(
            "/api/Mesas",
            new { numero = 1, capacidad = 4 });
        Assert.Equal(System.Net.HttpStatusCode.Created, mesa.StatusCode);

        var reserva = await client.PostAsJsonAsync(
            "/api/Reservas",
            CrearPayloadReserva(1, 2));
        Assert.Equal(System.Net.HttpStatusCode.Created, reserva.StatusCode);

        var actualizacion = await client.PutAsJsonAsync(
            "/api/Mesas/1",
            new { numero = 1, capacidad = 4, activa = false });

        Assert.Equal(System.Net.HttpStatusCode.Conflict, actualizacion.StatusCode);
    }

    [Fact]
    public async Task MesaConReservaFutura_NoPuedeReducirCapacidadYDevuelve409()
    {
        using var factory = new ReservasApiFactory();
        using var client = CrearClienteAutenticado(factory);

        var mesa = await client.PostAsJsonAsync(
            "/api/Mesas",
            new { numero = 1, capacidad = 4 });
        Assert.Equal(System.Net.HttpStatusCode.Created, mesa.StatusCode);

        var reserva = await client.PostAsJsonAsync(
            "/api/Reservas",
            CrearPayloadReserva(1, 4));
        Assert.Equal(System.Net.HttpStatusCode.Created, reserva.StatusCode);

        var actualizacion = await client.PutAsJsonAsync(
            "/api/Mesas/1",
            new { numero = 1, capacidad = 2, activa = true });

        Assert.Equal(System.Net.HttpStatusCode.Conflict, actualizacion.StatusCode);
    }

    [Fact]
    public async Task ClaveDeServicioNoConfigurada_CierraElAcceso()
    {
        using var factory = new ReservasApiFactory(serviceKeyConfigured: false);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(
            ServiceApiKeyAuthenticationHandler.HeaderName,
            factory.ServiceKey);

        var response = await client.GetAsync("/api/Reservas");

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ClaveDeServicioInvalida_NoSeExponeEnLaRespuesta()
    {
        using var factory = new ReservasApiFactory();
        using var client = factory.CreateClient();
        const string invalidKey = "invalid-service-credential";
        client.DefaultRequestHeaders.Add(
            ServiceApiKeyAuthenticationHandler.HeaderName,
            invalidKey);

        var response = await client.GetAsync("/api/Mesas");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(invalidKey, body, StringComparison.Ordinal);
        Assert.DoesNotContain(factory.ServiceKey, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TodasLasRutasAdministrativas_RequierenAutenticacion()
    {
        using var factory = new ReservasApiFactory();
        using var client = factory.CreateClient();
        var requests = new (HttpMethod Method, string Path, string? Body)[]
        {
            (HttpMethod.Get, "/api/Mesas", null),
            (HttpMethod.Get, "/api/Mesas/1", null),
            (HttpMethod.Post, "/api/Mesas", """{"numero":1,"capacidad":4}"""),
            (HttpMethod.Put, "/api/Mesas/1", """{"numero":1,"capacidad":4,"activa":true}"""),
            (HttpMethod.Get, "/api/Reservas", null),
            (HttpMethod.Get, "/api/Reservas/1", null),
            (HttpMethod.Get, "/api/Reservas/fecha/2099-01-01", null),
            (HttpMethod.Post, "/api/Reservas", """{"nombreCliente":"Cliente","fechaReserva":"2099-01-01","horaReserva":"18:00","cantidadPersonas":2,"mesaId":1}"""),
            (HttpMethod.Put, "/api/Reservas/1", """{"nombreCliente":"Cliente","fechaReserva":"2099-01-01","horaReserva":"18:00","cantidadPersonas":2,"mesaId":1}"""),
            (new HttpMethod("PATCH"), "/api/Reservas/1/estado", """{"estado":"CANCELADA"}""")
        };

        foreach (var (method, path, body) in requests)
        {
            using var request = new HttpRequestMessage(method, path);
            if (body is not null)
                request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

            using var response = await client.SendAsync(request);
            Assert.True(
                response.StatusCode == System.Net.HttpStatusCode.Unauthorized,
                $"{method} {path} devolvió {(int)response.StatusCode}.");
        }
    }

    [Fact]
    public async Task UsuarioAutenticadoSinPermisoAdministrativo_Devuelve403()
    {
        using var factory = new ReservasApiFactory(authenticatedWithoutAdminScope: true);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/Reservas");

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ConfiguracionRestaurante_ExigeCredencialConPermisoEspecifico()
    {
        using var factory = new ReservasApiFactory();
        using var anonymousClient = factory.CreateClient();
        using var anonymous = await anonymousClient.GetAsync(
            "/api/configuracion-restaurante");

        using var serviceClient = CrearClienteAutenticado(factory);
        using var serviceOnly = await serviceClient.GetAsync(
            "/api/configuracion-restaurante");

        using var configurationClient = factory.CreateClient();
        configurationClient.DefaultRequestHeaders.Add(
            ServiceApiKeyAuthenticationHandler.ConfigurationHeaderName,
            factory.ConfigurationKey);
        using var authorized = await configurationClient.GetAsync(
            "/api/configuracion-restaurante");
        using var configurationCannotManageReservations =
            await configurationClient.GetAsync("/api/Mesas");

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, serviceOnly.StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.OK, authorized.StatusCode);
        Assert.Equal(
            System.Net.HttpStatusCode.Forbidden,
            configurationCannotManageReservations.StatusCode);
    }

    [Fact]
    public async Task SinProxyConfigurado_UnOrigenRemotoNoPuedeFalsificarCabecerasReenviadas()
    {
        using var factory = new ReservasApiFactory(configureKnownProxy: false);
        var options = factory.Services
            .GetRequiredService<IOptions<ForwardedHeadersOptions>>()
            .Value;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");
            await next();
        });
        app.UseForwardedHeaders(options);
        app.Run(context => context.Response.WriteAsync(
            $"{context.Request.Scheme}|{context.Connection.RemoteIpAddress}"));
        await app.StartAsync();
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.5");

        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal("http|192.0.2.10", body);
        Assert.Contains(IPAddress.Loopback, options.KnownProxies);
        Assert.Contains(IPAddress.IPv6Loopback, options.KnownProxies);
        await app.StopAsync();
    }

    [Fact]
    public void EncabezadosReenviados_SoloConfianEnProxiesConfigurados()
    {
        using var factory = new ReservasApiFactory();
        var configuration = factory.Services.GetRequiredService<IConfiguration>();
        var options = factory.Services
            .GetRequiredService<IOptions<ForwardedHeadersOptions>>()
            .Value;

        Assert.Equal("127.0.0.1", configuration["ReverseProxy:KnownProxies:0"]);
        Assert.Equal(
            ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            options.ForwardedHeaders);
        Assert.Equal(1, options.ForwardLimit);
        Assert.Contains(IPAddress.Parse("127.0.0.1"), options.KnownProxies);
        Assert.Contains(IPAddress.IPv6Loopback, options.KnownProxies);
        Assert.Empty(options.KnownIPNetworks);
    }

    [Theory]
    [InlineData("127.0.0.1", "https|198.51.100.5")]
    [InlineData("192.0.2.10", "http|192.0.2.10")]
    public async Task XForwardedProto_SoloSeAceptaDeUnProxyConfiable(
        string peerAddress,
        string expectedScheme)
    {
        using var factory = new ReservasApiFactory();
        var options = factory.Services
            .GetRequiredService<IOptions<ForwardedHeadersOptions>>()
            .Value;
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(peerAddress);
            await next();
        });
        app.UseForwardedHeaders(options);
        app.Run(context => context.Response.WriteAsync(
            $"{context.Request.Scheme}|{context.Connection.RemoteIpAddress}"));
        await app.StartAsync();
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.5");

        var response = await client.SendAsync(request);
        var scheme = await response.Content.ReadAsStringAsync();

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expectedScheme, scheme);
        await app.StopAsync();
    }

    private sealed class ReservasApiFactory : WebApplicationFactory<Program>
    {
        private readonly bool _authenticatedWithoutAdminScope;
        private readonly bool _serviceKeyConfigured;
        private readonly bool _configureKnownProxy;
        private readonly string _databaseName = Guid.NewGuid().ToString();

        public string ServiceKey { get; } =
            Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        public string ConfigurationKey { get; } =
            Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

        public ReservasApiFactory(
            bool authenticatedWithoutAdminScope = false,
            bool serviceKeyConfigured = true,
            bool configureKnownProxy = true)
        {
            _authenticatedWithoutAdminScope = authenticatedWithoutAdminScope;
            _serviceKeyConfigured = serviceKeyConfigured;
            _configureKnownProxy = configureKnownProxy;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            var settings = new Dictionary<string, string?>
            {
                ["Authentication:ServiceApiKey"] =
                    _serviceKeyConfigured ? ServiceKey : null,
                ["Authentication:ConfigurationApiKey"] = ConfigurationKey,
                ["ConnectionStrings:DefaultConnection"] =
                    "Server=reservas-test.invalid;Database=NotConnected;User Id=unused;Password=unused;Encrypt=True;Connect Timeout=1;"
            };
            if (_configureKnownProxy)
                settings["ReverseProxy:KnownProxies:0"] = "127.0.0.1";
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(settings));

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<EasyMenuReservasDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<EasyMenuReservasDbContext>>();
                services.RemoveAll<EasyMenuReservasDbContext>();
                services.RemoveAll<IDbContextFactory<EasyMenuReservasDbContext>>();
                services.AddDbContextFactory<EasyMenuReservasDbContext>(options =>
                    options.UseInMemoryDatabase(_databaseName));

                if (_authenticatedWithoutAdminScope)
                {
                    services.AddAuthentication(options =>
                    {
                        options.DefaultAuthenticateScheme = "TestWithoutAdmin";
                        options.DefaultChallengeScheme = "TestWithoutAdmin";
                        options.DefaultForbidScheme = "TestWithoutAdmin";
                    }).AddScheme<AuthenticationSchemeOptions, TestWithoutAdminHandler>(
                        "TestWithoutAdmin",
                        _ => { });
                }
            });
        }

        protected override IHost CreateHost(IHostBuilder builder)
        {
            var host = base.CreateHost(builder);
            using var scope = host.Services.CreateScope();
            var context = scope.ServiceProvider
                .GetRequiredService<EasyMenuReservasDbContext>();
            context.ConfiguracionRestaurante.Add(ConfiguracionRestaurante.CrearInicial());
            context.SaveChanges();
            return host;
        }
    }

    private static HttpClient CrearClienteAutenticado(ReservasApiFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(
            ServiceApiKeyAuthenticationHandler.HeaderName,
            factory.ServiceKey);
        return client;
    }

    private static object CrearPayloadReserva(int mesaId, int personas)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/El_Salvador");
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
        return new
        {
            nombreCliente = "Cliente HTTP",
            telefono = "70000000",
            fechaReserva = DateOnly.FromDateTime(localNow.AddDays(5)),
            horaReserva = new TimeOnly(18, 0),
            cantidadPersonas = personas,
            mesaId,
            observaciones = (string?)null
        };
    }

    private sealed class TestWithoutAdminHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public TestWithoutAdminHandler(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder)
            : base(options, logger, encoder)
        {
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity(
                [new Claim("scope", "reservas.read")],
                Scheme.Name);
            var ticket = new AuthenticationTicket(
                new ClaimsPrincipal(identity),
                Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
