using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SecretVault.Core.Contracts;
using SecretVault.Core.Cryptography;
using SecretVault.Core.Data;
using SecretVault.Core.Domain;
using SecretVault.Core.Options;
using SecretVault.Core.Services;
using SecretVault.Api.Endpoints;
using SecretVault.Api.Infrastructure;
using SecretVault.Api.OpenApi;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------- Observabilidade
// Serilog com saída JSON compacta e estruturada. Corpos de requisição NUNCA
// são registrados (o request logging padrão carrega apenas método, path,
// status e duração) — valores de segredos e tokens não vazam nos logs.
builder.Host.UseSerilog((context, _, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console(new CompactJsonFormatter()));

// ---------------------------------------------------------------- Configuração validada (fail-fast)
// Ordem: bind da seção "Vault" → fallback para as variáveis de ambiente
// SECRETVAULT_MASTER_KEY / SECRETVAULT_ROOT_TOKEN → validação no startup.
builder.Services.AddOptions<VaultOptions>()
    .Bind(builder.Configuration.GetSection(VaultOptions.SectionName))
    .Configure(options =>
    {
        options.MasterKeyBase64 ??= Environment.GetEnvironmentVariable("SECRETVAULT_MASTER_KEY");
        options.RootToken ??= Environment.GetEnvironmentVariable("SECRETVAULT_ROOT_TOKEN");
    })
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<VaultOptions>, VaultOptionsValidator>();

// ---------------------------------------------------------------- Domínio
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IMasterKeyRegistry, MasterKeyRegistry>();
builder.Services.AddVaultDatabase(builder.Configuration);
builder.Services.AddScoped<IProjectService, ProjectService>();
builder.Services.AddScoped<IDataKeyService, DataKeyService>();
builder.Services.AddScoped<ISecretService, SecretService>();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<IMasterKeyRotationService, MasterKeyRotationService>();
builder.Services.AddValidatorsFromAssemblyContaining<CreateProjectRequest>();
builder.Services.AddValidatorsFromAssemblyContaining<Program>(); // validadores do host (RotateMasterKeyRequestValidator)

// ---------------------------------------------------------------- Erros padronizados (RFC 7807)
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<SecretVaultExceptionHandler>();

// ---------------------------------------------------------------- OpenAPI / Swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(SwaggerSetup.Configure);

var app = builder.Build();

// ---------------------------------------------------------------- Pipeline
app.UseExceptionHandler();
app.UseSerilogRequestLogging();
// Interface web (wwwroot): pública e sem dados; tudo o que ela mostra vem da API, com token.
app.Use((context, next) =>
{
    var headers = context.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers["Referrer-Policy"] = "no-referrer";
    headers.XFrameOptions = "DENY";
    return next();
});
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = file =>
    {
        file.Context.Response.Headers.CacheControl = "no-cache";
        file.Context.Response.Headers.ContentSecurityPolicy =
            "default-src 'self'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    },
});
app.UseMiddleware<TokenAuthenticationMiddleware>();

// Migrations + provisionamento do token raiz (secreto via SECRETVAULT_ROOT_TOKEN).
await app.Services.InitializeVaultAsync();

app.MapHealthEndpoints();
app.MapProjectEndpoints();
app.MapSecretEndpoints();
app.MapTokenEndpoints();
app.MapAdminEndpoints();
app.MapAuditEndpoints();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("/swagger/v1/swagger.json", "SecretVault API v1"));
}

app.Run();

/// <summary>Exposto parcialmente para WebApplicationFactory nos testes de integração.</summary>
public partial class Program;
