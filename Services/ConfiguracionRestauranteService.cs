using System.Data;
using System.Globalization;
using System.Text.Json;
using EasyMenu.Reservas.API.Data;
using EasyMenu.Reservas.API.DTOs.Configuracion;
using EasyMenu.Reservas.API.Models;
using EasyMenu.Reservas.API.Utilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace EasyMenu.Reservas.API.Services;

public sealed class ConfiguracionRestauranteService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly EasyMenuReservasDbContext _context;

    public ConfiguracionRestauranteService(EasyMenuReservasDbContext context)
    {
        _context = context;
    }

    public async Task<ConfiguracionRestauranteResponseDto> ObtenerAsync(
        CancellationToken cancellationToken = default)
    {
        var configuration = await ObtenerEntidadAsync(cancellationToken);
        return Mapear(configuration);
    }

    public async Task<ConfiguracionRestaurante> ObtenerEntidadAsync(
        CancellationToken cancellationToken = default)
    {
        return await _context.ConfiguracionRestaurante
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == ConfiguracionRestaurante.IdUnico,
                cancellationToken)
            ?? throw new InvalidOperationException(
                "No existe la configuración inicial del restaurante. Aplique las migraciones versionadas.");
    }

    public async Task ValidarHorarioAsync(
        DateOnly fecha,
        TimeOnly hora,
        int duracionMinutos,
        CancellationToken cancellationToken = default)
    {
        if (fecha.ToDateTime(hora) <= RelojElSalvador.Ahora)
            throw new ArgumentException("La fecha y hora deben ser futuras.");

        var configuration = await ObtenerEntidadAsync(cancellationToken);
        var schedule = LeerHorarios(configuration);
        if (!EstaDentroDeHorario(
                fecha,
                hora,
                duracionMinutos,
                schedule.Weekly,
                schedule.Special))
        {
            throw new ArgumentException(
                "El horario solicitado está fuera del horario de atención configurado.");
        }
    }

    public async Task<ConfiguracionRestauranteResponseDto> ActualizarAsync(
        ActualizarConfiguracionRestauranteRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryDecodeVersion(request.Version, out var requestedVersion))
            throw new ArgumentException("La versión de configuración no es válida.");

        var normalized = NormalizarYValidar(request);
        await using var transaction = await IniciarTransaccionAsync(cancellationToken);

        try
        {
            var current = await _context.ConfiguracionRestaurante
                .SingleOrDefaultAsync(
                    item => item.Id == ConfiguracionRestaurante.IdUnico,
                    cancellationToken)
                ?? throw new InvalidOperationException(
                    "No existe la configuración inicial del restaurante.");

            if (!current.Version.AsSpan().SequenceEqual(requestedVersion))
                throw new ConfiguracionRestauranteConflictException(
                    "La configuración cambió desde que fue consultada. Recargue antes de volver a guardar.");

            var now = RelojElSalvador.Ahora;
            var futureReservations = await _context.Reservas
                .AsNoTracking()
                .Where(reservation =>
                    reservation.Estado != "CANCELADA" &&
                    reservation.FechaReserva >= DateOnly.FromDateTime(now))
                .Select(reservation => new
                {
                    reservation.Id,
                    reservation.FechaReserva,
                    reservation.HoraReserva,
                    reservation.DuracionMinutos
                })
                .ToListAsync(cancellationToken);

            var incompatible = futureReservations.FirstOrDefault(reservation =>
                reservation.FechaReserva.ToDateTime(reservation.HoraReserva) > now &&
                !EstaDentroDeHorario(
                    reservation.FechaReserva,
                    reservation.HoraReserva,
                    reservation.DuracionMinutos,
                    normalized.Weekly,
                    normalized.Special));

            if (incompatible is not null)
            {
                throw new ConfiguracionRestauranteConflictException(
                    $"El cambio dejaría fuera del horario una reservación futura (id {incompatible.Id}, " +
                    $"{incompatible.FechaReserva:yyyy-MM-dd} {incompatible.HoraReserva:HH:mm}). " +
                    "Resuelva el conflicto explícitamente antes de actualizar la configuración.");
            }

            current.HorariosSemanalesJson = JsonSerializer.Serialize(normalized.Weekly, JsonOptions);
            current.HorariosEspecialesJson = JsonSerializer.Serialize(normalized.Special, JsonOptions);
            current.DuracionReservaMinutos = request.DuracionReservaMinutos;
            current.DuracionMaximaSesionConsumoMinutos =
                request.DuracionMaximaSesionConsumoMinutos;
            current.VigenciaCodigoTemporalMinutos = request.VigenciaCodigoTemporalMinutos;
            current.ToleranciaLlegadaTardiaMinutos = request.ToleranciaLlegadaTardiaMinutos;
            current.ReservasPublicasHabilitadas = request.ReservasPublicasHabilitadas;

            await _context.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
                await transaction.CommitAsync(cancellationToken);

            return Mapear(current);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConfiguracionRestauranteConflictException(
                "La configuración cambió desde que fue consultada. Recargue antes de volver a guardar.");
        }
    }

    public static void ValidarFechaHora(DateOnly fecha, TimeOnly hora)
    {
        if (fecha == default)
            throw new ArgumentException("La fecha de la reservación es obligatoria.");

        if (hora.Ticks % TimeSpan.TicksPerMinute != 0)
            throw new ArgumentException(
                "La hora debe tener precisión de minutos y no incluir segundos ni fracciones.");
    }

    private static (Dictionary<string, List<HorarioAtencionDto>> Weekly,
        Dictionary<string, List<HorarioAtencionDto>> Special) NormalizarYValidar(
        ActualizarConfiguracionRestauranteRequest request)
    {
        if (request.HorariosSemanales is null || request.HorariosEspeciales is null)
            throw new ArgumentException("Los horarios semanal y especial son obligatorios.");

        if (request.DuracionReservaMinutos is < 1 or > 1440 ||
            request.DuracionMaximaSesionConsumoMinutos is < 1 or > 1440 ||
            request.VigenciaCodigoTemporalMinutos is < 1 or > 1440 ||
            request.ToleranciaLlegadaTardiaMinutos is < 0 or > 1440)
        {
            throw new ArgumentException("Una o más duraciones están fuera del rango permitido.");
        }

        var weekly = new Dictionary<string, List<HorarioAtencionDto>>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var (dayName, windows) in request.HorariosSemanales)
        {
            if (!Enum.TryParse<DayOfWeek>(dayName, true, out var day) ||
                !Enum.IsDefined(day))
            {
                throw new ArgumentException($"El día semanal '{dayName}' no es válido.");
            }

            if (!weekly.TryAdd(day.ToString(), ValidarVentanas(windows, day.ToString())))
                throw new ArgumentException($"El día semanal '{dayName}' está duplicado.");
        }

        var special = new Dictionary<string, List<HorarioAtencionDto>>(
            StringComparer.Ordinal);
        foreach (var (dateText, windows) in request.HorariosEspeciales)
        {
            if (!DateOnly.TryParseExact(
                    dateText,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var date))
            {
                throw new ArgumentException(
                    $"La fecha especial '{dateText}' debe usar el formato yyyy-MM-dd.");
            }

            if (!special.TryAdd(
                    date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ValidarVentanas(windows, dateText)))
            {
                throw new ArgumentException($"La fecha especial '{dateText}' está duplicada.");
            }
        }

        return (weekly, special);
    }

    private static List<HorarioAtencionDto> ValidarVentanas(
        List<HorarioAtencionDto>? windows,
        string scheduleName)
    {
        if (windows is null)
            throw new ArgumentException($"Las ventanas de '{scheduleName}' no son válidas.");

        var ranges = new List<(int Start, int End)>();
        foreach (var window in windows)
        {
            if (window is null ||
                !TryParseTime(window.Apertura, out var open) ||
                !TryParseTime(window.Cierre, out var close) ||
                open == close)
            {
                throw new ArgumentException(
                    $"El horario de '{scheduleName}' debe usar HH:mm y apertura/cierre distintos.");
            }

            var start = open.Hour * 60 + open.Minute;
            var end = close.Hour * 60 + close.Minute;
            if (end < start)
                end += 24 * 60;

            ranges.Add((start, end));
        }

        var expanded = ranges
            .SelectMany(range => range.End <= 24 * 60
                ? new[] { (range.Start, range.End) }
                : new[] { (range.Start, 24 * 60), (0, range.End - 24 * 60) })
            .OrderBy(range => range.Item1)
            .ToArray();
        for (var index = 1; index < expanded.Length; index++)
        {
            if (expanded[index].Item1 < expanded[index - 1].Item2)
                throw new ArgumentException(
                    $"Las ventanas de '{scheduleName}' no pueden solaparse.");
        }

        return windows
            .Select(window => new HorarioAtencionDto(
                TimeOnly.ParseExact(window.Apertura, "HH:mm", CultureInfo.InvariantCulture)
                    .ToString("HH:mm", CultureInfo.InvariantCulture),
                TimeOnly.ParseExact(window.Cierre, "HH:mm", CultureInfo.InvariantCulture)
                    .ToString("HH:mm", CultureInfo.InvariantCulture)))
            .ToList();
    }

    private static (Dictionary<string, List<HorarioAtencionDto>> Weekly,
        Dictionary<string, List<HorarioAtencionDto>> Special) LeerHorarios(
        ConfiguracionRestaurante configuration)
    {
        try
        {
            var weekly = JsonSerializer.Deserialize<Dictionary<string, List<HorarioAtencionDto>>>(
                configuration.HorariosSemanalesJson,
                JsonOptions);
            var special = JsonSerializer.Deserialize<Dictionary<string, List<HorarioAtencionDto>>>(
                configuration.HorariosEspecialesJson,
                JsonOptions);
            if (weekly is null || special is null)
                throw new JsonException("La configuración de horarios está vacía.");
            return (weekly, special);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                "La configuración persistida de horarios no es válida.",
                exception);
        }
    }

    private static bool EstaDentroDeHorario(
        DateOnly fecha,
        TimeOnly hora,
        int duracionMinutos,
        IReadOnlyDictionary<string, List<HorarioAtencionDto>> weekly,
        IReadOnlyDictionary<string, List<HorarioAtencionDto>> special)
    {
        if (duracionMinutos is < 1 or > 1440)
            return false;

        var start = fecha.ToDateTime(hora);
        var end = start.AddMinutes(duracionMinutos);
        for (var dayOffset = 0; dayOffset <= 1; dayOffset++)
        {
            if (dayOffset == 1 && fecha == DateOnly.MinValue)
                continue;

            var scheduleDate = fecha.AddDays(-dayOffset);
            var dateKey = scheduleDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var windows = special.TryGetValue(dateKey, out var specialWindows)
                ? specialWindows
                : weekly.TryGetValue(scheduleDate.DayOfWeek.ToString(), out var weeklyWindows)
                    ? weeklyWindows
                    : [];

            foreach (var window in windows)
            {
                if (!TryParseTime(window.Apertura, out var open) ||
                    !TryParseTime(window.Cierre, out var close) ||
                    open == close)
                {
                    throw new InvalidOperationException(
                        "La configuración persistida contiene una ventana horaria inválida.");
                }

                var windowStart = scheduleDate.ToDateTime(open);
                var windowEnd = scheduleDate.ToDateTime(close);
                if (close < open)
                    windowEnd = windowEnd.AddDays(1);

                if (start >= windowStart && end <= windowEnd)
                    return true;
            }
        }

        return false;
    }

    private static ConfiguracionRestauranteResponseDto Mapear(
        ConfiguracionRestaurante configuration)
    {
        var (weekly, special) = LeerHorarios(configuration);
        return new ConfiguracionRestauranteResponseDto(
            CalcularUltimasReservaciones(weekly, configuration.DuracionReservaMinutos),
            CalcularUltimasReservaciones(special, configuration.DuracionReservaMinutos),
            configuration.DuracionReservaMinutos,
            configuration.DuracionMaximaSesionConsumoMinutos,
            configuration.VigenciaCodigoTemporalMinutos,
            configuration.ToleranciaLlegadaTardiaMinutos,
            configuration.ZonaHorariaId,
            configuration.ReservasPublicasHabilitadas,
            Convert.ToBase64String(configuration.Version));
    }

    private static Dictionary<string, IReadOnlyList<HorarioAtencionCalculadoDto>>
        CalcularUltimasReservaciones(
            IReadOnlyDictionary<string, List<HorarioAtencionDto>> schedules,
            int duration)
    {
        return schedules.ToDictionary(
            entry => entry.Key,
            entry => (IReadOnlyList<HorarioAtencionCalculadoDto>)entry.Value
                .Select(window =>
                {
                    if (!TryParseTime(window.Apertura, out var open))
                        throw new InvalidOperationException(
                            "La configuración persistida contiene una hora de apertura inválida.");
                    if (!TryParseTime(window.Cierre, out var close))
                        throw new InvalidOperationException(
                            "La configuración persistida contiene una hora de cierre inválida.");
                    var windowMinutes = (close.ToTimeSpan() - open.ToTimeSpan()).TotalMinutes;
                    if (windowMinutes < 0)
                        windowMinutes += TimeSpan.FromDays(1).TotalMinutes;
                    var latestStart = windowMinutes < duration
                        ? null
                        : close.AddMinutes(-duration).ToString(
                            "HH:mm",
                            CultureInfo.InvariantCulture);
                    return new HorarioAtencionCalculadoDto(
                        window.Apertura,
                        window.Cierre,
                        latestStart);
                })
                .ToArray(),
            schedules is Dictionary<string, List<HorarioAtencionDto>> dictionary
                ? dictionary.Comparer
                : StringComparer.Ordinal);
    }

    private static bool TryParseTime(string? value, out TimeOnly time)
    {
        return TimeOnly.TryParseExact(
            value,
            "HH:mm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out time);
    }

    private static bool TryDecodeVersion(string value, out byte[] version)
    {
        version = [];
        try
        {
            version = Convert.FromBase64String(value);
            return version.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private async Task<IDbContextTransaction?> IniciarTransaccionAsync(
        CancellationToken cancellationToken)
    {
        return _context.Database.IsRelational()
            ? await _context.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken)
            : null;
    }
}

public sealed class ConfiguracionRestauranteConflictException : InvalidOperationException
{
    public ConfiguracionRestauranteConflictException(string message)
        : base(message)
    {
    }
}
