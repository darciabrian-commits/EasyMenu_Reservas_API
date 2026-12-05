using System.Net;
using System.Net.Http.Json;
using EasyMenu.Reservas.API.Data;
using EasyMenu.Reservas.API.DTOs.Reservas;
using EasyMenu.Reservas.API.Models;
using EasyMenu.Reservas.API.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace EasyMenu.Reservas.Tests;

public sealed class PublicReservationApiTests
{
    private const string IdempotencyKey = "123e4567-e89b-42d3-a456-426614174000";

    static PublicReservationApiTests()
    {
        Environment.SetEnvironmentVariable(
            "ConnectionStrings__DefaultConnection",
            "Server=reservas-test.invalid;Database=NotConnected;User Id=unused;Password=unused;Encrypt=True;Connect Timeout=1;");
    }

    [Fact]
    public async Task PublicCreate_ReplaysLostResponse_AllowsPrivateQueryAndIdempotentCancel()
    {
        using var factory = new PublicReservationsApiFactory();
        using var client = factory.CreateClient();
        await CrearMesaAsync(client, factory.ServiceKey, 8, 4);
        await CrearMesaAsync(client, factory.ServiceKey, 2, 2);
        await CrearMesaAsync(client, factory.ServiceKey, 1, 2);

        var payload = CrearPayload(personas: 2);
        using var firstRequest = CrearSolicitudPublica(payload);
        using var firstResponse = await client.SendAsync(firstRequest);
        var firstBody = await firstResponse.Content.ReadAsStringAsync();

        using var retryRequest = CrearSolicitudPublica(payload);
        using var retryResponse = await client.SendAsync(retryRequest);
        var retryBody = await retryResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
        Assert.Equal(firstBody, retryBody);
        Assert.DoesNotContain("Cliente Privado", firstBody, StringComparison.Ordinal);
        Assert.DoesNotContain("70001122", firstBody, StringComparison.Ordinal);
        Assert.DoesNotContain("\"id\"", firstBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("mesaId", firstBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("telefono", firstBody, StringComparison.OrdinalIgnoreCase);

        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider
                .GetRequiredService<EasyMenuReservasDbContext>();
            var reserva = await context.Reservas.SingleAsync();
            var mesa = await context.Mesas.SingleAsync(m => m.Id == reserva.MesaId);
            Assert.Equal(1, mesa.Numero);
            Assert.Equal(2, mesa.Capacidad);
            Assert.Equal(90, reserva.DuracionMinutos);
            Assert.Equal("PENDIENTE", reserva.Estado);
            Assert.Equal(
                ReservaPublicaCredential.CalcularHash(IdempotencyKey),
                reserva.CodigoConsultaHash);

            var configuration = await context.ConfiguracionRestaurante
                .SingleAsync(item => item.Id == ConfiguracionRestaurante.IdUnico);
            configuration.ReservasPublicasHabilitadas = false;
            await context.SaveChangesAsync();
        }

        using var lookupRequest = new HttpRequestMessage(
            HttpMethod.Get,
            "/api/public/reservas/consulta");
        lookupRequest.Headers.Add("X-Reserva-Codigo", IdempotencyKey);
        using var lookup = await client.SendAsync(lookupRequest);
        var lookupBody = await lookup.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
        Assert.Equal("no-store", lookup.Headers.CacheControl?.ToString());
        Assert.DoesNotContain("Cliente Privado", lookupBody, StringComparison.Ordinal);

        using var cancelRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/public/reservas/cancelar");
        cancelRequest.Headers.Add("X-Reserva-Codigo", IdempotencyKey);
        using var cancelResponse = await client.SendAsync(cancelRequest);
        using var repeatedCancelRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/public/reservas/cancelar");
        repeatedCancelRequest.Headers.Add("X-Reserva-Codigo", IdempotencyKey);
        using var repeatedCancel = await client.SendAsync(repeatedCancelRequest);
        Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repeatedCancel.StatusCode);
    }

    [Fact]
    public async Task ReusarClaveConContenidoDiferente_DebeDevolverConflicto()
    {
        using var factory = new PublicReservationsApiFactory();
        using var client = factory.CreateClient();
        await CrearMesaAsync(client, factory.ServiceKey, 1, 4);

        using var first = await client.SendAsync(
            CrearSolicitudPublica(CrearPayload(personas: 2)));
        var changedPayload = CrearPayload(personas: 3);
        using var second = await client.SendAsync(
            CrearSolicitudPublica(changedPayload));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task ClienteNoPuedeEnviarMesaEstadoNiDuracion()
    {
        using var factory = new PublicReservationsApiFactory();
        using var client = factory.CreateClient();
        var payload = new
        {
            nombreCliente = "Cliente",
            fechaReserva = CrearPayload(personas: 2).FechaReserva,
            horaReserva = new TimeOnly(18, 0),
            cantidadPersonas = 2,
            mesaId = 999,
            estado = "CONFIRMADA",
            duracionMinutos = 1
        };
        using var request = CrearSolicitudPublica(payload);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider
            .GetRequiredService<EasyMenuReservasDbContext>();
        Assert.Empty(await context.Reservas.ToListAsync());
    }

    [Fact]
    public async Task ReservaAtendida_NoSePuedeCancelarPorLaRutaPublica()
    {
        using var factory = new PublicReservationsApiFactory();
        using var client = factory.CreateClient();
        await CrearMesaAsync(client, factory.ServiceKey, 1, 4);
        using var create = await client.SendAsync(
            CrearSolicitudPublica(CrearPayload(personas: 2)));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        int reservationId;
        using (var scope = factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider
                .GetRequiredService<EasyMenuReservasDbContext>();
            reservationId = (await context.Reservas.SingleAsync()).Id;
        }

        using var update = new HttpRequestMessage(
            HttpMethod.Patch,
            $"/api/Reservas/{reservationId}/estado")
        {
            Content = JsonContent.Create(new { estado = "ATENDIDA" })
        };
        update.Headers.Add(
            ServiceApiKeyAuthenticationHandler.HeaderName,
            factory.ServiceKey);
        using var updateResponse = await client.SendAsync(update);
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

        using var cancel = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/public/reservas/cancelar");
        cancel.Headers.Add("X-Reserva-Codigo", IdempotencyKey);
        using var cancelResponse = await client.SendAsync(cancel);

        Assert.Equal(HttpStatusCode.Conflict, cancelResponse.StatusCode);
    }

    [Fact]
    public async Task CrearReservaPublica_SinClaveUUIDv4_DebeRechazarse()
    {
        using var factory = new PublicReservationsApiFactory();
        using var client = factory.CreateClient();
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/public/reservas")
        {
            Content = JsonContent.Create(CrearPayload(personas: 2))
        };
        request.Headers.Add("Idempotency-Key", "not-a-uuid-v4");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(false, "18:00:00", HttpStatusCode.BadRequest)]
    [InlineData(true, "18:00:00.001", HttpStatusCode.BadRequest)]
    public async Task CrearReservaPublica_ExigeFechaHoraPresentesYConPrecisionDeMinuto(
        bool includeTime,
        string time,
        HttpStatusCode expectedStatus)
    {
        using var factory = new PublicReservationsApiFactory();
        using var client = factory.CreateClient();
        var date = CrearPayload(personas: 2).FechaReserva;
        var payload = includeTime
            ? (object)new
            {
                nombreCliente = "Cliente",
                fechaReserva = date,
                horaReserva = time,
                cantidadPersonas = 2
            }
            : new
            {
                nombreCliente = "Cliente",
                fechaReserva = date,
                cantidadPersonas = 2
            };
        using var response = await client.SendAsync(CrearSolicitudPublica(payload));

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    [Theory]
    [InlineData(false, HttpStatusCode.ServiceUnavailable)]
    [InlineData(true, HttpStatusCode.OK)]
    public async Task ReservasPublicasEnProduccion_RequierenInterruptorTecnico(
        bool safetySwitchEnabled,
        HttpStatusCode expectedStatus)
    {
        using var factory = new PublicReservationsApiFactory(
            production: true,
            productionSafetyEnabled: safetySwitchEnabled);
        using var client = factory.CreateClient();
        var payload = CrearPayload(personas: 2);

        using var response = await client.GetAsync(
            $"/api/public/reservas/disponibilidad?fecha={payload.FechaReserva:yyyy-MM-dd}" +
            $"&hora={payload.HoraReserva:HH:mm}&cantidadPersonas=2");

        Assert.Equal(expectedStatus, response.StatusCode);
    }

    [Fact]
    public async Task DisponibilidadSinMesaSuficiente_DebeSerFalsaYCrearDebeConflictuar()
    {
        using var factory = new PublicReservationsApiFactory();
        using var client = factory.CreateClient();
        await CrearMesaAsync(client, factory.ServiceKey, 1, 2);
        var payload = CrearPayload(personas: 4);

        using var availability = await client.GetAsync(
            $"/api/public/reservas/disponibilidad?fecha={payload.FechaReserva:yyyy-MM-dd}" +
            $"&hora={payload.HoraReserva:HH:mm}&cantidadPersonas=4");
        using var create = await client.SendAsync(CrearSolicitudPublica(payload));
        var availabilityBody = await availability.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, availability.StatusCode);
        Assert.Contains(
            "\"disponible\":false",
            availabilityBody,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
    }

    [Fact]
    public async Task RutasPublicas_AplicanLimiteDeSolicitudes()
    {
        using var factory = new PublicReservationsApiFactory();
        using var client = factory.CreateClient();
        var payload = CrearPayload(personas: 2);
        var path = $"/api/public/reservas/disponibilidad?fecha={payload.FechaReserva:yyyy-MM-dd}" +
            $"&hora={payload.HoraReserva:HH:mm}&cantidadPersonas=2";

        for (var index = 0; index < 30; index++)
        {
            using var allowed = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var limited = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task PublicAvailabilityIsAnonymous_ButAdministrativeRoutesRemainProtected()
    {
        using var factory = new PublicReservationsApiFactory();
        using var client = factory.CreateClient();
        var payload = CrearPayload(personas: 2);

        using var publicResponse = await client.GetAsync(
            $"/api/public/reservas/disponibilidad?fecha={payload.FechaReserva:yyyy-MM-dd}" +
            $"&hora={payload.HoraReserva:HH:mm}&cantidadPersonas=2");
        using var adminResponse = await client.GetAsync("/api/Mesas");

        Assert.Equal(HttpStatusCode.OK, publicResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, adminResponse.StatusCode);
    }

    [Fact]
    public async Task PublicReservationsWithoutApprovedHours_RemainDisabled()
    {
        using var factory = new PublicReservationsApiFactory(
            enabled: false,
            scheduleConfigured: false);
        using var client = factory.CreateClient();
        var payload = CrearPayload(personas: 2);

        using var response = await client.GetAsync(
            $"/api/public/reservas/disponibilidad?fecha={payload.FechaReserva:yyyy-MM-dd}" +
            $"&hora={payload.HoraReserva:HH:mm}&cantidadPersonas=2");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    private static ReservaPublicaCreateDto CrearPayload(int personas)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/El_Salvador");
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
        return new ReservaPublicaCreateDto
        {
            NombreCliente = "Cliente Privado",
            Telefono = "70001122",
            FechaReserva = DateOnly.FromDateTime(localNow.AddDays(5)),
            HoraReserva = new TimeOnly(18, 0),
            CantidadPersonas = personas,
            Observaciones = "Sin datos adicionales"
        };
    }

    private static HttpRequestMessage CrearSolicitudPublica(object payload)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/public/reservas")
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add("Idempotency-Key", IdempotencyKey);
        return request;
    }

    private static async Task CrearMesaAsync(
        HttpClient client,
        string serviceKey,
        int numero,
        int capacidad)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/Mesas")
        {
            Content = JsonContent.Create(new { numero, capacidad })
        };
        request.Headers.Add(
            ServiceApiKeyAuthenticationHandler.HeaderName,
            serviceKey);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private sealed class PublicReservationsApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _databaseName = Guid.NewGuid().ToString();
        private readonly bool _enabled;
        private readonly bool _scheduleConfigured;
        private readonly bool _production;
        private readonly bool _productionSafetyEnabled;

        public string ServiceKey { get; } =
            Convert.ToBase64String(
                System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

        public PublicReservationsApiFactory(
            bool enabled = true,
            bool scheduleConfigured = true,
            bool production = false,
            bool productionSafetyEnabled = false)
        {
            _enabled = enabled;
            _scheduleConfigured = scheduleConfigured;
            _production = production;
            _productionSafetyEnabled = productionSafetyEnabled;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            var settings = new Dictionary<string, string?>
            {
                ["Authentication:ServiceApiKey"] = ServiceKey,
                ["ConnectionStrings:DefaultConnection"] =
                    "Server=reservas-test.invalid;Database=NotConnected;User Id=unused;Password=unused;Encrypt=True;Connect Timeout=1;",
                ["PublicReservations:WritePermitsPerMinute"] = "30",
                ["ReservationSecurity:AllowPublicReservationsInProduction"] =
                    _productionSafetyEnabled.ToString()
            };
            if (_production)
                builder.UseEnvironment("Production");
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
            });
        }

        protected override IHost CreateHost(IHostBuilder builder)
        {
            var host = base.CreateHost(builder);
            using var scope = host.Services.CreateScope();
            var context = scope.ServiceProvider
                .GetRequiredService<EasyMenuReservasDbContext>();
            var configuration = ConfiguracionRestaurante.CrearInicial();
            configuration.ReservasPublicasHabilitadas = _enabled;
            if (!_scheduleConfigured)
                configuration.HorariosSemanalesJson = "{}";
            context.ConfiguracionRestaurante.Add(configuration);
            context.SaveChanges();
            return host;
        }
    }
}
