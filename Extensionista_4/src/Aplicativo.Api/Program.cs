using Aplicativo.Api.Application.Query;
using Aplicativo.Api.Application.Services;
using Aplicativo.Api.Authorization;
using Aplicativo.Api.Data.Context;
using Aplicativo.Api.Options;
using Aplicativo.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Scalar.AspNetCore;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
builder.Services.Configure<GoogleOptions>(builder.Configuration.GetSection(GoogleOptions.SectionName));
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.Configure<BootstrapOptions>(builder.Configuration.GetSection(BootstrapOptions.SectionName));

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Configure ConnectionStrings:DefaultConnection nos User Secrets ou em ConnectionStrings__DefaultConnection no ambiente da API.");
}

SqlConnectionStringBuilder sqlConnection;
try
{
    sqlConnection = new SqlConnectionStringBuilder(connectionString);
}
catch (ArgumentException)
{
    throw new InvalidOperationException(
        "ConnectionStrings:DefaultConnection deve conter uma string SQL Server válida, começando diretamente pelas opções de conexão.");
}

if (string.IsNullOrWhiteSpace(sqlConnection.DataSource) || string.IsNullOrWhiteSpace(sqlConnection.InitialCatalog))
    throw new InvalidOperationException("Informe o servidor e o banco de dados em ConnectionStrings:DefaultConnection.");
builder.Services.AddDbContext<LogTrackDbContext>(options => options.UseSqlServer(connectionString));

var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
    ?? throw new InvalidOperationException("A seção Jwt não foi configurada.");

if (Encoding.UTF8.GetByteCount(jwtOptions.Key) < 32)
    throw new InvalidOperationException("Jwt:Key precisa ter pelo menos 32 bytes.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key)),
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddSingleton<IAuthorizationPolicyProvider, ModuleAuthorizationPolicyProvider>();
builder.Services.AddScoped<IAuthorizationHandler, ModuleAuthorizationHandler>();
builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddSingleton<GoogleTokenService>();
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddScoped<AuthorizationBootstrapService>();
builder.Services.AddScoped<UserAuthorizationService>();
builder.Services.AddScoped<CategoriaService>();
builder.Services.AddScoped<FormaPagamentoService>();
builder.Services.AddScoped<MovimentacaoService>();
builder.Services.AddScoped<ComprovanteService>();
builder.Services.AddScoped<DividaService>();
builder.Services.AddScoped<VeiculoService>();
builder.Services.AddScoped<ManutencaoService>();
builder.Services.AddScoped<RotaService>();
builder.Services.AddScoped<ViagemService>();
builder.Services.AddScoped<AbastecimentoService>();
builder.Services.AddScoped<IndicadoresLogisticosQuery>();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
