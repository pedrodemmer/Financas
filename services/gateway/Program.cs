using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var isDevelopment = builder.Environment.IsDevelopment();

var jwtSecret = builder.Configuration["Jwt:Secret"] ?? builder.Configuration["JWT_SECRET"];
if (string.IsNullOrWhiteSpace(jwtSecret) || Encoding.UTF8.GetByteCount(jwtSecret) < 32)
    throw new InvalidOperationException("JWT_SECRET deve ser configurada e conter pelo menos 32 bytes UTF-8.");

var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? builder.Configuration["JWT_ISSUER"] ?? "TccProway";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? builder.Configuration["JWT_AUDIENCE"] ?? "TccProway.Client";

var externalClusters = new[] { "auth", "ia-whatsapp", "open-finance" };
foreach (var cluster in externalClusters)
{
    var address = builder.Configuration[$"ReverseProxy:Clusters:{cluster}:Destinations:principal:Address"];
    if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) ||
        (!isDevelopment && uri.Scheme != Uri.UriSchemeHttps))
    {
        throw new InvalidOperationException(
            $"O destino do serviço '{cluster}' deve ser uma URL HTTPS válida fora de Development.");
    }
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = jwtIssuer,
        ValidateAudience = true,
        ValidAudience = jwtAudience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30)
    };
});

builder.Services.AddAuthorization(options => options.AddPolicy("UsuarioAutenticado", policy =>
    policy.RequireAuthenticatedUser().RequireClaim("sub")));
builder.Services.AddReverseProxy().LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapReverseProxy();
app.Run();
