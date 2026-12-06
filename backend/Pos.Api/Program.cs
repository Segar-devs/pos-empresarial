using Microsoft.EntityFrameworkCore;
using Pos.Infrastructure.Postgres.Persistence;
using Pos.Infrastructure.Postgres.Sync;

var builder = WebApplication.CreateBuilder(args);

// La cadena de conexión nunca se escribe en el repositorio: variable de entorno primero.
var connectionString =
    Environment.GetEnvironmentVariable("POS_CENTRAL_DB")
    ?? builder.Configuration.GetConnectionString("Central")
    ?? throw new InvalidOperationException(
        "Falta la cadena de conexión. Definir la variable POS_CENTRAL_DB o ConnectionStrings:Central.");

builder.Services.AddDbContext<CentralDbContext>(options =>
    options.UseNpgsql(connectionString, npgsql =>
        npgsql.MigrationsAssembly(typeof(CentralDbContext).Assembly.FullName)));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<SyncPushService>();
builder.Services.AddScoped<SyncPullService>();

builder.Services.AddControllers().AddJsonOptions(json =>
    json.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

builder.Services.ConfigureHttpJsonOptions(json =>
    json.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Diagnóstico que el operador puede consultar sin abrir un cliente SQL.
app.MapGet("/health", async (CentralDbContext db, CancellationToken cancellationToken) =>
{
    var canConnect = await db.Database.CanConnectAsync(cancellationToken);

    return canConnect
        ? Results.Ok(new { status = "ok", database = "up", utc = DateTimeOffset.UtcNow })
        : Results.Problem("Base de datos inaccesible", statusCode: StatusCodes.Status503ServiceUnavailable);
});

// Sin UseHttpsRedirection: en la LAN el servidor central atiende por HTTP y la redirección
// rompería a los agentes. En producción el TLS lo termina el proxy o el certificado del host.
app.MapControllers();

app.Run();
