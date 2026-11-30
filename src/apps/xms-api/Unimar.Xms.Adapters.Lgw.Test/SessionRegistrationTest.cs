using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Shells.Net.Sessions;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>D-049: la sesión de LO-01 de cada adaptador se registra en el contenedor con su código como nombre (G-018).</summary>
public sealed class SessionRegistrationTest
{
    private static readonly AdapterCode Other = AdapterCode.Parse("LGW-ORT-07");

    [Fact]
    public void Cada_adaptador_tiene_su_propia_sesion_con_su_codigo_como_nombre()
    {
        using var provider = new ServiceCollection()
            .AddLogawareSession(Kit.Adapter, Kit.Options("http://localhost"))
            .AddLogawareSession(Other, Kit.Options("http://localhost"))
            .BuildServiceProvider();
        var sessions = provider.GetRequiredService<ISessionTokenProviders>();

        sessions.Names.Should().BeEquivalentTo("LGW-ORT-06", "LGW-ORT-07");
        sessions.Get("LGW-ORT-06").Should().NotBeSameAs(sessions.Get("LGW-ORT-07"));
    }

    [Fact]
    public void Registrar_dos_veces_el_mismo_adaptador_no_duplica_la_sesion()
    {
        var services = new ServiceCollection()
            .AddLogawareSession(Kit.Adapter, Kit.Options("http://localhost"))
            .AddLogawareSession(Kit.Adapter, Kit.Options("http://localhost"));
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<ISessionTokenProviders>().Names.Should().Equal("LGW-ORT-06");
    }

    [Fact]
    public void Una_sesion_invalida_no_falla_al_registrar_sino_al_armar_la_conexion_encendida()
    {
        var options = Kit.Options("http://localhost", o => o.Session.RenewAfter = TimeSpan.Zero);
        var services = new ServiceCollection().AddLogawareSession(Kit.Adapter, options);
        using var provider = services.BuildServiceProvider();

        var act = () => LogawareConnection.Create(Kit.Runtime(options), provider);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Session:RenewAfter*");
    }

    [Fact]
    public async Task Un_adaptador_sin_conexion_armada_no_inicia_sesion()
    {
        using var provider = new ServiceCollection().AddLogawareSession(Kit.Adapter, Kit.Options("http://localhost")).BuildServiceProvider();

        var act = () => provider.GetRequiredService<ISessionTokenProviders>().Get("LGW-ORT-06").GetTokenAsync(Cancel);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*no hay una conexión*", "no se arma sola");
    }

    [Fact]
    public void Armar_dos_veces_el_mismo_adaptador_en_un_contenedor_falla()
    {
        var options = Kit.Options("http://localhost");
        using var provider = new ServiceCollection().AddLogawareSession(Kit.Adapter, options).BuildServiceProvider();
        using var first = LogawareConnection.Create(Kit.Runtime(options), provider);

        var act = () => LogawareConnection.Create(Kit.Runtime(options), provider);

        act.Should().Throw<InvalidOperationException>().WithMessage("*ya tiene una conexión*");
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
}
