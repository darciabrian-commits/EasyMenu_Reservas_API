namespace EasyMenu.Reservas.API.DTOs.Reservas;

public sealed class ReservaPublicaResponseDto
{
    public DateOnly FechaReserva { get; init; }

    public TimeOnly HoraReserva { get; init; }

    public int DuracionMinutos { get; init; }

    public int CantidadPersonas { get; init; }

    public string Estado { get; init; } = string.Empty;
}
