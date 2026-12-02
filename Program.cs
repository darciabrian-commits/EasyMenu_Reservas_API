using System.Net;
using EasyMenu.Reservas.API.Data;
using EasyMenu.Reservas.API.Services;
using EasyMenu.Reservas.API.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
 
var builder = WebApplication.CreateBuilder(args);
 
builder.Services.AddOpenApi();
builder.Services.AddControllers();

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
 
builder.Services.AddDbContext<EasyMenuReservasDbContext>(options =>
    options.UseSqlServer(connectionString));
 
builder.Services.AddScoped<MesaService>();
builder.Services.AddScoped<ReservaService>();
 
var app = builder.Build();
 
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
 
app.UseForwardedHeaders();
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
 
app.Run();

public partial class Program
{
}
