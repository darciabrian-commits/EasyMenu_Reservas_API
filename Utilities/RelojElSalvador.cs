namespace EasyMenu.Reservas.API.Utilities;

internal static class RelojElSalvador
{
    private static readonly TimeZoneInfo ZonaHoraria = ObtenerZonaHoraria();

    public static DateTime Ahora =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ZonaHoraria);

    private static TimeZoneInfo ObtenerZonaHoraria()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("America/El_Salvador");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Central America Standard Time");
        }
    }
}
