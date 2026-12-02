namespace EasyMenu.Reservas.API.Utilities;

internal static class RelojElSalvador
{
    private static readonly TimeZoneInfo ZonaHoraria =
        TimeZoneInfo.FindSystemTimeZoneById("America/El_Salvador");

    public static DateTime Ahora =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ZonaHoraria);
}
