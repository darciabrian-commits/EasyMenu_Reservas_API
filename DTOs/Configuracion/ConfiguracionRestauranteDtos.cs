using System.ComponentModel.DataAnnotations;

namespace EasyMenu.Reservas.API.DTOs.Configuracion;

/// <summary>Una ventana de atención local, expresada en formato HH:mm.</summary>
public sealed record HorarioAtencionDto(string Apertura, string Cierre);

/// <summary>Una ventana de atención y la última hora de inicio que cabe en ella.</summary>
public sealed record HorarioAtencionCalculadoDto(
    string Apertura,
    string Cierre,
    string? UltimaReservacion);

/// <summary>Configuración comercial efectiva del restaurante.</summary>
public sealed record ConfiguracionRestauranteResponseDto(
    IReadOnlyDictionary<string, IReadOnlyList<HorarioAtencionCalculadoDto>> HorariosSemanales,
    IReadOnlyDictionary<string, IReadOnlyList<HorarioAtencionCalculadoDto>> HorariosEspeciales,
    int DuracionReservaMinutos,
    int DuracionMaximaSesionConsumoMinutos,
    int VigenciaCodigoTemporalMinutos,
    int ToleranciaLlegadaTardiaMinutos,
    string ZonaHorariaId,
    bool ReservasPublicasHabilitadas,
    string Version);

/// <summary>Actualización completa con la versión leída previamente.</summary>
public sealed record ActualizarConfiguracionRestauranteRequest
{
    [Required]
    public required Dictionary<string, List<HorarioAtencionDto>> HorariosSemanales { get; init; }

    [Required]
    public required Dictionary<string, List<HorarioAtencionDto>> HorariosEspeciales { get; init; }

    [Range(1, 1440)]
    public int DuracionReservaMinutos { get; init; }

    [Range(1, 1440)]
    public int DuracionMaximaSesionConsumoMinutos { get; init; }

    [Range(1, 1440)]
    public int VigenciaCodigoTemporalMinutos { get; init; }

    [Range(0, 1440)]
    public int ToleranciaLlegadaTardiaMinutos { get; init; }

    [Required]
    public required string Version { get; init; }

    public bool ReservasPublicasHabilitadas { get; init; }
}
