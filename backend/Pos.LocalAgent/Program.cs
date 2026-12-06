using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Pos.Infrastructure.Sqlite;
using Pos.Infrastructure.Sqlite.Cash;
using Pos.Infrastructure.Sqlite.Catalog;
using Pos.Infrastructure.Sqlite.Payments;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Rates;
using Pos.Infrastructure.Sqlite.Reports;
using Pos.Infrastructure.Sqlite.Sales;
using Pos.Infrastructure.Sqlite.Settings;
using Pos.Infrastructure.Sqlite.Users;
using Pos.LocalAgent;
using Pos.LocalAgent.Auth;
using Pos.LocalAgent.Rates;
using Pos.LocalAgent.Security;
using Pos.LocalAgent.Sync;

var builder = WebApplication.CreateBuilder(args);

var options = builder.Configuration.GetSection(AgentOptions.Section).Get<AgentOptions>()
              ?? new AgentOptions();

options.Token = AgentToken.Resolve(options.Token);

// Solo loopback: la API local no se expone a la red de la tienda.
builder.WebHost.UseUrls(options.ListenUrl);

builder.Services.AddSingleton(options);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<AgentRuntimeState>();
builder.Services.AddSingleton<SessionStore>();
builder.Services.AddScoped<AuthService>();
var databasePath = Path.GetFullPath(options.DatabasePath);
var directory = Path.GetDirectoryName(databasePath);
if (!string.IsNullOrEmpty(directory))
{
    Directory.CreateDirectory(directory);
}

builder.Services.AddDbContext<LocalDbContext>(db => db.UseLocalSqlite(databasePath));

builder.Services.AddScoped<SaleRecorder>();
builder.Services.AddScoped<ReturnService>();
builder.Services.AddScoped<SalesQueryService>();
builder.Services.AddScoped<CashService>();
builder.Services.AddScoped<CartService>();
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<CatalogAdminService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<OutboxSyncService>();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<SetupService>();
builder.Services.AddScoped<UsersService>();

// Tasas del BCV: se leen del sitio oficial, se versionan y se consultan en segundo plano.
builder.Services.AddScoped<RateSyncService>();
builder.Services.AddSingleton(new RateSyncPolicy(options.Bcv.Enabled, options.Bcv.IntervalMinutes));

var bcvUrl = options.Bcv.Url.EndsWith('/') ? options.Bcv.Url : $"{options.Bcv.Url}/";

builder.Services.AddHttpClient<IBcvRateSource, BcvSiteClient>(client =>
{
    client.BaseAddress = new Uri(bcvUrl);
    client.Timeout = TimeSpan.FromSeconds(Math.Clamp(options.Bcv.TimeoutSeconds, 5, 120));
});

builder.Services.AddHostedService<RateSyncWorker>();

// Impresora y báscula: se configuran por `Agent:Printer` y `Agent:Scale`. Sin dispositivos, el POS
// sigue vendiendo; la impresora puede apuntar a un archivo para probar el flujo.
builder.Services.AddSingleton(options.Printer);
builder.Services.AddSingleton(options.Scale);
builder.Services.AddSingleton<Pos.Hardware.Printing.PrinterService>();
builder.Services.AddSingleton<Pos.Hardware.Scale.ScaleService>();

builder.Services.AddScoped<TicketService>();

builder.Services.AddHttpClient<ICentralApiClient, CentralApiClient>(client =>
{
    client.BaseAddress = new Uri(options.CentralUrl);
    client.Timeout = TimeSpan.FromSeconds(5);
})
.AddHttpMessageHandler<ChaosHandler>();

builder.Services.AddTransient<ChaosHandler>();

builder.Services.AddHostedService<OutboxSyncWorker>();

// Los enums viajan como texto ("VES", "Completed"): el cliente no debe conocer su posición.
builder.Services.AddControllers().AddJsonOptions(json =>
    json.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.ConfigureHttpJsonOptions(json =>
    json.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<LocalDbContext>();
    await db.Database.MigrateAsync();

    // Los medios de pago y los impuestos son configuración, no demo: sin efectivo no se cobra y
    // sin impuestos no se puede dar de alta un producto.
    await PaymentMethodSeeder.SeedIfEmptyAsync(db);
    await TaxRateSeeder.SeedIfEmptyAsync(db);

    if (options.SeedDemoData)
    {
        // Datos de demostración para desarrollo y pruebas. En una instalación real el asistente
        // de primer arranque crea el negocio, las tasas y el administrador.
        await CatalogSeeder.SeedIfEmptyAsync(db);
        await UserSeeder.SeedIfEmptyAsync(db);
        await SettingsSeeder.SeedIfEmptyAsync(db);
    }

    // Al arrancar se reintenta de inmediato lo que quedó en espera: el backoff anterior era
    // del proceso viejo, no de éste. Si el problema persiste, se vuelve a espaciar solo.
    await db.Database.ExecuteSqlRawAsync(
        "UPDATE outbox_event SET NextAttemptAt = NULL WHERE Status = 'Pending'");
}

app.Logger.LogInformation(
    "POS Agent {TerminalId} ({Name}) — base {Database} — central {Central}",
    options.TerminalId,
    options.Name,
    databasePath,
    options.CentralUrl);

app.Logger.LogInformation("Token del agente en {Path}", AgentToken.TokenPath);

app.UseMiddleware<AgentTokenMiddleware>();
app.UseMiddleware<SessionMiddleware>();
app.MapControllers();

app.Run();
