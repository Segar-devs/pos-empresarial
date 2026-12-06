using Pos.Domain.Users;

namespace Pos.UnitTests;

public class PinHasherTests
{
    [Fact]
    public void El_pin_correcto_verifica()
    {
        var (hash, salt) = PinHasher.Hash("1234");

        Assert.True(PinHasher.Verify("1234", hash, salt));
    }

    [Fact]
    public void Un_pin_incorrecto_no_verifica()
    {
        var (hash, salt) = PinHasher.Hash("1234");

        Assert.False(PinHasher.Verify("1235", hash, salt));
        Assert.False(PinHasher.Verify("", hash, salt));
        Assert.False(PinHasher.Verify("1234 ", hash, salt));
    }

    [Fact]
    public void El_mismo_pin_genera_hashes_distintos_por_la_sal()
    {
        var primero = PinHasher.Hash("1234");
        var segundo = PinHasher.Hash("1234");

        Assert.NotEqual(primero.Hash, segundo.Hash);
        Assert.NotEqual(primero.Salt, segundo.Salt);
    }

    [Fact]
    public void Un_hash_corrupto_no_revienta()
    {
        Assert.False(PinHasher.Verify("1234", "no-es-base64", "tampoco"));
        Assert.False(PinHasher.Verify("1234", "", ""));
    }

    [Theory]
    [InlineData("1234", true)]
    [InlineData("12345678", true)]
    [InlineData("123", false)]
    [InlineData("123456789", false)]
    [InlineData("12a4", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Reglas_del_pin(string? pin, bool valido)
    {
        Assert.Equal(valido, PinHasher.IsValidPin(pin));
    }
}
