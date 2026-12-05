using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace EasyMenu.Reservas.API.Security;

public sealed class ServiceApiKeyAuthenticationHandler
    : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "ReservasServiceKey";
    public const string HeaderName = "X-Reservas-Service-Key";
    public const string ConfigurationHeaderName = "X-Reservas-Configuration-Key";
    private const string ConfigurationKey = "Authentication:ServiceApiKey";
    private const string ConfigurationAdminKey = "Authentication:ConfigurationApiKey";
    private const int MinimumKeyLengthBytes = 32;

    private readonly IConfiguration _configuration;

    public ServiceApiKeyAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IConfiguration configuration)
        : base(options, logger, encoder)
    {
        _configuration = configuration;
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var configuredKey = _configuration[ConfigurationKey];
        var serviceKeyValid = TryMatchCredential(
            configuredKey,
            HeaderName,
            out var serviceKeyConfigured,
            out var serviceKeyInvalid);
        var configurationKeyValid = TryMatchCredential(
            _configuration[ConfigurationAdminKey],
            ConfigurationHeaderName,
            out var configurationKeyConfigured,
            out var configurationKeyInvalid);

        if (!serviceKeyValid && !configurationKeyValid)
        {
            if (serviceKeyInvalid || configurationKeyInvalid)
                return Task.FromResult(
                    AuthenticateResult.Fail("Credencial de servicio inválida."));
            if (!serviceKeyConfigured && !configurationKeyConfigured)
                return Task.FromResult(AuthenticateResult.NoResult());
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier,
                serviceKeyValid ? "EasyMenuWebService" : "RestaurantConfigurationAdministrator")
        };
        if (serviceKeyValid)
            claims.Add(new Claim("scope", "reservas.admin"));
        if (configurationKeyValid)
            claims.Add(new Claim("scope", "reservas.config"));

        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, SchemeName);

        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    private bool TryMatchCredential(
        string? configuredKey,
        string headerName,
        out bool configured,
        out bool invalid)
    {
        configured = !string.IsNullOrEmpty(configuredKey) &&
            Encoding.UTF8.GetByteCount(configuredKey) >= MinimumKeyLengthBytes;
        invalid = false;
        if (!Request.Headers.TryGetValue(headerName, out var values) || values.Count == 0)
            return false;

        if (values.Count != 1 || !configured)
        {
            invalid = true;
            return false;
        }

        var expectedBytes = Encoding.UTF8.GetBytes(configuredKey!);
        var suppliedBytes = Encoding.UTF8.GetBytes(values[0] ?? string.Empty);
        if (!CryptographicOperations.FixedTimeEquals(expectedBytes, suppliedBytes))
        {
            invalid = true;
            return false;
        }

        return true;
    }
}
