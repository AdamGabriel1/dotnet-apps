using Dapper;
using DocIndexPipeline.Extraction;
using DocIndexPipeline.Features;
using DocIndexPipeline.Infrastructure.Correlation;
using DocIndexPipeline.Infrastructure.Database;
using DocIndexPipeline.Infrastructure.Hashing;
using DocIndexPipeline.Infrastructure.Queue;
using DocIndexPipeline.Infrastructure.Storage;
using DocIndexPipeline.Options;
using DocIndexPipeline.Processing;
using DocIndexPipeline.Services;
using DocIndexPipeline.Validation;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((ctx, lc) => lc
    .ReadFrom.Configuration(ctx.Configuration)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", "DocIndexPipeline"));

builder.Services.AddOptions<IngestOptions>()
    .Bind(builder.Configuration.GetSection(IngestOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

var cs = builder.Configuration.GetConnectionString("Default")
         ?? throw new InvalidOperationException("ConnectionStrings:Default não configurada.");

builder.Services.AddSingleton<ISqliteConnectionFactory>(_ => new SqliteConnectionFactory(cs));
builder.Services.AddOptions<GopulseOptions>()
    .Bind(builder.Configuration.GetSection(GopulseOptions.SectionName))
    .Validate(o => o.IsValid(), "Gopulse:Url exige Gopulse:CallbackUrl (http ou https) e Gopulse:Secret com 16+ caracteres.")
    .ValidateOnStart();
builder.Services.AddHttpClient<GopulseJobQueue>(c => c.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddSingleton<ChannelJobQueue>();
builder.Services.AddSingleton<IJobQueue>(sp =>
    sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<GopulseOptions>>().Value.Enabled
        ? sp.GetRequiredService<GopulseJobQueue>()
        : sp.GetRequiredService<ChannelJobQueue>());
builder.Services.AddHostedService<DocumentProcessor>();

builder.Services.AddSingleton<Sha256HashCalculator>();
builder.Services.AddSingleton<FileStorage>(sp =>
{
    var opts = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<IngestOptions>>().Value;
    return new FileStorage(Path.GetFullPath(opts.StoragePath));
});

builder.Services.AddSingleton<ITextExtractor, PdfTextExtractor>();
builder.Services.AddSingleton<ITextExtractor, DocxTextExtractor>();
builder.Services.AddSingleton<ITextExtractor, CsvTextExtractor>();
builder.Services.AddSingleton<TextExtractorFactory>();

builder.Services.AddScoped<IngestionService>();
builder.Services.AddScoped<DocumentProcessingService>();
builder.Services.AddScoped<StatusService>();
builder.Services.AddScoped<SearchService>();
builder.Services.AddScoped<ExportService>();

builder.Services.Configure<PortalOptions>(o =>
{
    var c = builder.Configuration;
    (o.VaultPath, o.WatchDir, o.GosearchUrl) = (c["MDFORGE_VAULT_PATH"], c["PORTAL_WATCH_DIR"], c["GOSEARCH_URL"]);
    if (c["MDFORGE_BIN"] is { Length: > 0 } bin) o.MdforgeBin = bin;
});
// Sem proxy: o gosearch-fts é sempre local.
builder.Services.AddHttpClient("gosearch", c => c.Timeout = TimeSpan.FromMinutes(2))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseProxy = false });
builder.Services.AddSingleton<VaultService>();
builder.Services.AddScoped<PortalService>();
builder.Services.AddHostedService<WatchFolderService>();

builder.Services.AddValidators();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseSerilogRequestLogging();

// Interface web (wwwroot).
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

app.MapOpenApi();          // /openapi/v1.json
app.MapScalarApiReference(); // UI em /scalar

await DbInitializer.InitializeAsync(app);

app.MapGet("/healthz", () => Results.Ok(new { status = "Healthy" }));
app.MapGet("/readyz", async (ISqliteConnectionFactory f) =>
{
    try
    {
        using var con = f.Create();
        con.Open();
        await con.ExecuteScalarAsync<int>("SELECT 1");
        return Results.Ok(new { status = "Ready" });
    }
    catch
    {
        return Results.StatusCode(503);
    }
});

app.MapIngestEndpoints();
app.MapStatusEndpoints();
app.MapJobEndpoints();
app.MapSearchEndpoints();
app.MapVersionEndpoints();
app.MapExportEndpoints();
app.MapPortalEndpoints();

app.Run();

public partial class Program { }
