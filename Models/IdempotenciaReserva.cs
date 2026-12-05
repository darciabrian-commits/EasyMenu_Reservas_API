namespace EasyMenu.Reservas.API.Models;

public class IdempotenciaReserva
{
    public string ClaveHash { get; set; } = string.Empty;

    public string SolicitudHash { get; set; } = string.Empty;

    public int ReservaId { get; set; }

    public DateTime FechaCreacion { get; set; }

    public Reserva? Reserva { get; set; }
}
