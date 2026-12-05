using System.Text.Json;

namespace EasyMenu.Reservas.API.Models;

public sealed class ConfiguracionRestaurante
{
    public const int IdUnico = 1;

    public int Id { get; set; } = IdUnico;

    public string HorariosSemanalesJson { get; set; } = "{}";

    public string HorariosEspecialesJson { get; set; } = "{}";

    public int DuracionReservaMinutos { get; set; } = 90;

    public int DuracionMaximaSesionConsumoMinutos { get; set; } = 120;

    public int VigenciaCodigoTemporalMinutos { get; set; } = 5;

    public int ToleranciaLlegadaTardiaMinutos { get; set; } = 15;

    public string ZonaHorariaId { get; set; } = "America/El_Salvador";

    public bool ReservasPublicasHabilitadas { get; set; }

    public byte[] Version { get; set; } = [];

    public static ConfiguracionRestaurante CrearInicial()
    {
        var weekly = Enum.GetNames<DayOfWeek>().ToDictionary(
            day => day,
            _ => new[] { new { apertura = "10:00", cierre = "21:00" } });

        return new ConfiguracionRestaurante
        {
            HorariosSemanalesJson = JsonSerializer.Serialize(weekly),
            HorariosEspecialesJson = "{}",
            DuracionReservaMinutos = 90,
            DuracionMaximaSesionConsumoMinutos = 120,
            VigenciaCodigoTemporalMinutos = 5,
            ToleranciaLlegadaTardiaMinutos = 15,
            ZonaHorariaId = "America/El_Salvador",
            ReservasPublicasHabilitadas = false
        };
    }
}
