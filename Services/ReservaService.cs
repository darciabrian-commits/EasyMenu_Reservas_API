using EasyMenu.Reservas.API.Data;
using EasyMenu.Reservas.API.Models;
using EasyMenu.Reservas.API.Utilities;
using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;

namespace EasyMenu.Reservas.API.Services
{
    public class ReservaService
    {
        private static readonly string[] EstadosPermitidos =
        {
            "PENDIENTE",
            "CONFIRMADA",
            "ATENDIDA",
            "CANCELADA"
        };

        private readonly EasyMenuReservasDbContext _context;
        private readonly DisponibilidadService _disponibilidad;
        private readonly ConfiguracionRestauranteService _configuracion;
        private readonly ILogger<ReservaService> _logger;

        public ReservaService(
            EasyMenuReservasDbContext context,
            DisponibilidadService? disponibilidad = null,
            ConfiguracionRestauranteService? configuracion = null,
            ILogger<ReservaService>? logger = null)
        {
            _context = context;
            _disponibilidad = disponibilidad ?? new DisponibilidadService(context);
            _configuracion = configuracion ?? new ConfiguracionRestauranteService(context);
            _logger = logger ?? NullLogger<ReservaService>.Instance;
        }

        public async Task<List<Reserva>> ObtenerTodasAsync()
        {
            return await _context.Reservas
                .AsNoTracking()
                .Include(r => r.Mesa)
                .OrderBy(r => r.FechaReserva)
                .ThenBy(r => r.HoraReserva)
                .ToListAsync();
        }

        public async Task<Reserva?> ObtenerPorIdAsync(int id)
        {
            return await _context.Reservas
                .AsNoTracking()
                .Include(r => r.Mesa)
                .FirstOrDefaultAsync(r => r.Id == id);
        }

        public async Task<List<Reserva>> ObtenerPorFechaAsync(DateOnly fecha)
        {
            return await _context.Reservas
                .AsNoTracking()
                .Include(r => r.Mesa)
                .Where(r => r.FechaReserva == fecha)
                .OrderBy(r => r.HoraReserva)
                .ToListAsync();
        }

        public async Task<Reserva> CrearAsync(Reserva nuevaReserva)
        {
            await using var transaction = await IniciarTransaccionSerializableAsync();

            try
            {
                var configuracion = await _configuracion.ObtenerEntidadAsync();
                nuevaReserva.DuracionMinutos = configuracion.DuracionReservaMinutos;
                await ValidarReservaAsync(nuevaReserva, null);

                nuevaReserva.Estado = "PENDIENTE";
                nuevaReserva.FechaCreacion = RelojElSalvador.Ahora;

                _context.Reservas.Add(nuevaReserva);
                await _context.SaveChangesAsync();
                if (transaction is not null)
                    await transaction.CommitAsync();

                return await ObtenerPorIdAsync(nuevaReserva.Id)
                    ?? nuevaReserva;
            }
            catch (Exception ex) when (EsConflictoConcurrente(ex))
            {
                await FinalizarTransaccionFallidaAsync(transaction, ex);
                throw CrearErrorConflicto(ex);
            }
        }

        public async Task<Reserva?> ActualizarAsync(
            int id,
            Reserva datosActualizados)
        {
            await using var transaction = await IniciarTransaccionSerializableAsync();

            try
            {
                var reserva = await _context.Reservas
                    .FirstOrDefaultAsync(r => r.Id == id);

                if (reserva == null)
                    return null;

                if (reserva.Estado == "ATENDIDA")
                {
                    throw new InvalidOperationException(
                        "Una reserva atendida es finalizada y no puede modificarse.");
                }

                datosActualizados.Id = id;
                datosActualizados.DuracionMinutos = reserva.DuracionMinutos;
                await ValidarReservaAsync(datosActualizados, id);

                reserva.NombreCliente = datosActualizados.NombreCliente;
                reserva.Telefono = datosActualizados.Telefono;
                reserva.FechaReserva = datosActualizados.FechaReserva;
                reserva.HoraReserva = datosActualizados.HoraReserva;
                reserva.CantidadPersonas = datosActualizados.CantidadPersonas;
                reserva.DuracionMinutos = datosActualizados.DuracionMinutos;
                reserva.MesaId = datosActualizados.MesaId;
                reserva.Observaciones = datosActualizados.Observaciones;

                await _context.SaveChangesAsync();
                if (transaction is not null)
                    await transaction.CommitAsync();

                return await ObtenerPorIdAsync(id);
            }
            catch (Exception ex) when (EsConflictoConcurrente(ex))
            {
                await FinalizarTransaccionFallidaAsync(transaction, ex);
                throw CrearErrorConflicto(ex);
            }
        }

        public async Task<Reserva?> CambiarEstadoAsync(
            int id,
            string nuevoEstado)
        {
            await using var transaction = await IniciarTransaccionSerializableAsync();

            try
            {
                var reserva = await _context.Reservas
                    .FirstOrDefaultAsync(r => r.Id == id);

                if (reserva == null)
                    return null;

                nuevoEstado = nuevoEstado.Trim().ToUpperInvariant();

                if (!EstadosPermitidos.Contains(nuevoEstado))
                {
                    throw new ArgumentException(
                        "Estado inválido. Use PENDIENTE, CONFIRMADA, ATENDIDA o CANCELADA.");
                }

                if (reserva.Estado == "ATENDIDA" &&
                    nuevoEstado != "ATENDIDA")
                {
                    throw new InvalidOperationException(
                        "Una reserva atendida es finalizada y no puede cambiar de estado.");
                }

                if (reserva.Estado == "CANCELADA" &&
                    nuevoEstado == "ATENDIDA")
                {
                    throw new InvalidOperationException(
                        "Una reserva cancelada no puede pasar a ATENDIDA.");
                }

                if (reserva.Estado == "CANCELADA" &&
                    nuevoEstado != "CANCELADA")
                {
                    await ValidarReservaAsync(reserva, id);
                }

                reserva.Estado = nuevoEstado;
                await _context.SaveChangesAsync();
                if (transaction is not null)
                    await transaction.CommitAsync();

                return await ObtenerPorIdAsync(id);
            }
            catch (Exception ex) when (EsConflictoConcurrente(ex))
            {
                await FinalizarTransaccionFallidaAsync(transaction, ex);
                throw CrearErrorConflicto(ex);
            }
        }

        private async Task ValidarReservaAsync(
            Reserva reserva,
            int? reservaIdExcluir)
        {
            if (string.IsNullOrWhiteSpace(reserva.NombreCliente))
                throw new ArgumentException(
                    "El nombre del cliente es obligatorio.");

            if (reserva.NombreCliente.Length > 120)
                throw new ArgumentException(
                    "El nombre del cliente no puede superar 120 caracteres.");

            if (reserva.Telefono?.Length > 30)
                throw new ArgumentException(
                    "El teléfono no puede superar 30 caracteres.");

            if (reserva.Observaciones?.Length > 300)
                throw new ArgumentException(
                    "Las observaciones no pueden superar 300 caracteres.");

            if (reserva.CantidadPersonas <= 0)
                throw new ArgumentException(
                    "La cantidad de personas debe ser mayor que 0.");

            if (reserva.DuracionMinutos is < 1 or > 1440)
                throw new ArgumentException(
                    "La duración de la reserva debe estar entre 1 y 1440 minutos.");

            var fechaHora = reserva.FechaReserva
                .ToDateTime(reserva.HoraReserva);

            if (fechaHora <= RelojElSalvador.Ahora)
                throw new ArgumentException(
                    "La fecha y hora de la reserva deben ser futuras.");

            var mesa = await _context.Mesas
                .FirstOrDefaultAsync(m => m.Id == reserva.MesaId);

            if (mesa == null)
                throw new InvalidOperationException(
                    "La mesa seleccionada no existe.");

            if (!mesa.Activa)
                throw new InvalidOperationException(
                    "La mesa seleccionada está inactiva.");

            if (reserva.CantidadPersonas > mesa.Capacidad)
            {
                throw new InvalidOperationException(
                    $"La mesa solo tiene capacidad para {mesa.Capacidad} personas.");
            }

            await _configuracion.ValidarHorarioAsync(
                reserva.FechaReserva,
                reserva.HoraReserva,
                reserva.DuracionMinutos);

            await _disponibilidad.ValidarDisponibleAsync(
                reserva.MesaId,
                reserva.FechaReserva,
                reserva.HoraReserva,
                reserva.DuracionMinutos,
                reservaIdExcluir);
        }

        private async Task<IDbContextTransaction?> IniciarTransaccionSerializableAsync()
        {
            return _context.Database.IsRelational()
                ? await _context.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable)
                : null;
        }

        private static bool EsConflictoConcurrente(Exception exception)
        {
            return ObtenerSqlException(exception)?.Number is 1205 or 2601 or 2627;
        }

        private static InvalidOperationException CrearErrorConflicto(Exception exception)
        {
            var mensaje = ObtenerSqlException(exception)?.Number == 1205
                ? "La reserva entró en conflicto con otra operación concurrente. Intente nuevamente."
                : "La mesa ya tiene una reserva en esa fecha y hora.";

            return new InvalidOperationException(mensaje);
        }

        private static SqlException? ObtenerSqlException(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is SqlException sqlException)
                    return sqlException;
            }

            return null;
        }

        private async Task FinalizarTransaccionFallidaAsync(
            IDbContextTransaction? transaction,
            Exception originalException)
        {
            if (transaction is null)
                return;

            try
            {
                await transaction.RollbackAsync();
            }
            catch (Exception rollbackException)
            {
                _logger.LogWarning(
                    rollbackException,
                    "Falló el rollback posterior al error SQL {SqlNumber}; se preservará el error original.",
                    ObtenerSqlException(originalException)?.Number);
            }
        }
    }
}