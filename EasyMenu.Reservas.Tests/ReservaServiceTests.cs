using EasyMenu.Reservas.API.Data;
using EasyMenu.Reservas.API.DTOs.Configuracion;
using EasyMenu.Reservas.API.Models;
using EasyMenu.Reservas.API.Services;
using Microsoft.EntityFrameworkCore;

namespace EasyMenu.Reservas.Tests
{
    public class ReservaServiceTests
    {
        private static EasyMenuReservasDbContext CrearContexto(
            bool horarioNocturno = false)
        {
            var options = new DbContextOptionsBuilder<EasyMenuReservasDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;

            var context = new EasyMenuReservasDbContext(options);
            var configuration = ConfiguracionRestaurante.CrearInicial();
            if (horarioNocturno)
            {
                configuration.HorariosSemanalesJson =
                    System.Text.Json.JsonSerializer.Serialize(
                        Enum.GetNames<DayOfWeek>().ToDictionary(
                            day => day,
                            _ => new List<HorarioAtencionDto>
                            {
                                new("22:00", "02:00")
                            }));
            }
            else
            {
                configuration.HorariosSemanalesJson =
                    System.Text.Json.JsonSerializer.Serialize(
                        Enum.GetNames<DayOfWeek>().ToDictionary(
                            day => day,
                            _ => new List<HorarioAtencionDto>
                            {
                                new("00:00", "23:59")
                            }));
            }

            context.ConfiguracionRestaurante.Add(configuration);
            context.SaveChanges();
            return context;
        }

        private static async Task<Mesa> CrearMesaAsync(
            EasyMenuReservasDbContext context,
            bool activa = true,
            int capacidad = 4)
        {
            var mesa = new Mesa
            {
                Numero = 1,
                Capacidad = capacidad,
                Activa = activa,
                FechaCreacion = DateTime.Now
            };

            context.Mesas.Add(mesa);
            await context.SaveChangesAsync();
            return mesa;
        }

        private static Reserva CrearReservaValida(int mesaId)
        {
            return new Reserva
            {
                NombreCliente = "Cliente Prueba",
                Telefono = "7000-0000",
                FechaReserva = DateOnly.FromDateTime(
                    DateTime.Now.AddDays(2)),
                HoraReserva = new TimeOnly(18, 0),
                CantidadPersonas = 2,
                MesaId = mesaId,
                Observaciones = "Prueba"
            };
        }

        [Fact]
        public async Task CrearReservaValida_DebeQuedarPendiente()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context);
            var service = new ReservaService(context);

            var reserva = await service.CrearAsync(
                CrearReservaValida(mesa.Id));

            Assert.Equal("PENDIENTE", reserva.Estado);
            Assert.Equal(1, await context.Reservas.CountAsync());
        }

        [Fact]
        public async Task MesaInactiva_DebeRechazarReserva()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context, activa: false);
            var service = new ReservaService(context);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.CrearAsync(
                    CrearReservaValida(mesa.Id)));
        }

        [Fact]
        public async Task PersonasMayorCapacidad_DebeRechazarReserva()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context, capacidad: 2);
            var service = new ReservaService(context);

            var reserva = CrearReservaValida(mesa.Id);
            reserva.CantidadPersonas = 3;

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.CrearAsync(reserva));
        }

        [Fact]
        public async Task MismaMesaFechaHora_DebeRechazarSegundaReserva()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context);
            var service = new ReservaService(context);

            await service.CrearAsync(CrearReservaValida(mesa.Id));

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.CrearAsync(
                    CrearReservaValida(mesa.Id)));
        }

        [Fact]
        public async Task IntervalosSolapados_DebenRechazarsePeroLosConsecutivosPermitirse()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context);
            var service = new ReservaService(context);
            var primera = CrearReservaValida(mesa.Id);
            primera.HoraReserva = new TimeOnly(18, 0);
            await service.CrearAsync(primera);

            var parcial = CrearReservaValida(mesa.Id);
            parcial.HoraReserva = new TimeOnly(19, 0);
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.CrearAsync(parcial));

            var consecutiva = CrearReservaValida(mesa.Id);
            consecutiva.HoraReserva = new TimeOnly(19, 30);
            var creada = await service.CrearAsync(consecutiva);

            Assert.Equal(90, creada.DuracionMinutos);
            Assert.Equal(2, await context.Reservas.CountAsync());
        }

        [Fact]
        public async Task IntervaloQueCruzaMedianoche_DebeDetectarSolapamientoYPermitirFinExacto()
        {
            using var context = CrearContexto(horarioNocturno: true);
            var mesa = await CrearMesaAsync(context);
            var service = new ReservaService(context);
            var fecha = DateOnly.FromDateTime(DateTime.Now.AddDays(3));
            var primera = CrearReservaValida(mesa.Id);
            primera.FechaReserva = fecha;
            primera.HoraReserva = new TimeOnly(23, 0);
            await service.CrearAsync(primera);

            var solapada = CrearReservaValida(mesa.Id);
            solapada.FechaReserva = fecha.AddDays(1);
            solapada.HoraReserva = new TimeOnly(0, 15);
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.CrearAsync(solapada));

            var consecutiva = CrearReservaValida(mesa.Id);
            consecutiva.FechaReserva = fecha.AddDays(1);
            consecutiva.HoraReserva = new TimeOnly(0, 30);
            await service.CrearAsync(consecutiva);
        }

        [Fact]
        public async Task ReservaCancelada_LiberaElIntervaloCompleto()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context);
            var service = new ReservaService(context);
            var primera = CrearReservaValida(mesa.Id);
            primera.HoraReserva = new TimeOnly(18, 0);
            var creada = await service.CrearAsync(primera);
            await service.CambiarEstadoAsync(creada.Id, "CANCELADA");

            var nueva = CrearReservaValida(mesa.Id);
            nueva.HoraReserva = new TimeOnly(19, 0);

            var reutilizada = await service.CrearAsync(nueva);

            Assert.Equal("PENDIENTE", reutilizada.Estado);
        }

        [Fact]
        public async Task EditarReserva_DebeExcluirseYRechazarConflictoConOtraReserva()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context);
            var service = new ReservaService(context);
            var primera = CrearReservaValida(mesa.Id);
            primera.HoraReserva = new TimeOnly(18, 0);
            var creada = await service.CrearAsync(primera);
            var otra = CrearReservaValida(mesa.Id);
            otra.HoraReserva = new TimeOnly(20, 0);
            await service.CrearAsync(otra);

            var mismaHora = CrearReservaValida(mesa.Id);
            mismaHora.HoraReserva = new TimeOnly(18, 0);
            var sinCambios = await service.ActualizarAsync(creada.Id, mismaHora);
            Assert.NotNull(sinCambios);

            var conflicto = CrearReservaValida(mesa.Id);
            conflicto.HoraReserva = new TimeOnly(19, 0);
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.ActualizarAsync(creada.Id, conflicto));
        }

        [Fact]
        public async Task CanceladaNoPuedePasarAAtendida()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context);
            var service = new ReservaService(context);

            var reserva = await service.CrearAsync(
                CrearReservaValida(mesa.Id));

            await service.CambiarEstadoAsync(
                reserva.Id,
                "CANCELADA");

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.CambiarEstadoAsync(
                    reserva.Id,
                    "ATENDIDA"));
        }

        [Fact]
        public async Task ObtenerTodas_DebeRetornarReservasOrdenadas()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context);
            var service = new ReservaService(context);

            var primera = CrearReservaValida(mesa.Id);
            primera.FechaReserva = DateOnly.FromDateTime(DateTime.Now.AddDays(3));
            primera.HoraReserva = new TimeOnly(19, 0);

            var segunda = CrearReservaValida(mesa.Id);
            segunda.FechaReserva = DateOnly.FromDateTime(DateTime.Now.AddDays(2));
            segunda.HoraReserva = new TimeOnly(18, 0);

            await service.CrearAsync(primera);
            await service.CrearAsync(segunda);

            var reservas = await service.ObtenerTodasAsync();

            Assert.Equal(2, reservas.Count);
            Assert.Equal(segunda.FechaReserva, reservas[0].FechaReserva);
            Assert.Equal(primera.FechaReserva, reservas[1].FechaReserva);
        }

        [Fact]
        public async Task ObtenerPorIdExistente_DebeRetornarReserva()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context);
            var service = new ReservaService(context);

            var creada = await service.CrearAsync(CrearReservaValida(mesa.Id));

            var reserva = await service.ObtenerPorIdAsync(creada.Id);

            Assert.NotNull(reserva);
            Assert.Equal(creada.Id, reserva.Id);
            Assert.Equal("Cliente Prueba", reserva.NombreCliente);
        }

        [Fact]
        public async Task ObtenerPorFecha_DebeRetornarSoloLaFechaSolicitada()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context);
            var service = new ReservaService(context);

            var fechaBuscada = DateOnly.FromDateTime(DateTime.Now.AddDays(2));

            var reserva1 = CrearReservaValida(mesa.Id);
            reserva1.FechaReserva = fechaBuscada;
            reserva1.HoraReserva = new TimeOnly(18, 0);

            var reserva2 = CrearReservaValida(mesa.Id);
            reserva2.FechaReserva = DateOnly.FromDateTime(DateTime.Now.AddDays(3));
            reserva2.HoraReserva = new TimeOnly(19, 0);

            await service.CrearAsync(reserva1);
            await service.CrearAsync(reserva2);

            var resultado = await service.ObtenerPorFechaAsync(fechaBuscada);

            Assert.Single(resultado);
            Assert.Equal(fechaBuscada, resultado[0].FechaReserva);
        }

        [Fact]
        public async Task ActualizarReservaValida_DebeModificarDatos()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context);
            var service = new ReservaService(context);

            var creada = await service.CrearAsync(CrearReservaValida(mesa.Id));

            var cambios = CrearReservaValida(mesa.Id);
            cambios.NombreCliente = "Cliente Actualizado";
            cambios.Telefono = "7111-1111";
            cambios.FechaReserva = DateOnly.FromDateTime(DateTime.Now.AddDays(4));
            cambios.HoraReserva = new TimeOnly(19, 30);
            cambios.CantidadPersonas = 3;
            cambios.Observaciones = "Actualizada";

            var actualizada = await service.ActualizarAsync(creada.Id, cambios);

            Assert.NotNull(actualizada);
            Assert.Equal("Cliente Actualizado", actualizada.NombreCliente);
            Assert.Equal("7111-1111", actualizada.Telefono);
            Assert.Equal(3, actualizada.CantidadPersonas);
            Assert.Equal("Actualizada", actualizada.Observaciones);
        }
        
        [Fact]
public async Task NombreClienteVacio_DebeRechazarReserva()
{
    using var context = CrearContexto();
    var mesa = await CrearMesaAsync(context);
    var service = new ReservaService(context);

    var reserva = CrearReservaValida(mesa.Id);
    reserva.NombreCliente = "";

    await Assert.ThrowsAsync<ArgumentException>(
        () => service.CrearAsync(reserva));
}

[Fact]
public async Task CantidadPersonasCero_DebeRechazarReserva()
{
    using var context = CrearContexto();
    var mesa = await CrearMesaAsync(context);
    var service = new ReservaService(context);

    var reserva = CrearReservaValida(mesa.Id);
    reserva.CantidadPersonas = 0;

    await Assert.ThrowsAsync<ArgumentException>(
        () => service.CrearAsync(reserva));
}

[Fact]
public async Task FechaPasada_DebeRechazarReserva()
{
    using var context = CrearContexto();
    var mesa = await CrearMesaAsync(context);
    var service = new ReservaService(context);

    var reserva = CrearReservaValida(mesa.Id);
    reserva.FechaReserva = DateOnly.FromDateTime(DateTime.Now.AddDays(-1));

    await Assert.ThrowsAsync<ArgumentException>(
        () => service.CrearAsync(reserva));
}

[Fact]
public async Task HoraFuturaEnElSalvador_DebeAceptarReservaAunqueElServidorUseOtraZona()
{
    using var context = CrearContexto();
    var mesa = await CrearMesaAsync(context);
    var service = new ReservaService(context);
    var zonaHoraria = TimeZoneInfo.FindSystemTimeZoneById("America/El_Salvador");
    var horaLocalFutura = TimeZoneInfo
        .ConvertTimeFromUtc(DateTime.UtcNow.AddHours(2), zonaHoraria);
    var reserva = CrearReservaValida(mesa.Id);
    reserva.FechaReserva = DateOnly.FromDateTime(horaLocalFutura);
    reserva.HoraReserva = TimeOnly.FromDateTime(horaLocalFutura);

    var creada = await service.CrearAsync(reserva);

    Assert.Equal(reserva.FechaReserva, creada.FechaReserva);
    Assert.Equal(reserva.HoraReserva, creada.HoraReserva);
}

[Fact]
public async Task MesaInexistente_DebeRechazarReserva()
{
    using var context = CrearContexto();
    var service = new ReservaService(context);

    var reserva = CrearReservaValida(999);

    await Assert.ThrowsAsync<InvalidOperationException>(
        () => service.CrearAsync(reserva));
}

[Fact]
public async Task CambiarEstadoValido_DebeActualizarEstado()
{
    using var context = CrearContexto();
    var mesa = await CrearMesaAsync(context);
    var service = new ReservaService(context);

    var creada = await service.CrearAsync(CrearReservaValida(mesa.Id));
    var actualizada = await service.CambiarEstadoAsync(creada.Id, "confirmada");

    Assert.NotNull(actualizada);
    Assert.Equal("CONFIRMADA", actualizada.Estado);
}

[Fact]
public async Task ReservaCancelada_NoBloqueaElHorarioPeroNoPuedeReactivarseConConflicto()
{
    using var context = CrearContexto();
    var mesa = await CrearMesaAsync(context);
    var service = new ReservaService(context);

    var cancelada = await service.CrearAsync(CrearReservaValida(mesa.Id));
    await service.CambiarEstadoAsync(cancelada.Id, "CANCELADA");
    var activa = CrearReservaValida(mesa.Id);
    activa.HoraReserva = new TimeOnly(19, 0);
    await service.CrearAsync(activa);

    await Assert.ThrowsAsync<InvalidOperationException>(
        () => service.CambiarEstadoAsync(cancelada.Id, "PENDIENTE"));

    var persistida = await service.ObtenerPorIdAsync(cancelada.Id);
    Assert.Equal("CANCELADA", persistida!.Estado);
    Assert.Equal("PENDIENTE", activa.Estado);
}

[Fact]
public async Task DatosDeContactoQueSuperanLimites_DebenRechazarse()
{
    using var context = CrearContexto();
    var mesa = await CrearMesaAsync(context);
    var service = new ReservaService(context);
    var reserva = CrearReservaValida(mesa.Id);
    reserva.Telefono = new string('1', 31);

    await Assert.ThrowsAsync<ArgumentException>(
        () => service.CrearAsync(reserva));
}

[Fact]
public async Task EstadoNoPermitido_DebeRechazarse()
{
    using var context = CrearContexto();
    var mesa = await CrearMesaAsync(context);
    var service = new ReservaService(context);
    var reserva = await service.CrearAsync(CrearReservaValida(mesa.Id));

    await Assert.ThrowsAsync<ArgumentException>(
        () => service.CambiarEstadoAsync(reserva.Id, "DESCONOCIDO"));
}

[Fact]
public async Task ReservaAtendida_NoPuedeEditarDatosNiReabrirse()
{
    using var context = CrearContexto();
    var mesa = await CrearMesaAsync(context);
    var service = new ReservaService(context);
    var atendida = await service.CrearAsync(CrearReservaValida(mesa.Id));
    await service.CambiarEstadoAsync(atendida.Id, "ATENDIDA");

    var cambios = CrearReservaValida(mesa.Id);
    cambios.NombreCliente = "Cambio no permitido";

    await Assert.ThrowsAsync<InvalidOperationException>(
        () => service.ActualizarAsync(atendida.Id, cambios));
    await Assert.ThrowsAsync<InvalidOperationException>(
        () => service.CambiarEstadoAsync(atendida.Id, "PENDIENTE"));

    var persistida = await service.ObtenerPorIdAsync(atendida.Id);
    Assert.Equal("ATENDIDA", persistida!.Estado);
    Assert.Equal("Cliente Prueba", persistida.NombreCliente);
}

[Fact]
public async Task ReservaCanceladaPuedeReactivarseConValidacionDeDisponibilidad()
{
    using var context = CrearContexto();
    var mesa = await CrearMesaAsync(context);
    var service = new ReservaService(context);
    var cancelada = await service.CrearAsync(CrearReservaValida(mesa.Id));
    await service.CambiarEstadoAsync(cancelada.Id, "CANCELADA");
    await service.CrearAsync(CrearReservaValida(mesa.Id));

    await Assert.ThrowsAsync<InvalidOperationException>(
        () => service.CambiarEstadoAsync(cancelada.Id, "CONFIRMADA"));

    Assert.Equal(
        "CANCELADA",
        (await service.ObtenerPorIdAsync(cancelada.Id))!.Estado);
}
    }
}
