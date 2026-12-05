using EasyMenu.Reservas.API.DTOs.Reservas;
using EasyMenu.Reservas.API.Security;

namespace EasyMenu.Reservas.Tests;

public sealed class ReservaPublicaCredentialTests
{
    [Fact]
    public void HashSolicitud_RechazaFechaYHoraAusentes()
    {
        var missingDate = CrearSolicitud();
        missingDate.FechaReserva = null;
        var missingTime = CrearSolicitud();
        missingTime.HoraReserva = null;

        Assert.Throws<ArgumentException>(() =>
            ReservaPublicaCredential.CalcularHashSolicitud(missingDate));
        Assert.Throws<ArgumentException>(() =>
            ReservaPublicaCredential.CalcularHashSolicitud(missingTime));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void HashSolicitud_RechazaSegundosYFraccionesDeSegundo(
        int seconds,
        int ticks)
    {
        var request = CrearSolicitud();
        request.HoraReserva = new TimeOnly(18, 0, seconds).Add(
            TimeSpan.FromTicks(ticks));

        Assert.Throws<ArgumentException>(() =>
            ReservaPublicaCredential.CalcularHashSolicitud(request));
    }

    [Fact]
    public void HashSolicitud_RechazaFechaPorDefecto()
    {
        var request = CrearSolicitud();
        request.FechaReserva = DateOnly.MinValue;

        Assert.Throws<ArgumentException>(() =>
            ReservaPublicaCredential.CalcularHashSolicitud(request));
    }

    private static ReservaPublicaCreateDto CrearSolicitud() =>
        new()
        {
            NombreCliente = "Cliente",
            FechaReserva = DateOnly.FromDateTime(DateTime.Today.AddDays(1)),
            HoraReserva = new TimeOnly(18, 0),
            CantidadPersonas = 2
        };
}
