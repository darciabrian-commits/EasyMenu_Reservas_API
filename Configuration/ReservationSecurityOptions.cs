namespace EasyMenu.Reservas.API.Configuration;

public sealed class ReservationSecurityOptions
{
    public const string SectionName = "ReservationSecurity";

    public bool AllowPublicReservationsInProduction { get; set; }
}
