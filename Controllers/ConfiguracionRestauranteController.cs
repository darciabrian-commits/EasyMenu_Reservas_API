using EasyMenu.Reservas.API.DTOs.Configuracion;
using EasyMenu.Reservas.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EasyMenu.Reservas.API.Controllers;

[ApiController]
[Authorize(Policy = "ReservasConfiguracion")]
[Route("api/configuracion-restaurante")]
public sealed class ConfiguracionRestauranteController : ControllerBase
{
    private readonly ConfiguracionRestauranteService _service;

    public ConfiguracionRestauranteController(ConfiguracionRestauranteService service)
    {
        _service = service;
    }

    [HttpGet]
    public async Task<ActionResult<ConfiguracionRestauranteResponseDto>> Obtener(
        CancellationToken cancellationToken)
    {
        return Ok(await _service.ObtenerAsync(cancellationToken));
    }

    [HttpPut]
    public async Task<ActionResult<ConfiguracionRestauranteResponseDto>> Actualizar(
        ActualizarConfiguracionRestauranteRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _service.ActualizarAsync(request, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { mensaje = exception.Message });
        }
        catch (ConfiguracionRestauranteConflictException exception)
        {
            return Conflict(new { mensaje = exception.Message });
        }
    }
}
