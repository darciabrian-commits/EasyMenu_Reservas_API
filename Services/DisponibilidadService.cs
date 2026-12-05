using EasyMenu.Reservas.API.Data;
using EasyMenu.Reservas.API.Models;
using Microsoft.EntityFrameworkCore;

namespace EasyMenu.Reservas.API.Services;

public sealed class DisponibilidadService
{
    private readonly EasyMenuReservasDbContext _context;

    public DisponibilidadService(EasyMenuReservasDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<Mesa>> ObtenerMesasDisponiblesAsync(
        DateOnly fecha,
        TimeOnly hora,
        int cantidadPersonas,
        int duracionMinutos,
        CancellationToken cancellationToken = default)
    {
        var inicio = fecha.ToDateTime(hora);
        var fin = inicio.AddMinutes(duracionMinutos);
        var mesas = await _context.Mesas
            .Where(m => m.Activa && m.Capacidad >= cantidadPersonas)
            .OrderBy(m => m.Capacidad)
            .ThenBy(m => m.Numero)
            .ThenBy(m => m.Id)
            .ToListAsync(cancellationToken);

        if (mesas.Count == 0)
            return [];

        var mesasIds = mesas.Select(mesa => mesa.Id).ToArray();
        var reservas = await ObtenerReservasRelevantesAsync(
            mesasIds,
            fecha,
            fin,
            null,
            cancellationToken);
        var mesasOcupadas = ObtenerMesasConConflicto(reservas, inicio, fin);

        return mesas.Where(mesa => !mesasOcupadas.Contains(mesa.Id)).ToArray();
    }

    public async Task ValidarDisponibleAsync(
        int mesaId,
        DateOnly fecha,
        TimeOnly hora,
        int duracionMinutos,
        int? reservaIdExcluir,
        CancellationToken cancellationToken = default)
    {
        var inicio = fecha.ToDateTime(hora);
        var fin = inicio.AddMinutes(duracionMinutos);
        var reservas = await ObtenerReservasRelevantesAsync(
            [mesaId],
            fecha,
            fin,
            reservaIdExcluir,
            cancellationToken);
        if (ObtenerMesasConConflicto(reservas, inicio, fin).Contains(mesaId))
        {
            throw new InvalidOperationException(
                "La mesa ya tiene una reserva que se solapa con ese intervalo.");
        }
    }

    private async Task<List<ReservaIntervalo>> ObtenerReservasRelevantesAsync(
        int[] mesaIds,
        DateOnly fecha,
        DateTime fin,
        int? reservaIdExcluir,
        CancellationToken cancellationToken)
    {
        // All supported reservations are at most 24 hours; one prior date is enough
        // to detect overnight overlaps while keeping the serializable index range bounded.
        var fechaInicial = fecha == DateOnly.MinValue
            ? fecha
            : fecha.AddDays(-1);
        var fechaFinal = DateOnly.FromDateTime(fin);
        return await _context.Reservas
            .AsNoTracking()
            .Where(r =>
                mesaIds.Contains(r.MesaId) &&
                r.Estado != "CANCELADA" &&
                r.FechaReserva >= fechaInicial &&
                r.FechaReserva <= fechaFinal &&
                (!reservaIdExcluir.HasValue || r.Id != reservaIdExcluir.Value))
            .Select(r => new
            {
                r.MesaId,
                r.FechaReserva,
                r.HoraReserva,
                r.DuracionMinutos
            })
            .Select(r => new ReservaIntervalo(
                r.MesaId,
                r.FechaReserva,
                r.HoraReserva,
                r.DuracionMinutos))
            .ToListAsync(cancellationToken);
    }

    private static HashSet<int> ObtenerMesasConConflicto(
        IEnumerable<ReservaIntervalo> reservas,
        DateTime inicio,
        DateTime fin)
    {
        var mesasOcupadas = new HashSet<int>();
        foreach (var reserva in reservas)
        {
            var existenteInicio = reserva.FechaReserva.ToDateTime(reserva.HoraReserva);
            var existenteFin = existenteInicio.AddMinutes(reserva.DuracionMinutos);
            if (existenteInicio < fin && existenteFin > inicio)
                mesasOcupadas.Add(reserva.MesaId);
        }

        return mesasOcupadas;
    }

    private sealed record ReservaIntervalo(
        int MesaId,
        DateOnly FechaReserva,
        TimeOnly HoraReserva,
        int DuracionMinutos);
}
