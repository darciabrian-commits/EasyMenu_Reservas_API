using EasyMenu.Reservas.API.Data;
using EasyMenu.Reservas.API.Models;
using EasyMenu.Reservas.API.Services;
using Microsoft.EntityFrameworkCore;

namespace EasyMenu.Reservas.Tests
{
    public class MesaServiceTests
    {
        private static EasyMenuReservasDbContext CrearContexto()
        {
            var options = new DbContextOptionsBuilder<EasyMenuReservasDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;

            return new EasyMenuReservasDbContext(options);
        }

        [Fact]
        public async Task CrearMesaValida_DebeGuardarMesa()
        {
            using var context = CrearContexto();
            var service = new MesaService(context);

            var mesa = await service.CrearAsync(1, 4);

            Assert.Equal(1, mesa.Numero);
            Assert.Equal(4, mesa.Capacidad);
            Assert.True(mesa.Activa);
            Assert.Equal(1, await context.Mesas.CountAsync());
        }

        [Fact]
        public async Task CrearMesa_FechaCreacionUsaHoraDeElSalvador()
        {
            using var context = CrearContexto();
            var service = new MesaService(context);
            var zonaHoraria = TimeZoneInfo.FindSystemTimeZoneById("America/El_Salvador");

            var antes = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zonaHoraria);
            var mesa = await service.CrearAsync(1, 4);
            var despues = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zonaHoraria);

            Assert.InRange(mesa.FechaCreacion, antes, despues);
        }

        [Fact]
        public async Task CrearMesaCapacidadCero_DebeLanzarError()
        {
            using var context = CrearContexto();
            var service = new MesaService(context);

            await Assert.ThrowsAsync<ArgumentException>(
                () => service.CrearAsync(1, 0));
        }

        [Fact]
        public async Task CrearNumeroDuplicado_DebeLanzarError()
        {
            using var context = CrearContexto();
            var service = new MesaService(context);

            await service.CrearAsync(1, 4);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.CrearAsync(1, 6));
        }

        [Fact]
        public async Task ObtenerTodas_DebeRetornarMesasOrdenadasPorNumero()
        {
            using var context = CrearContexto();
            var service = new MesaService(context);

            await service.CrearAsync(3, 4);
            await service.CrearAsync(1, 2);
            await service.CrearAsync(2, 6);

            var mesas = await service.ObtenerTodasAsync();

            Assert.Equal(3, mesas.Count);
            Assert.Equal(1, mesas[0].Numero);
            Assert.Equal(2, mesas[1].Numero);
            Assert.Equal(3, mesas[2].Numero);
        }

        [Fact]
        public async Task ObtenerPorIdExistente_DebeRetornarMesa()
        {
            using var context = CrearContexto();
            var service = new MesaService(context);

            var creada = await service.CrearAsync(5, 4);

            var mesa = await service.ObtenerPorIdAsync(creada.Id);

            Assert.NotNull(mesa);
            Assert.Equal(5, mesa.Numero);
            Assert.Equal(4, mesa.Capacidad);
        }

        [Fact]
        public async Task ObtenerPorIdInexistente_DebeRetornarNull()
        {
            using var context = CrearContexto();
            var service = new MesaService(context);

            var mesa = await service.ObtenerPorIdAsync(999);

            Assert.Null(mesa);
        }

        [Fact]
        public async Task ActualizarMesaValida_DebeModificarDatos()
        {
            using var context = CrearContexto();
            var service = new MesaService(context);

            var creada = await service.CrearAsync(1, 4);

            var actualizada = await service.ActualizarAsync(
                creada.Id,
                2,
                6,
                false);

            Assert.NotNull(actualizada);
            Assert.Equal(2, actualizada.Numero);
            Assert.Equal(6, actualizada.Capacidad);
            Assert.False(actualizada.Activa);

        }

        [Fact]
        public async Task CrearNumeroCero_DebeLanzarError()
        {
            using var context = CrearContexto();
            var service = new MesaService(context);

            await Assert.ThrowsAsync<ArgumentException>(
                () => service.CrearAsync(0, 4));
        }

        [Fact]
        public async Task ActualizarMesaInexistente_DebeRetornarNull()
        {
            using var context = CrearContexto();
            var service = new MesaService(context);

            var resultado = await service.ActualizarAsync(999, 1, 4, true);

            Assert.Null(resultado);
        }

        [Fact]
        public async Task ActualizarCapacidadCero_DebeLanzarError()
        {
            using var context = CrearContexto();
            var service = new MesaService(context);

            var mesa = await service.CrearAsync(1, 4);

            await Assert.ThrowsAsync<ArgumentException>(
                () => service.ActualizarAsync(mesa.Id, 1, 0, true));
        }

        [Fact]
        public async Task ActualizarConNumeroDeOtraMesa_DebeLanzarError()
        {
            using var context = CrearContexto();
            var service = new MesaService(context);

            var mesa1 = await service.CrearAsync(1, 4);
            await service.CrearAsync(2, 6);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.ActualizarAsync(mesa1.Id, 2, 4, true));
        }

        [Fact]
        public async Task DesactivarMesaConReservaFuturaActiva_DebeRechazarse()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context, 4);
            AgregarReservaFutura(context, mesa.Id, "CONFIRMADA", 2);
            await context.SaveChangesAsync();

            var service = new MesaService(context);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.ActualizarAsync(mesa.Id, mesa.Numero, mesa.Capacidad, false));

            Assert.Contains("desactivar", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.True((await context.Mesas.FindAsync(mesa.Id))!.Activa);
        }

        [Fact]
        public async Task ReducirCapacidadPorDebajoDeReservaFuturaActiva_DebeRechazarse()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context, 6);
            AgregarReservaFutura(context, mesa.Id, "PENDIENTE", 5);
            await context.SaveChangesAsync();

            var service = new MesaService(context);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.ActualizarAsync(mesa.Id, mesa.Numero, 4, true));

            Assert.Contains("capacidad", error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(6, (await context.Mesas.FindAsync(mesa.Id))!.Capacidad);
        }

        [Fact]
        public async Task ReservasCanceladasOPasadas_NoImpidenDesactivarNiReducirCapacidad()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context, 6);
            AgregarReservaFutura(context, mesa.Id, "CANCELADA", 6);
            var pasada = AgregarReservaFutura(context, mesa.Id, "CONFIRMADA", 6);
            var zonaHoraria = TimeZoneInfo.FindSystemTimeZoneById("America/El_Salvador");
            pasada.FechaReserva = DateOnly.FromDateTime(
                TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zonaHoraria).AddDays(-1));
            await context.SaveChangesAsync();

            var service = new MesaService(context);

            var actualizada = await service.ActualizarAsync(mesa.Id, 1, 2, false);

            Assert.NotNull(actualizada);
            Assert.False(actualizada.Activa);
            Assert.Equal(2, actualizada.Capacidad);
            Assert.Equal(2, await context.Reservas.CountAsync());
        }

        [Fact]
        public async Task MesaConReservaEnCurso_NoPuedeDesactivarseNiReducirCapacidad()
        {
            using var context = CrearContexto();
            var mesa = await CrearMesaAsync(context, 4);
            var zonaHoraria = TimeZoneInfo.FindSystemTimeZoneById("America/El_Salvador");
            var ahora = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zonaHoraria);
            context.Reservas.Add(new Reserva
            {
                NombreCliente = "Cliente en curso",
                MesaId = mesa.Id,
                FechaReserva = DateOnly.FromDateTime(ahora),
                HoraReserva = TimeOnly.FromDateTime(ahora.AddMinutes(-30)),
                DuracionMinutos = 90,
                CantidadPersonas = 3,
                Estado = "CONFIRMADA"
            });
            await context.SaveChangesAsync();
            var service = new MesaService(context);

            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.ActualizarAsync(mesa.Id, mesa.Numero, 4, false));
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.ActualizarAsync(mesa.Id, mesa.Numero, 2, true));

            var unchanged = await context.Mesas.FindAsync(mesa.Id);
            Assert.True(unchanged!.Activa);
            Assert.Equal(4, unchanged.Capacidad);
        }

        private static async Task<Mesa> CrearMesaAsync(
            EasyMenuReservasDbContext context,
            int capacidad)
        {
            var mesa = new Mesa
            {
                Numero = 1,
                Capacidad = capacidad,
                Activa = true
            };
            context.Mesas.Add(mesa);
            await context.SaveChangesAsync();
            return mesa;
        }

        private static Reserva AgregarReservaFutura(
            EasyMenuReservasDbContext context,
            int mesaId,
            string estado,
            int cantidadPersonas)
        {
            var zonaHoraria = TimeZoneInfo.FindSystemTimeZoneById("America/El_Salvador");
            var ahora = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zonaHoraria);
            var reserva = new Reserva
            {
                NombreCliente = "Cliente de prueba",
                MesaId = mesaId,
                FechaReserva = DateOnly.FromDateTime(ahora.AddDays(2)),
                HoraReserva = new TimeOnly(18, 0),
                CantidadPersonas = cantidadPersonas,
                Estado = estado
            };
            context.Reservas.Add(reserva);
            return reserva;
        }
    }
}
        


