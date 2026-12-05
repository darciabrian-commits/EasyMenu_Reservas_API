namespace EasyMenu.Reservas.API.Configuration;

public sealed class PublicReservationsOptions
{
    public const string SectionName = "PublicReservations";

    public int ReadPermitsPerMinute { get; set; } = 30;

    public int WritePermitsPerMinute { get; set; } = 5;
}
