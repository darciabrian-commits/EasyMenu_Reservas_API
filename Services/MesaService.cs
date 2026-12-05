using EasyMenu.Reservas.API.Data;
using EasyMenu.Reservas.API.Models;
using EasyMenu.Reservas.API.Utilities;
using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace EasyMenu.Reservas.API.Services
{
    public class MesaService
    {
        private readonly EasyMenuReservasDbContext _context;

        public MesaService(EasyMenuReservasDbContext context)
        {
            _context = context;
        }

        public async Task<List<Mesa>> ObtenerTodasAsync()
        {
            return await _context.Mesas
                .AsNoTracking()
                .OrderBy(m => m.Numero)
                .ToListAsync();
        }

        public async Task<Mesa?> ObtenerPorIdAsync(int id)
        {
            return await _context.Mesas
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == id);
        }

        public async Task<Mesa> CrearAsync(int numero, int capacidad)
        {
            if (numero <= 0)
                throw new ArgumentException("El número de mesa debe ser mayor que 0.");

            if (capacidad <= 0)
                throw new ArgumentException("La capacidad debe ser mayor que 0.");

            await using var transaction = await IniciarTransaccionSerializableAsync();

            try
            {
                bool existeNumero = await _context.Mesas
                    .AnyAsync(m => m.Numero == numero);

                if (existeNumero)
                    throw new InvalidOperationException(
                        $"Ya existe una mesa con el número {numero}.");

                var mesa = new Mesa
                {
                    Numero = numero,
                    Capacidad = capacidad,
                    Activa = true,
                    FechaCreacion = RelojElSalvador.Ahora
                };

                _context.Mesas.Add(mesa);
                await _context.SaveChangesAsync();
                if (transaction is not null)
                    await transaction.CommitAsync();

                return mesa;
            }
            catch (Exception ex) when (EsConflictoConcurrente(ex))
            {
                throw CrearErrorConflicto(ex);
            }
        }

        public async Task<Mesa?> ActualizarAsync(
            int id,
            int numero,
            int capacidad,
            bool activa)
        {
            await using var transaction = await IniciarTransaccionSerializableAsync();

            try
            {
                var mesa = await _context.Mesas.FindAsync(id);

                if (mesa == null)
                    return null;

                if (numero <= 0)
                    throw new ArgumentException("El número de mesa debe ser mayor que 0.");

                if (capacidad <= 0)
                    throw new ArgumentException("La capacidad debe ser mayor que 0.");

                bool numeroOcupado = await _context.Mesas
                    .AnyAsync(m => m.Numero == numero && m.Id != id);

                if (numeroOcupado)
                    throw new InvalidOperationException(
                        $"Ya existe otra mesa con el número {numero}.");

                var ahora = RelojElSalvador.Ahora;
                var reservasActivas = await _context.Reservas
                    .Where(r => r.MesaId == id && r.Estado != "CANCELADA")
                    .Select(r => new
                    {
                        r.FechaReserva,
                        r.HoraReserva,
                        r.DuracionMinutos,
                        r.CantidadPersonas
                    })
                    .ToListAsync();
                var reservasEnCursoOFuturas = reservasActivas
                    .Where(r => r.FechaReserva
                        .ToDateTime(r.HoraReserva)
                        .AddMinutes(r.DuracionMinutos) > ahora)
                    .ToList();

                if (!activa && reservasEnCursoOFuturas.Count > 0)
                {
                    throw new InvalidOperationException(
                        "No se puede desactivar una mesa con reservas futuras o en curso.");
                }

                if (reservasEnCursoOFuturas.Any(r => r.CantidadPersonas > capacidad))
                {
                    throw new InvalidOperationException(
                        "La capacidad no puede ser menor que la cantidad de personas de una reserva futura o en curso.");
                }

                mesa.Numero = numero;
                mesa.Capacidad = capacidad;
                mesa.Activa = activa;

                await _context.SaveChangesAsync();
                if (transaction is not null)
                    await transaction.CommitAsync();

                return mesa;
            }
            catch (Exception ex) when (EsConflictoConcurrente(ex))
            {
                throw CrearErrorConflicto(ex);
            }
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
            var mensaje = ObtenerSqlException(exception)?.Number switch
            {
                1205 => "La mesa entró en conflicto con otra operación concurrente. Intente nuevamente.",
                2601 or 2627 => "El número de mesa ya está ocupado.",
                _ => "La mesa ya está ocupada."
            };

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

    }
}

