using System.Net;
using EasyMenu.Reservas.API.Data;
using EasyMenu.Reservas.API.Services;
using EasyMenu.Reservas.API.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using EasyMenu.Reservas.API.Configuration;
 
var builder = WebApplication.CreateBuilder(args);
 
builder.Services.AddOpenApi();
builder.Services.AddControllers();

var publicReservations = builder.Configuration
    .GetSection(PublicReservationsOptions.SectionName)
    .Get<PublicReservationsOptions>() ?? new PublicReservationsOptions();
if (publicReservations.ReadPermitsPerMinute <= 0 ||
    publicReservations.WritePermitsPerMinute <= 0)
{
    throw new InvalidOperationException(
        "Los límites de solicitudes públicas deben ser mayores que cero.");
}

builder.Services
    .AddOptions<PublicReservationsOptions>()
    .Bind(builder.Configuration.GetSection(PublicReservationsOptions.SectionName));
builder.Services
    .AddOptions<ReservationSecurityOptions>()
    .Bind(builder.Configuration.GetSection(ReservationSecurityOptions.SectionName));

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("public-read", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = publicReservations.ReadPermitsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.AddPolicy("public-write", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = publicReservations.WritePermitsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

builder.Services
    .AddOptions<ForwardedHeadersOptions>()
    .Configure<IConfiguration>((options, configuration) =>
    {
        var configuredProxyAddresses = configuration
            .GetSection("ReverseProxy:KnownProxies")
            .GetChildren()
            .Select(section => section.Value ?? string.Empty);
        var trustedProxyAddresses = configuredProxyAddresses
            .Select(address => IPAddress.TryParse(address, out var parsedAddress)
                ? parsedAddress
                : throw new InvalidOperationException(
                    $"La IP configurada en ReverseProxy:KnownProxies no es válida: '{address}'."));

        options.ForwardedHeaders =
            ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(IPAddress.Loopback);
        options.KnownProxies.Add(IPAddress.IPv6Loopback);

        foreach (var address in trustedProxyAddresses)
            options.KnownProxies.Add(address);
    });

builder.Services
    .AddAuthentication(ServiceApiKeyAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, ServiceApiKeyAuthenticationHandler>(
        ServiceApiKeyAuthenticationHandler.SchemeName,
        _ => { });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("ReservasAdministracion", policy =>
        policy.RequireAuthenticatedUser()
            .RequireClaim("scope", "reservas.admin"));
    options.AddPolicy("ReservasConfiguracion", policy =>
        policy.RequireAuthenticatedUser()
            .RequireClaim("scope", "reservas.config"));
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireClaim("scope", "reservas.admin")
        .Build();
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Configure ConnectionStrings__DefaultConnection para iniciar la API.");
}

var serviceApiKey = builder.Configuration["Authentication:ServiceApiKey"];
var configurationApiKey = builder.Configuration["Authentication:ConfigurationApiKey"];
if (!string.IsNullOrEmpty(serviceApiKey) &&
    string.Equals(serviceApiKey, configurationApiKey, StringComparison.Ordinal))
{
    throw new InvalidOperationException(
        "La clave de administración de configuración debe ser distinta de la clave de servicio.");
}
 
builder.Services.AddDbContextFactory<EasyMenuReservasDbContext>(options =>
    options.UseSqlServer(connectionString));
 
builder.Services.AddScoped<MesaService>();
builder.Services.AddScoped<ReservaService>();
builder.Services.AddScoped<DisponibilidadService>();
builder.Services.AddScoped<ReservaPublicaService>();
builder.Services.AddScoped<ConfiguracionRestauranteService>();
 
var app = builder.Build();
 
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
 
app.UseForwardedHeaders();
app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
 
app.Run();

public partial class Program
{
}
