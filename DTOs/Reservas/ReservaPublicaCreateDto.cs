using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace EasyMenu.Reservas.API.DTOs.Reservas;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ReservaPublicaCreateDto
{
    [Required]
    [MaxLength(120)]
    public string NombreCliente { get; set; } = string.Empty;

    [MaxLength(30)]
    public string? Telefono { get; set; }

    [Required]
    public DateOnly? FechaReserva { get; set; }

    [Required]
    public TimeOnly? HoraReserva { get; set; }

    [Range(1, int.MaxValue)]
    public int CantidadPersonas { get; set; }

    [MaxLength(300)]
    public string? Observaciones { get; set; }
}
