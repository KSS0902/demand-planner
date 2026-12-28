using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace DemandPlanner;

/// <summary>Creates and validates the signed token kept in the login cookie.</summary>
public class TokenService
{
    private readonly SymmetricSecurityKey _key;
    private readonly string _issuer;
    public TimeSpan Lifetime { get; }

    public TokenService(IConfiguration config, IHostEnvironment env)
    {
        var key = config["Jwt:Key"];
        if (string.IsNullOrEmpty(key))
        {
            // In development a random key per run is fine: a restart just signs everyone out.
            if (!env.IsDevelopment()) throw new InvalidOperationException("Set the Jwt__Key environment variable.");
            key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        }
        if (key.Length < 32) throw new InvalidOperationException("Jwt:Key must be at least 32 characters.");
        _key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
        _issuer = config["Jwt:Issuer"]!;
        Lifetime = TimeSpan.FromHours(config.GetValue<double>("Jwt:Hours"));
    }

    public string Create(User user, string sessionId) => new JsonWebTokenHandler().CreateToken(
        new SecurityTokenDescriptor
        {
            Issuer = _issuer,
            Audience = _issuer,
            Expires = DateTime.UtcNow + Lifetime,
            Claims = new Dictionary<string, object> { ["sub"] = user.Username, ["sid"] = sessionId },
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256)
        });

    public Task<TokenValidationResult> ValidateAsync(string token) =>
        new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = _issuer,
            ValidAudience = _issuer,
            IssuerSigningKey = _key,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = TimeSpan.FromMinutes(1)
        });
}

/// <summary>Signs a request in from its cookie, if the token is valid and is the user's latest session.</summary>
public class CookieJwtHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    TokenService tokens, Database db)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string CookieName = "dp_session";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(CookieName, out var token)) return AuthenticateResult.NoResult();

        var result = await tokens.ValidateAsync(token);
        if (!result.IsValid) return AuthenticateResult.Fail("Invalid token");

        var user = await db.FindUserAsync(result.Claims["sub"].ToString()!);
        if (user?.SessionId is null || user.SessionId != result.Claims["sid"].ToString())
            return AuthenticateResult.Fail("Session ended");

        // The role comes from the database, so a role change applies at once.
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, user.Username), new Claim(ClaimTypes.Role, user.Role)], Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}
