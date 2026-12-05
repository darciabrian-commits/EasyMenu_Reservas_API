using System.Data;
using System.Text;
using EasyMenu.Reservas.API.Configuration;
using EasyMenu.Reservas.API.Data;
using EasyMenu.Reservas.API.DTOs.Reservas;
using EasyMenu.Reservas.API.Models;
using EasyMenu.Reservas.API.Security;
using EasyMenu.Reservas.API.Utilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace EasyMenu.Reservas.API.Services;

public sealed class ReservaPublicaService
{
    private readonly EasyMenuReservasDbContext _context;
    private readonly DisponibilidadService _disponibilidad;
    private readonly ConfiguracionRestauranteService _configuracion;
    private readonly ReservationSecurityOptions _securityOptions;
    private readonly IHostEnvironment? _environment;
    private readonly IDbContextFactory<EasyMenuReservasDbContext>? _contextFactory;
    private readonly ILogger<ReservaPublicaService> _logger;

    public ReservaPublicaService(
        EasyMenuReservasDbContext context,
        DisponibilidadService disponibilidad,
        ILogger<ReservaPublicaService> logger,
        ConfiguracionRestauranteService? configuracion = null,
        IOptions<ReservationSecurityOptions>? securityOptions = null,
        IHostEnvironment? environment = null,
        IDbContextFactory<EasyMenuReservasDbContext>? contextFactory = null)
    {
        _context = context;
        _disponibilidad = disponibilidad;
        _configuracion = configuracion ?? new ConfiguracionRestauranteService(context);
        _securityOptions = securityOptions?.Value ?? new ReservationSecurityOptions();
        _environment = environment;
        _contextFactory = contextFactory;
        _logger = logger;
    }

    public async Task<DisponibilidadPublicaResponseDto> ConsultarDisponibilidadAsync(
        DateOnly fecha,
        TimeOnly hora,
        int cantidadPersonas,
        CancellationToken cancellationToken = default)
    {
        ConfiguracionRestauranteService.ValidarFechaHora(fecha, hora);
        var configuration = await ObtenerConfiguracionPublicaAsync(cancellationToken);
        await _configuracion.ValidarHorarioAsync(
            fecha,
            hora,
            configuration.DuracionReservaMinutos,
            cancellationToken);
        var mesas = await _disponibilidad.ObtenerMesasDisponiblesAsync(
            fecha,
            hora,
            cantidadPersonas,
            configuration.DuracionReservaMinutos,
            cancellationToken);

        return new DisponibilidadPublicaResponseDto
        {
            Disponible = mesas.Count > 0,
            DuracionMinutos = configuration.DuracionReservaMinutos
        };
    }

    public async Task<(ReservaPublicaResponseDto Reserva, bool Repetida)> CrearAsync(
        ReservaPublicaCreateDto request,
        string claveHash,
        string solicitudHash,
        CancellationToken cancellationToken = default)
    {
        var (fechaReserva, horaReserva) = NormalizarSolicitud(request);

        await using var transaction = await IniciarTransaccionSerializableAsync(
            cancellationToken);

        try
        {
            var existente = await ObtenerIdempotenciaAsync(
                _context,
                claveHash,
                cancellationToken);
            if (existente is not null)
            {
                if (!string.Equals(
                        existente.SolicitudHash,
                        solicitudHash,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "La clave de idempotencia ya se utilizó con otros datos.");
                }

                if (transaction is not null)
                    await transaction.CommitAsync(cancellationToken);

                return (MapearRespuesta(existente.Reserva!), true);
            }

            var configuration = await ObtenerConfiguracionPublicaAsync(cancellationToken);
            await _configuracion.ValidarHorarioAsync(
                fechaReserva,
                horaReserva,
                configuration.DuracionReservaMinutos,
                cancellationToken);

            if (string.IsNullOrWhiteSpace(request.NombreCliente) ||
                request.NombreCliente.Length > 120 ||
                request.Telefono?.Length > 30 ||
                request.Observaciones?.Length > 300 ||
                request.CantidadPersonas <= 0)
            {
                throw new ArgumentException("Los datos de la reserva no son válidos.");
            }

            var mesas = await _disponibilidad.ObtenerMesasDisponiblesAsync(
                fechaReserva,
                horaReserva,
                request.CantidadPersonas,
                configuration.DuracionReservaMinutos,
                cancellationToken);
            var mesa = mesas.FirstOrDefault();
            if (mesa is null)
            {
                throw new InvalidOperationException(
                    "No hay mesas disponibles para ese horario y cantidad de personas.");
            }

            var reserva = new Reserva
            {
                NombreCliente = request.NombreCliente,
                Telefono = request.Telefono,
                FechaReserva = fechaReserva,
                HoraReserva = horaReserva,
                CantidadPersonas = request.CantidadPersonas,
                DuracionMinutos = configuration.DuracionReservaMinutos,
                MesaId = mesa.Id,
                CodigoConsultaHash = claveHash,
                Estado = "PENDIENTE",
                Observaciones = request.Observaciones,
                FechaCreacion = RelojElSalvador.Ahora
            };

            _context.Reservas.Add(reserva);
            await _context.SaveChangesAsync(cancellationToken);

            _context.IdempotenciasReserva.Add(new IdempotenciaReserva
            {
                ClaveHash = claveHash,
                SolicitudHash = solicitudHash,
                ReservaId = reserva.Id,
                FechaCreacion = RelojElSalvador.Ahora
            });
            await _context.SaveChangesAsync(cancellationToken);

            if (transaction is not null)
                await transaction.CommitAsync(cancellationToken);

            return (MapearRespuesta(reserva), false);
        }
        catch (Exception ex) when (EsClaveDuplicada(ex) || EsDeadlock(ex))
        {
            await FinalizarTransaccionFallidaAsync(transaction, ex, cancellationToken);
            _context.ChangeTracker.Clear();
            var resultadoGuardado = await ObtenerIdempotenciaEnContextoNuevoAsync(
                claveHash,
                cancellationToken);
            if (resultadoGuardado is not null &&
                string.Equals(
                    resultadoGuardado.SolicitudHash,
                    solicitudHash,
                    StringComparison.Ordinal))
            {
                return (MapearRespuesta(resultadoGuardado.Reserva!), true);
            }

            if (resultadoGuardado is not null)
            {
                throw new InvalidOperationException(
                    "La clave de idempotencia ya se utilizó con otros datos.",
                    ex);
            }

            throw new InvalidOperationException(
                EsDeadlock(ex)
                    ? "La solicitud entró en conflicto con otra operación. Intente nuevamente."
                    : "La mesa ya no está disponible para ese horario.",
                ex);
        }
    }

    public async Task<ReservaPublicaResponseDto?> ConsultarAsync(
        string claveHash,
        CancellationToken cancellationToken = default)
    {
        var reserva = await _context.Reservas
            .AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.CodigoConsultaHash == claveHash,
                cancellationToken);

        return reserva is null ? null : MapearRespuesta(reserva);
    }

    public async Task<bool> CancelarAsync(
        string claveHash,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await IniciarTransaccionSerializableAsync(
            cancellationToken);

        try
        {
            var reserva = await _context.Reservas
                .FirstOrDefaultAsync(
                    r => r.CodigoConsultaHash == claveHash,
                    cancellationToken);
            if (reserva is null)
                return false;

            if (reserva.Estado == "CANCELADA")
            {
                if (transaction is not null)
                    await transaction.CommitAsync(cancellationToken);
                return true;
            }

            if (reserva.Estado == "ATENDIDA")
            {
                throw new InvalidOperationException(
                    "Una reserva atendida no se puede cancelar.");
            }

            if (reserva.Estado is not ("PENDIENTE" or "CONFIRMADA"))
            {
                throw new InvalidOperationException(
                    "La reserva no se puede cancelar en su estado actual.");
            }

            var inicio = reserva.FechaReserva.ToDateTime(reserva.HoraReserva);
            if (inicio <= RelojElSalvador.Ahora)
            {
                throw new InvalidOperationException(
                    "La reserva solo se puede cancelar antes de su inicio.");
            }

            reserva.Estado = "CANCELADA";
            await _context.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
                await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (Exception ex) when (EsDeadlock(ex))
        {
            await FinalizarTransaccionFallidaAsync(transaction, ex, cancellationToken);
            throw new InvalidOperationException(
                "La solicitud entró en conflicto con otra operación. Intente nuevamente.",
                ex);
        }
    }

    private static async Task<IdempotenciaReserva?> ObtenerIdempotenciaAsync(
        EasyMenuReservasDbContext context,
        string claveHash,
        CancellationToken cancellationToken)
    {
        return await context.IdempotenciasReserva
            .AsNoTracking()
            .Include(i => i.Reserva)
            .FirstOrDefaultAsync(
                i => i.ClaveHash == claveHash,
                cancellationToken);
    }

    private async Task<IdempotenciaReserva?> ObtenerIdempotenciaEnContextoNuevoAsync(
        string claveHash,
        CancellationToken cancellationToken)
    {
        if (_contextFactory is null)
            return null;

        await using var context = await _contextFactory.CreateDbContextAsync(
            cancellationToken);
        return await ObtenerIdempotenciaAsync(context, claveHash, cancellationToken);
    }

    private async Task FinalizarTransaccionFallidaAsync(
        IDbContextTransaction? transaction,
        Exception originalException,
        CancellationToken cancellationToken)
    {
        if (transaction is null)
            return;

        try
        {
            await transaction.RollbackAsync(cancellationToken);
        }
        catch (Exception rollbackException)
        {
            _logger.LogWarning(
                rollbackException,
                "Falló el rollback posterior al error SQL {SqlNumber}; se preservará el error original.",
                ObtenerNumeroSql(originalException));
        }

        try
        {
            await transaction.DisposeAsync();
        }
        catch (Exception disposeException)
        {
            _logger.LogWarning(
                disposeException,
                "Falló la liberación de la transacción posterior al error SQL {SqlNumber}; se preservará el error original.",
                ObtenerNumeroSql(originalException));
        }
    }

    private async Task<IDbContextTransaction?> IniciarTransaccionSerializableAsync(
        CancellationToken cancellationToken)
    {
        return _context.Database.IsRelational()
            ? await _context.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken)
            : null;
    }

    private async Task<ConfiguracionRestaurante> ObtenerConfiguracionPublicaAsync(
        CancellationToken cancellationToken)
    {
        var configuration = await _configuracion.ObtenerEntidadAsync(cancellationToken);
        if (!configuration.ReservasPublicasHabilitadas ||
            (_environment?.IsProduction() == true &&
             !_securityOptions.AllowPublicReservationsInProduction))
        {
            _logger.LogWarning(
                "Las reservaciones públicas están deshabilitadas por configuración comercial o por el interruptor técnico de producción.");
            throw new PublicReservationsDisabledException();
        }
        return configuration;
    }

    private static (DateOnly Fecha, TimeOnly Hora) NormalizarSolicitud(
        ReservaPublicaCreateDto request)
    {
        if (!request.FechaReserva.HasValue || !request.HoraReserva.HasValue)
            throw new ArgumentException("La fecha y hora de la reservación son obligatorias.");

        var fecha = request.FechaReserva.Value;
        var hora = request.HoraReserva.Value;
        ConfiguracionRestauranteService.ValidarFechaHora(fecha, hora);
        request.NombreCliente = request.NombreCliente.Trim()
            .Normalize(NormalizationForm.FormKC);
        request.Telefono = NormalizarOpcional(request.Telefono);
        request.Observaciones = NormalizarOpcional(request.Observaciones);
        return (fecha, hora);
    }

    private static string? NormalizarOpcional(string? value)
    {
        var normalized = value?.Trim().Normalize(NormalizationForm.FormKC);
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static ReservaPublicaResponseDto MapearRespuesta(Reserva reserva)
    {
        return new ReservaPublicaResponseDto
        {
            FechaReserva = reserva.FechaReserva,
            HoraReserva = reserva.HoraReserva,
            DuracionMinutos = reserva.DuracionMinutos,
            CantidadPersonas = reserva.CantidadPersonas,
            Estado = reserva.Estado
        };
    }

    private static bool EsClaveDuplicada(Exception exception) =>
        ObtenerNumeroSql(exception) is 2601 or 2627;

    private static bool EsDeadlock(Exception exception) =>
        ObtenerNumeroSql(exception) == 1205;

    private static int? ObtenerNumeroSql(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is Microsoft.Data.SqlClient.SqlException sqlException)
                return sqlException.Number;
        }

        return null;
    }
}

public sealed class PublicReservationsDisabledException : InvalidOperationException
{
    public PublicReservationsDisabledException()
        : base("Las reservaciones públicas aún no están habilitadas.")
    {
    }
}
