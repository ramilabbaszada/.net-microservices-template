using Common.Logging;
using Discount.API.Services;
using Discount.Application.Handlers;
using Discount.Core.Repositories;
using Discount.Infrastructure.Repositories;
using Discount.Infrastructure.Settings;
using Serilog;
using System.Reflection;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
var assemblies = new Assembly[]
    {
        Assembly.GetExecutingAssembly(), typeof(CreateDiscountHandler).Assembly
    };
builder.Services.AddMediatR(cfg=> cfg.RegisterServicesFromAssemblies(assemblies));
builder.Services.AddScoped<IDiscountRepository, DiscountRepository>();
builder.Services.AddGrpc();

builder.Services.Configure<DatabaseSettings>(
    builder.Configuration.GetSection("DatabaseSettings"));
builder.Services.AddPostgresDbMetrics(builder.Configuration.GetSection("DatabaseSettings").GetValue<string>("ConnectionString") ?? string.Empty);

var jwtConfig = builder.Configuration.GetSection("Jwt");
var issuer = jwtConfig["Issuer"] ?? throw new InvalidOperationException("Jwt Issuer missing");
var audience = jwtConfig["Audience"] ?? throw new InvalidOperationException("Jwt Audience missing");
var key = jwtConfig["Key"] ?? throw new InvalidOperationException("Jwt Key missing");
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = issuer,
        ValidAudience = audience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key))
    };
});
builder.Services.AddAuthorization();
builder.Host.UseSerilog(Logging.ConfigureLogger);
builder.AddServiceDefaults();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();
app.MapGrpcService<DiscountService>();
app.MapDefaultEndpoints();

app.Run();
