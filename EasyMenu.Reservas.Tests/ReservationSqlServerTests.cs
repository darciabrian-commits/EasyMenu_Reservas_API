using EasyMenu.Reservas.API.Data;
using EasyMenu.Reservas.API.Configuration;
using EasyMenu.Reservas.API.DTOs.Configuracion;
using EasyMenu.Reservas.API.DTOs.Reservas;
using EasyMenu.Reservas.API.Models;
using EasyMenu.Reservas.API.Security;
using EasyMenu.Reservas.API.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.MsSql;

namespace EasyMenu.Reservas.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqlServerTestCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SqlServer";
}

[Collection(SqlServerTestCollection.Name)]
public sealed class ReservationSqlServerTests
{
    private readonly SqlServerFixture _fixture;

    public ReservationSqlServerTests(SqlServerFixture fixture)
    {
        _fixture = fixture;
    }

[Fact]
public async Task Configuracion_DuracionNuevaSeAplicaEnReservasPublicasYAdministrativasSinAlterarLasExistentes()
{
    var databaseName = await _fixture.CreateDatabaseAsync();
    var mesaId = await CrearMesaAsync(databaseName, 1);
    var configuracion = new ConfiguracionRestauranteService(
        _fixture.CreateContext(databaseName));
    var current = await configuracion.ObtenerAsync();
    var update = CrearActualizacion(current, duration: 60);
    await configuracion.ActualizarAsync(update);

    int reservationId;
    await using (var context = _fixture.CreateContext(databaseName))
    {
        var reservation = await new ReservaService(context).CrearAsync(
            CrearReserva(mesaId));
        reservationId = reservation.Id;
        Assert.Equal(60, reservation.DuracionMinutos);
    }

    await HabilitarReservasPublicasAsync(databaseName);
    await using (var context = _fixture.CreateContext(databaseName))
    {
        var request = CrearSolicitudPublica();
        request.FechaReserva = request.FechaReserva!.Value.AddDays(1);
        var service = new ReservaPublicaService(
            context,
            new DisponibilidadService(context),
            NullLogger<ReservaPublicaService>.Instance,
            contextFactory: _fixture.CreateContextFactory(databaseName));
        var result = await service.CrearAsync(
            request,
            ReservaPublicaCredential.CalcularHash(Guid.NewGuid().ToString("D")),
            ReservaPublicaCredential.CalcularHashSolicitud(request));
        Assert.Equal(60, result.Reserva.DuracionMinutos);
    }

    await using (var context = _fixture.CreateContext(databaseName))
    {
        var service = new ConfiguracionRestauranteService(context);
        var currentSettings = await service.ObtenerAsync();
        await service.ActualizarAsync(CrearActualizacion(currentSettings, duration: 45));
    }

    await using var verify = _fixture.CreateContext(databaseName);
    Assert.Equal(60, (await verify.Reservas.SingleAsync(r => r.Id == reservationId))
        .DuracionMinutos);
    Assert.Equal(60, (await verify.Reservas.SingleAsync(r =>
        r.CodigoConsultaHash != null)).DuracionMinutos);
}

[Fact]
public async Task HorarioEspecial_CierraLaFechaYOtorgaPrecedenciaAlHorarioEspecial()
{
    var databaseName = await _fixture.CreateDatabaseAsync();
    await using var context = _fixture.CreateContext(databaseName);
    var service = new ConfiguracionRestauranteService(context);
    var current = await service.ObtenerAsync();
    var specialDate = DateOnly.FromDateTime(DateTime.Today.AddDays(5));
    var update = CrearActualizacion(current);
    update = update with
    {
        HorariosEspeciales = new Dictionary<string, List<HorarioAtencionDto>>
        {
            [specialDate.ToString("yyyy-MM-dd")] = [],
            [specialDate.AddDays(1).ToString("yyyy-MM-dd")] =
            [
                new HorarioAtencionDto("12:00", "15:00")
            ]
        }
    };
    await service.ActualizarAsync(update);

    await Assert.ThrowsAsync<ArgumentException>(() =>
        service.ValidarHorarioAsync(specialDate, new TimeOnly(18, 0), 90));
    await service.ValidarHorarioAsync(
        specialDate.AddDays(1),
        new TimeOnly(13, 30),
        90);
    await Assert.ThrowsAsync<ArgumentException>(() =>
        service.ValidarHorarioAsync(
            specialDate.AddDays(1),
            new TimeOnly(14, 0),
            90));
}

[Fact]
public async Task ActualizarConfiguracion_ConflictaConReservaFuturaYNoLaModifica()
{
    var databaseName = await _fixture.CreateDatabaseAsync();
    var mesaId = await CrearMesaAsync(databaseName, 1);
    await CrearReservaEnMesaAsync(databaseName, mesaId);
    await using var context = _fixture.CreateContext(databaseName);
    var service = new ConfiguracionRestauranteService(context);
    var current = await service.ObtenerAsync();
    var incompatible = CrearActualizacion(current);
    incompatible = incompatible with
    {
        HorariosSemanales = incompatible.HorariosSemanales.ToDictionary(
            entry => entry.Key,
            entry => entry.Value
                .Select(_ => new HorarioAtencionDto("10:00", "17:00"))
                .ToList())
    };

    await Assert.ThrowsAsync<ConfiguracionRestauranteConflictException>(() =>
        service.ActualizarAsync(incompatible));

    var unchanged = await service.ObtenerAsync();
    Assert.Equal(90, unchanged.DuracionReservaMinutos);
    Assert.All(
        unchanged.HorariosSemanales.Values.SelectMany(windows => windows),
        window => Assert.Equal("21:00", window.Cierre));
}

[Fact]
public async Task ActualizarConfiguracion_RechazaVersionObsoleta()
{
    var databaseName = await _fixture.CreateDatabaseAsync();
    await using var context = _fixture.CreateContext(databaseName);
    var service = new ConfiguracionRestauranteService(context);
    var current = await service.ObtenerAsync();
    await service.ActualizarAsync(CrearActualizacion(current, duration: 75));

    await Assert.ThrowsAsync<ConfiguracionRestauranteConflictException>(() =>
        service.ActualizarAsync(CrearActualizacion(current, duration: 60)));
}

    private static ActualizarConfiguracionRestauranteRequest CrearActualizacion(
        ConfiguracionRestauranteResponseDto current,
        int? duration = null)
    {
        return new ActualizarConfiguracionRestauranteRequest
        {
            HorariosSemanales = current.HorariosSemanales.ToDictionary(
                entry => entry.Key,
                entry => entry.Value
                    .Select(window => new HorarioAtencionDto(
                        window.Apertura,
                        window.Cierre))
                    .ToList()),
            HorariosEspeciales = current.HorariosEspeciales.ToDictionary(
                entry => entry.Key,
                entry => entry.Value
                    .Select(window => new HorarioAtencionDto(
                        window.Apertura,
                        window.Cierre))
                    .ToList()),
            DuracionReservaMinutos = duration ?? current.DuracionReservaMinutos,
            DuracionMaximaSesionConsumoMinutos =
                current.DuracionMaximaSesionConsumoMinutos,
            VigenciaCodigoTemporalMinutos = current.VigenciaCodigoTemporalMinutos,
            ToleranciaLlegadaTardiaMinutos = current.ToleranciaLlegadaTardiaMinutos,
            ReservasPublicasHabilitadas = current.ReservasPublicasHabilitadas,
            Version = current.Version
        };
    }

    [Fact]
    public async Task CreacionesConcurrentes_DejanUnaSolaReservaActiva()
    {
        var databaseName = await _fixture.CreateDatabaseAsync();
        var mesaId = await CrearMesaAsync(databaseName, 1);
        var outcomes = await EjecutarConcurrentemente(async _ =>
        {
            await using var context = _fixture.CreateContext(databaseName);
            await new ReservaService(context).CrearAsync(CrearReserva(mesaId));
        });

        Assert.Single(outcomes, succeeded => succeeded);
        Assert.Single(outcomes, succeeded => !succeeded);

        await using var verify = _fixture.CreateContext(databaseName);
        Assert.Equal(1, await verify.Reservas.CountAsync(r => r.Estado != "CANCELADA"));
    }

    [Fact]
    public async Task CreacionesPublicasConcurrentes_NoAsignanUnaMesaDosVeces()
    {
        var databaseName = await _fixture.CreateDatabaseAsync();
        var mesaId = await CrearMesaAsync(databaseName, 1);
        await HabilitarReservasPublicasAsync(databaseName);
        var outcomes = await EjecutarConcurrentemente(async index =>
        {
            await using var context = _fixture.CreateContext(databaseName);
            var service = new ReservaPublicaService(
                context,
                new DisponibilidadService(context),
                NullLogger<ReservaPublicaService>.Instance,
                contextFactory: _fixture.CreateContextFactory(databaseName));
            var request = CrearSolicitudPublica();
            var keyHash = ReservaPublicaCredential.CalcularHash(
                Guid.NewGuid().ToString("D"));
            await service.CrearAsync(
                request,
                keyHash,
                ReservaPublicaCredential.CalcularHashSolicitud(request));
        });

        Assert.Single(outcomes, succeeded => succeeded);
        Assert.Single(outcomes, succeeded => !succeeded);

        await using var verify = _fixture.CreateContext(databaseName);
        Assert.Equal(1, await verify.Reservas.CountAsync(r => r.MesaId == mesaId));
    }

    [Fact]
    public async Task CreacionesPublicasConcurrentes_ConLaMismaClaveRecuperanLaReservaPersistida()
    {
        var databaseName = await _fixture.CreateDatabaseAsync();
        await CrearMesaAsync(databaseName, 1);
        await HabilitarReservasPublicasAsync(databaseName);
        var keyHash = ReservaPublicaCredential.CalcularHash(
            Guid.NewGuid().ToString("D"));
        var requestHash = ReservaPublicaCredential.CalcularHashSolicitud(
            CrearSolicitudPublica());
        var start = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 2).Select(async _ =>
        {
            await start.Task;
            await using var context = _fixture.CreateContext(databaseName);
            var service = new ReservaPublicaService(
                context,
                new DisponibilidadService(context),
                NullLogger<ReservaPublicaService>.Instance,
                contextFactory: _fixture.CreateContextFactory(databaseName));
            return await service.CrearAsync(
                CrearSolicitudPublica(),
                keyHash,
                requestHash);
        }).ToArray();

        start.SetResult();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(results[0].Reserva.FechaReserva, results[1].Reserva.FechaReserva);
        Assert.Equal(results[0].Reserva.HoraReserva, results[1].Reserva.HoraReserva);
        Assert.Equal(results[0].Reserva.Estado, results[1].Reserva.Estado);
        Assert.Single(results, result => !result.Repetida);
        Assert.Single(results, result => result.Repetida);
        await using var verify = _fixture.CreateContext(databaseName);
        Assert.Single(await verify.Reservas.ToListAsync());
        Assert.Single(await verify.IdempotenciasReserva.ToListAsync());
    }

    [Fact]
    public async Task CrearMesasConcurrentementeConMismoNumero_SoloUnaSePersiste()
    {
        var databaseName = await _fixture.CreateDatabaseAsync();
        var outcomes = await EjecutarConcurrentemente(async _ =>
        {
            await using var context = _fixture.CreateContext(databaseName);
            await new MesaService(context).CrearAsync(1, 4);
        });

        Assert.Single(outcomes, succeeded => succeeded);
        Assert.Single(outcomes, succeeded => !succeeded);
        await using var verify = _fixture.CreateContext(databaseName);
        Assert.Single(await verify.Mesas.ToListAsync());
    }

    [Fact]
    public async Task ActualizacionesConcurrentes_DejanUnaSolaReservaEnElHorario()
    {
        var databaseName = await _fixture.CreateDatabaseAsync();
        var (mesaDestino, mesaOrigenUno, mesaOrigenDos) =
            await CrearMesasAsync(databaseName);
        var fechaObjetivo = DateOnly.FromDateTime(DateTime.Now.AddDays(10));

        int primeraId;
        int segundaId;
        await using (var context = _fixture.CreateContext(databaseName))
        {
            var service = new ReservaService(context);
            var primera = CrearReserva(mesaOrigenUno);
            primera.FechaReserva = fechaObjetivo.AddDays(-2);
            var segunda = CrearReserva(mesaOrigenDos);
            segunda.FechaReserva = fechaObjetivo.AddDays(-1);
            primeraId = (await service.CrearAsync(primera)).Id;
            segundaId = (await service.CrearAsync(segunda)).Id;
        }

        var outcomes = await EjecutarConcurrentemente(async index =>
        {
            await using var context = _fixture.CreateContext(databaseName);
            var datos = CrearReserva(mesaDestino);
            datos.FechaReserva = fechaObjetivo;
            await new ReservaService(context).ActualizarAsync(
                index == 0 ? primeraId : segundaId,
                datos);
        });

        Assert.Single(outcomes, succeeded => succeeded);
        Assert.Single(outcomes, succeeded => !succeeded);

        await using var verify = _fixture.CreateContext(databaseName);
        Assert.Equal(1, await verify.Reservas.CountAsync(r =>
            r.MesaId == mesaDestino &&
            r.FechaReserva == fechaObjetivo &&
            r.HoraReserva == new TimeOnly(18, 0) &&
            r.Estado != "CANCELADA"));
    }

    [Fact]
    public async Task MigracionEIndice_UnHorarioCanceladoPuedeReservarseNuevamente()
    {
        var databaseName = await _fixture.CreateDatabaseAsync();
        var mesaId = await CrearMesaAsync(databaseName, 1);

        await using var context = _fixture.CreateContext(databaseName);
        var service = new ReservaService(context);
        var primera = await service.CrearAsync(CrearReserva(mesaId));
        await service.CambiarEstadoAsync(primera.Id, "CANCELADA");

        var segunda = await service.CrearAsync(CrearReserva(mesaId));

        Assert.NotEqual(primera.Id, segunda.Id);
        Assert.Equal(2, await context.Reservas.CountAsync());
    }

    [Fact]
    public async Task CambiarEstado_DeCanceladaAActivaConConflicto_DevuelveConflicto()
    {
        var databaseName = await _fixture.CreateDatabaseAsync();
        var mesaId = await CrearMesaAsync(databaseName, 1);
        await using var context = _fixture.CreateContext(databaseName);
        var service = new ReservaService(context);

        var primera = await service.CrearAsync(CrearReserva(mesaId));
        await service.CambiarEstadoAsync(primera.Id, "CANCELADA");
        await service.CrearAsync(CrearReserva(mesaId));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CambiarEstadoAsync(primera.Id, "CONFIRMADA"));

        Assert.Contains("reserva", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("CANCELADA",
            (await service.ObtenerPorIdAsync(primera.Id))!.Estado);
    }

    [Fact]
    public async Task Migraciones_CreanEsquemaEIndiceFiltradoEsperados()
    {
        var databaseName = await _fixture.CreateDatabaseAsync();
        await using var context = _fixture.CreateContext(databaseName);

        var appliedMigrations = await context.Database.GetAppliedMigrationsAsync();
        Assert.Equal(
            [
                "20261014045424_InitialCreate",
                "20261118010000_ReservaDisponibilidadActiva",
                "20261205003135_ReservaDuracionEIdempotencia",
                "20261205041331_ConfiguracionRestaurante"
            ],
            appliedMigrations);

        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText =
            """
            SELECT COUNT(*)
            FROM sys.indexes
            WHERE object_id = OBJECT_ID(N'dbo.Reservas')
              AND name = N'IX_Reservas_MesaId_FechaReserva_HoraReserva'
              AND is_unique = 1
              AND filter_definition IS NOT NULL;
            """;

        Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task Migracion_BackfilleaDuracionParaReservasLegadas()
    {
        var databaseName = await _fixture.CreateDatabaseAtPreviousMigrationAsync();
        var mesaId = await CrearMesaAsync(databaseName, 1);
        await InsertarReservaLegadaAsync(databaseName, mesaId, "2035-06-10", "18:00");

        await using var context = _fixture.CreateContext(databaseName);
        await context.Database.MigrateAsync();

        var reserva = await context.Reservas.SingleAsync();
        Assert.Equal(90, reserva.DuracionMinutos);
        Assert.Null(reserva.CodigoConsultaHash);
    }

    [Fact]
    public async Task Migracion_DetieneSolapamientosLegadosSinModificarRegistros()
    {
        var databaseName = await _fixture.CreateDatabaseAtPreviousMigrationAsync();
        var mesaId = await CrearMesaAsync(databaseName, 1);
        await InsertarReservaLegadaAsync(databaseName, mesaId, "2035-06-10", "18:00");
        await InsertarReservaLegadaAsync(databaseName, mesaId, "2035-06-10", "19:00");

        await using var context = _fixture.CreateContext(databaseName);
        var error = await Assert.ThrowsAsync<SqlException>(
            () => context.Database.MigrateAsync());

        Assert.Equal(51002, error.Number);
        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM [dbo].[Reservas]";
        Assert.Equal(2, Convert.ToInt32(await command.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task DesactivarMesaConcurrenteConReservaNueva_NoDejaReservaIncompatible()
    {
        var databaseName = await _fixture.CreateDatabaseAsync();
        var mesaId = await CrearMesaAsync(databaseName, 1);
        var outcomes = await EjecutarConcurrentemente(async index =>
        {
            await using var context = _fixture.CreateContext(databaseName);
            if (index == 0)
            {
                await new ReservaService(context).CrearAsync(CrearReserva(mesaId));
                return;
            }

            await new MesaService(context).ActualizarAsync(mesaId, 1, 4, false);
        });

        Assert.Single(outcomes, succeeded => succeeded);
        Assert.Single(outcomes, succeeded => !succeeded);

        await using var verify = _fixture.CreateContext(databaseName);
        var mesa = await verify.Mesas.SingleAsync(m => m.Id == mesaId);
        var hasActiveFutureReservation = await verify.Reservas.AnyAsync(r =>
            r.MesaId == mesaId && r.Estado != "CANCELADA");
        Assert.False(!mesa.Activa && hasActiveFutureReservation);
    }

    [Fact]
    public async Task ReducirCapacidadConcurrenteConReservaNueva_NoDejaReservaIncompatible()
    {
        var databaseName = await _fixture.CreateDatabaseAsync();
        var mesaId = await CrearMesaAsync(databaseName, 1);
        var outcomes = await EjecutarConcurrentemente(async index =>
        {
            await using var context = _fixture.CreateContext(databaseName);
            if (index == 0)
            {
                var reserva = CrearReserva(mesaId);
                reserva.CantidadPersonas = 4;
                await new ReservaService(context).CrearAsync(reserva);
                return;
            }

            await new MesaService(context).ActualizarAsync(mesaId, 1, 2, true);
        });

        Assert.Single(outcomes, succeeded => succeeded);
        Assert.Single(outcomes, succeeded => !succeeded);

        await using var verify = _fixture.CreateContext(databaseName);
        var mesa = await verify.Mesas.SingleAsync(m => m.Id == mesaId);
        var activeReservations = await verify.Reservas
            .Where(r => r.MesaId == mesaId && r.Estado != "CANCELADA")
            .ToListAsync();
        Assert.All(activeReservations, r => Assert.True(r.CantidadPersonas <= mesa.Capacidad));
    }

    [Fact]
    public async Task DesactivarMesaConcurrenteConActualizacionDeReserva_NoDejaReservaIncompatible()
    {
        var databaseName = await _fixture.CreateDatabaseAsync();
        var (mesaDestino, mesaOrigen, _) = await CrearMesasAsync(databaseName);
        var reservaId = await CrearReservaEnMesaAsync(databaseName, mesaOrigen);
        var outcomes = await EjecutarConcurrentemente(async index =>
        {
            await using var context = _fixture.CreateContext(databaseName);
            if (index == 0)
            {
                var datos = CrearReserva(mesaDestino);
                await new ReservaService(context).ActualizarAsync(reservaId, datos);
                return;
            }

            await new MesaService(context).ActualizarAsync(mesaDestino, 1, 4, false);
        });

        Assert.Single(outcomes, succeeded => succeeded);
        Assert.Single(outcomes, succeeded => !succeeded);

        await using var verify = _fixture.CreateContext(databaseName);
        var mesa = await verify.Mesas.SingleAsync(m => m.Id == mesaDestino);
        var reserva = await verify.Reservas.SingleAsync(r => r.Id == reservaId);
        Assert.False(!mesa.Activa && reserva.MesaId == mesaDestino);
    }

    [Fact]
    public async Task ReducirCapacidadConcurrenteConActualizacionDeReserva_NoDejaReservaIncompatible()
    {
        var databaseName = await _fixture.CreateDatabaseAsync();
        var (mesaDestino, mesaOrigen, _) = await CrearMesasAsync(databaseName);
        var reservaId = await CrearReservaEnMesaAsync(databaseName, mesaOrigen, 4);
        var outcomes = await EjecutarConcurrentemente(async index =>
        {
            await using var context = _fixture.CreateContext(databaseName);
            if (index == 0)
            {
                var datos = CrearReserva(mesaDestino);
                datos.CantidadPersonas = 4;
                await new ReservaService(context).ActualizarAsync(reservaId, datos);
                return;
            }

            await new MesaService(context).ActualizarAsync(mesaDestino, 1, 2, true);
        });

        Assert.Single(outcomes, succeeded => succeeded);
        Assert.Single(outcomes, succeeded => !succeeded);

        await using var verify = _fixture.CreateContext(databaseName);
        var mesa = await verify.Mesas.SingleAsync(m => m.Id == mesaDestino);
        var reserva = await verify.Reservas.SingleAsync(r => r.Id == reservaId);
        Assert.False(reserva.MesaId == mesaDestino && reserva.CantidadPersonas > mesa.Capacidad);
    }

    private async Task<int> CrearMesaAsync(string databaseName, int numero)
    {
        await using var context = _fixture.CreateContext(databaseName);
        var mesa = new Mesa
        {
            Numero = numero,
            Capacidad = 4,
            Activa = true,
            FechaCreacion = DateTime.Now
        };
        context.Mesas.Add(mesa);
        await context.SaveChangesAsync();
        return mesa.Id;
    }

    private async Task<(int destino, int origenUno, int origenDos)> CrearMesasAsync(
        string databaseName)
    {
        await using var context = _fixture.CreateContext(databaseName);
        var mesas = new[]
        {
            new Mesa { Numero = 1, Capacidad = 4, Activa = true },
            new Mesa { Numero = 2, Capacidad = 4, Activa = true },
            new Mesa { Numero = 3, Capacidad = 4, Activa = true }
        };
        context.Mesas.AddRange(mesas);
        await context.SaveChangesAsync();
        return (mesas[0].Id, mesas[1].Id, mesas[2].Id);
    }

    private async Task<int> CrearReservaEnMesaAsync(
        string databaseName,
        int mesaId,
        int cantidadPersonas = 2)
    {
        await using var context = _fixture.CreateContext(databaseName);
        var reserva = CrearReserva(mesaId);
        reserva.CantidadPersonas = cantidadPersonas;
        return (await new ReservaService(context).CrearAsync(reserva)).Id;
    }

    private static Reserva CrearReserva(int mesaId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/El_Salvador");
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
        return new Reserva
        {
            NombreCliente = "Cliente de integración",
            FechaReserva = DateOnly.FromDateTime(localNow.AddDays(5)),
            HoraReserva = new TimeOnly(18, 0),
            CantidadPersonas = 2,
            MesaId = mesaId
        };
    }

    private async Task InsertarReservaLegadaAsync(
        string databaseName,
        int mesaId,
        string fecha,
        string hora)
    {
        await using var context = _fixture.CreateContext(databaseName);
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO [dbo].[Reservas]
                ([NombreCliente], [Telefono], [FechaReserva], [HoraReserva],
                 [CantidadPersonas], [MesaId], [Estado], [Observaciones], [FechaCreacion])
            VALUES
                (N'Legacy data', NULL, {fecha}, {hora}, 2, {mesaId},
                 N'PENDIENTE', NULL, CONVERT(datetime2, '2035-01-01T00:00:00'));
            """);
    }

    private async Task HabilitarReservasPublicasAsync(string databaseName)
    {
        await using var context = _fixture.CreateContext(databaseName);
        var configuration = await context.ConfiguracionRestaurante
            .SingleAsync(item => item.Id == ConfiguracionRestaurante.IdUnico);
        configuration.ReservasPublicasHabilitadas = true;
        await context.SaveChangesAsync();
    }

    private static ReservaPublicaCreateDto CrearSolicitudPublica()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/El_Salvador");
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
        return new ReservaPublicaCreateDto
        {
            NombreCliente = "Cliente concurrente",
            FechaReserva = DateOnly.FromDateTime(localNow.AddDays(5)),
            HoraReserva = new TimeOnly(18, 0),
            CantidadPersonas = 2
        };
    }

    private static async Task<bool[]> EjecutarConcurrentemente(Func<int, Task> operation)
    {
        var start = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 2).Select(async index =>
        {
            await start.Task;
            try
            {
                await operation(index);
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }).ToArray();

        start.SetResult();
        return await Task.WhenAll(tasks);
    }
}

public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container = new MsSqlBuilder(
        "mcr.microsoft.com/mssql/server:2022-latest")
        .WithImage("mcr.microsoft.com/mssql/server:2022-latest")
        .WithPassword($"Aa1!{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24))}x#")
        .Build();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    public async Task<string> CreateDatabaseAsync()
    {
        var databaseName = $"Reservas_{Guid.NewGuid():N}";
        await using var context = CreateContext(databaseName);
        await context.Database.MigrateAsync();
        return databaseName;
    }

    public async Task<string> CreateDatabaseAtPreviousMigrationAsync()
    {
        var databaseName = $"Reservas_{Guid.NewGuid():N}";
        await using var context = CreateContext(databaseName);
        await context.Database.MigrateAsync(
            "20261118010000_ReservaDisponibilidadActiva");
        return databaseName;
    }

    public EasyMenuReservasDbContext CreateContext(string databaseName)
    {
        var connectionString = new SqlConnectionStringBuilder(_container.GetConnectionString())
        {
            InitialCatalog = databaseName,
            Encrypt = true,
            TrustServerCertificate = true
        }.ConnectionString;

        var options = new DbContextOptionsBuilder<EasyMenuReservasDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        return new EasyMenuReservasDbContext(options);
    }

    public IDbContextFactory<EasyMenuReservasDbContext> CreateContextFactory(
        string databaseName) =>
        new TestDbContextFactory(() => CreateContext(databaseName));

    private sealed class TestDbContextFactory(
        Func<EasyMenuReservasDbContext> createContext)
        : IDbContextFactory<EasyMenuReservasDbContext>
    {
        public EasyMenuReservasDbContext CreateDbContext() => createContext();

        public Task<EasyMenuReservasDbContext> CreateDbContextAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }
}
