using System.ComponentModel.DataAnnotations;
using EasyMenu.Reservas.API.DTOs.Reservas;
using EasyMenu.Reservas.API.Security;
using EasyMenu.Reservas.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;

namespace EasyMenu.Reservas.API.Controllers;

[ApiController]
[Route("api/public/reservas")]
public sealed class ReservasPublicasController : ControllerBase
{
    private const string CodigoHeaderName = "X-Reserva-Codigo";
    private readonly ReservaPublicaService _service;

    public ReservasPublicasController(ReservaPublicaService service)
    {
        _service = service;
    }

    [AllowAnonymous]
    [EnableRateLimiting("public-read")]
    [HttpGet("disponibilidad")]
    public async Task<ActionResult<DisponibilidadPublicaResponseDto>> ConsultarDisponibilidad(
        [BindRequired, FromQuery] DateOnly fecha,
        [BindRequired, FromQuery] TimeOnly hora,
        [FromQuery, Range(1, int.MaxValue)] int cantidadPersonas,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _service.ConsultarDisponibilidadAsync(
                fecha,
                hora,
                cantidadPersonas,
                cancellationToken));
        }
        catch (PublicReservationsDisabledException ex)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { mensaje = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { mensaje = ex.Message });
        }
    }

    [AllowAnonymous]
    [EnableRateLimiting("public-write")]
    [HttpPost]
    public async Task<IActionResult> Crear(
        [FromBody] ReservaPublicaCreateDto request,
        CancellationToken cancellationToken)
    {
        if (!Request.Headers.TryGetValue("Idempotency-Key", out var keys) ||
            keys.Count != 1 ||
            !ReservaPublicaCredential.TryNormalizeIdempotencyKey(
                keys[0],
                out var normalizedKey))
        {
            return BadRequest(new
            {
                mensaje = "Se requiere un Idempotency-Key UUID v4 válido."
            });
        }

        var keyHash = ReservaPublicaCredential.CalcularHash(normalizedKey);

        try
        {
            var solicitudHash = ReservaPublicaCredential.CalcularHashSolicitud(request);
            var (reserva, repetida) = await _service.CrearAsync(
                request,
                keyHash,
                solicitudHash,
                cancellationToken);

            return repetida
                ? Ok(reserva)
                : StatusCode(StatusCodes.Status201Created, reserva);
        }
        catch (PublicReservationsDisabledException ex)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { mensaje = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { mensaje = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { mensaje = ex.Message });
        }
    }

    [AllowAnonymous]
    [EnableRateLimiting("public-read")]
    [HttpGet("consulta")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<ReservaPublicaResponseDto>> Consultar(
        CancellationToken cancellationToken)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!TryGetCodigoHash(out var codigoHash))
            return BadRequest(new { mensaje = "El código de consulta no es válido." });

        var reserva = await _service.ConsultarAsync(codigoHash, cancellationToken);
        return reserva is null
            ? NotFound(new { mensaje = "No se encontró la reserva." })
            : Ok(reserva);
    }

    [AllowAnonymous]
    [EnableRateLimiting("public-write")]
    [HttpPost("cancelar")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Cancelar(CancellationToken cancellationToken)
    {
        Response.Headers["Cache-Control"] = "no-store";
        if (!TryGetCodigoHash(out var codigoHash))
            return BadRequest(new { mensaje = "El código de consulta no es válido." });

        try
        {
            if (!await _service.CancelarAsync(codigoHash, cancellationToken))
                return NotFound(new { mensaje = "No se encontró la reserva." });

            return Ok(new { mensaje = "La reserva está cancelada." });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { mensaje = ex.Message });
        }
    }

    private bool TryGetCodigoHash(out string codigoHash)
    {
        codigoHash = string.Empty;
        if (!Request.Headers.TryGetValue(CodigoHeaderName, out var values) ||
            values.Count != 1 ||
            !ReservaPublicaCredential.TryNormalizeIdempotencyKey(
                values[0],
                out var normalizedCode))
        {
            return false;
        }

        codigoHash = ReservaPublicaCredential.CalcularHash(normalizedCode);
        return true;
    }
}
