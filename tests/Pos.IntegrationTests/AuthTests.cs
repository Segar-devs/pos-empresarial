using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Users;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Users;
using Pos.LocalAgent.Auth;

namespace Pos.IntegrationTests;

/// <summary>Reloj controlable para probar caducidad y bloqueo sin esperar.</summary>
public sealed class TestClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan span) => Now += span;
}

public sealed class AuthTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly LocalDbContext _db;
    private readonly TestClock _clock = new();
    private readonly SessionStore _sessions;
    private readonly AuthService _auth;

    public AuthTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<LocalDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new LocalDbContext(options);
        _db.Database.EnsureCreated();
        UserSeeder.SeedIfEmptyAsync(_db).GetAwaiter().GetResult();

        _sessions = new SessionStore(_clock);
        _auth = new AuthService(_db, _sessions);
    }

    [Fact]
    public async Task Los_usuarios_sembrados_tienen_sus_roles()
    {
        var users = await _auth.ListUsersAsync(CancellationToken.None);

        Assert.Equal(3, users.Count);
        Assert.Contains(users, x => x.Name == "Dueño" && x.Role == nameof(UserRole.Owner));
        Assert.Contains(users, x => x.Name == "Ana" && x.Role == nameof(UserRole.Cashier));
    }

    [Fact]
    public async Task El_login_con_pin_correcto_abre_sesion()
    {
        var ana = await BuscarAsync("Ana");

        var outcome = await _auth.LoginAsync(ana.Id, "1234", CancellationToken.None);

        Assert.True(outcome.Success);
        Assert.NotNull(outcome.Session);
        Assert.Equal("Ana", outcome.Session!.Name);
        Assert.Equal(UserRole.Cashier, outcome.Session.Role);
        Assert.False(string.IsNullOrWhiteSpace(outcome.Session.Token));
    }

    [Fact]
    public async Task Un_pin_incorrecto_no_abre_sesion()
    {
        var ana = await BuscarAsync("Ana");

        var outcome = await _auth.LoginAsync(ana.Id, "9999", CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Equal("pin_incorrecto", outcome.Error);
        Assert.Null(outcome.Session);
    }

    [Fact]
    public async Task Cinco_intentos_bloquean_la_cuenta_y_el_bloqueo_expira()
    {
        var ana = await BuscarAsync("Ana");

        for (var i = 0; i < 4; i++)
        {
            var fallo = await _auth.LoginAsync(ana.Id, "0000", CancellationToken.None);
            Assert.Equal("pin_incorrecto", fallo.Error);
        }

        var quinto = await _auth.LoginAsync(ana.Id, "0000", CancellationToken.None);
        Assert.Equal("bloqueado", quinto.Error);

        // Ni siquiera el PIN correcto entra durante el bloqueo.
        var bloqueado = await _auth.LoginAsync(ana.Id, "1234", CancellationToken.None);
        Assert.Equal("bloqueado", bloqueado.Error);

        _clock.Advance(TimeSpan.FromMinutes(1.1));

        var despues = await _auth.LoginAsync(ana.Id, "1234", CancellationToken.None);
        Assert.True(despues.Success);
    }

    [Fact]
    public async Task La_sesion_caduca_por_inactividad()
    {
        var ana = await BuscarAsync("Ana");
        var outcome = await _auth.LoginAsync(ana.Id, "1234", CancellationToken.None);

        _clock.Advance(TimeSpan.FromMinutes(16));

        Assert.Null(_sessions.Validate(outcome.Session!.Token));
    }

    [Fact]
    public async Task La_sesion_se_desliza_con_cada_uso()
    {
        var ana = await BuscarAsync("Ana");
        var outcome = await _auth.LoginAsync(ana.Id, "1234", CancellationToken.None);

        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.NotNull(_sessions.Validate(outcome.Session!.Token));

        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.NotNull(_sessions.Validate(outcome.Session.Token));

        _clock.Advance(TimeSpan.FromMinutes(16));
        Assert.Null(_sessions.Validate(outcome.Session.Token));
    }

    [Fact]
    public async Task El_logout_invalida_la_sesion()
    {
        var ana = await BuscarAsync("Ana");
        var outcome = await _auth.LoginAsync(ana.Id, "1234", CancellationToken.None);

        _sessions.Logout(outcome.Session!.Token);

        Assert.Null(_sessions.Validate(outcome.Session.Token));
    }

    [Fact]
    public async Task Un_usuario_inexistente_no_abre_sesion()
    {
        var outcome = await _auth.LoginAsync(Guid.CreateVersion7(), "1234", CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Equal("usuario_no_encontrado", outcome.Error);
    }

    private async Task<User> BuscarAsync(string name) =>
        await _db.Users.SingleAsync(x => x.Name == name);

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
