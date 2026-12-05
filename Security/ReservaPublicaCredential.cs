using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EasyMenu.Reservas.API.DTOs.Reservas;
using EasyMenu.Reservas.API.Services;

namespace EasyMenu.Reservas.API.Security;

public static class ReservaPublicaCredential
{
    public static bool TryNormalizeIdempotencyKey(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (!Guid.TryParseExact(value, "D", out var key))
            return false;

        normalized = key.ToString("D").ToLowerInvariant();
        return normalized[14] == '4' &&
            normalized[19] is '8' or '9' or 'a' or 'b';
    }

    public static string CalcularHash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static string CalcularHashSolicitud(ReservaPublicaCreateDto dto)
    {
        if (!dto.FechaReserva.HasValue || !dto.HoraReserva.HasValue)
            throw new ArgumentException("La fecha y hora de la reservación son obligatorias.");

        ConfiguracionRestauranteService.ValidarFechaHora(
            dto.FechaReserva.Value,
            dto.HoraReserva.Value);

        var normalized = new
        {
            nombreCliente = dto.NombreCliente.Trim().Normalize(NormalizationForm.FormKC),
            telefono = NormalizarOpcional(dto.Telefono),
            fechaReserva = dto.FechaReserva.Value.ToString(
                "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture),
            horaReserva = dto.HoraReserva.Value.ToString(
                "HH:mm",
                System.Globalization.CultureInfo.InvariantCulture),
            dto.CantidadPersonas,
            observaciones = NormalizarOpcional(dto.Observaciones)
        };

        return CalcularHash(JsonSerializer.Serialize(normalized));
    }

    private static string? NormalizarOpcional(string? value)
    {
        var normalized = value?.Trim().Normalize(NormalizationForm.FormKC);
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }
}
