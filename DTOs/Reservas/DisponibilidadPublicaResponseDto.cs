namespace EasyMenu.Reservas.API.DTOs.Reservas;

public sealed class DisponibilidadPublicaResponseDto
{
    public bool Disponible { get; init; }

    public int DuracionMinutos { get; init; }
}
