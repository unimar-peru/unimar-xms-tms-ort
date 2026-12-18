using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using Unimar.Xms.Application.Pipeline;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>H-04: una redirección del tercero nunca reenvía el token ni las credenciales a otro host (el manejador real no las sigue).</summary>
public sealed class RedireccionesTest : IAsyncDisposable
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private readonly List<LoopbackServer> _servers = [];

    private LoopbackServer Start(Func<string, (int Status, string? Location)> respond)
    {
        var server = LoopbackServer.Start(respond);
        _servers.Add(server);
        return server;
    }

    // La API bajo /test-api y LO-01 en la raíz del mismo servidor de loopback, como el simulador.
    private static LogawareConnection Connect(LoopbackServer origin) =>
        Kit.Connect(Kit.Runtime(Kit.Options($"{origin.BaseUrl}/test-api", o => o.LoginUrl = $"{origin.BaseUrl}/lms-mobile/api/LoginWebAPI")));

    private static LogawareCommand Order(LogawareConnection connection) =>
        new(new LogawareCall(Kit.Adapter, Kit.Adapter, HttpMethod.Post, connection.Runtime.Routes.Api("/api/TransportOrder/TransportOrder-06")), Orders.Valid("SIM-REDIR-1"));

    [Theory]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.PermanentRedirect)]
    [InlineData(HttpStatusCode.Found)]
    public async Task Una_redireccion_de_ORT_06_no_reenvia_el_token_a_otro_host(HttpStatusCode redirect)
    {
        var elsewhere = Start(_ => (200, null));
        var origin = Start(_ => ((int)redirect, $"{elsewhere.BaseUrl}/robado"));
        using var connection = Connect(origin);

        var reply = await connection.Api.SendAsync(Order(connection), new ProviderSession("tok-no-debe-salir"), Cancel);

        reply.Kind.Should().NotBe(ReplyKind.Success);
        origin.Requests.Should().ContainSingle().Which.Should().StartWith("/test-api/api/TransportOrder/TransportOrder-06");
        elsewhere.Requests.Should().BeEmpty("el manejador no sigue redirecciones: el token no sale hacia otro host");
    }

    [Theory]
    [InlineData(HttpStatusCode.TemporaryRedirect)]
    [InlineData(HttpStatusCode.PermanentRedirect)]
    public async Task Una_redireccion_del_inicio_de_sesion_no_reenvia_usuario_ni_clave(HttpStatusCode redirect)
    {
        var elsewhere = Start(_ => (200, null));
        var origin = Start(_ => ((int)redirect, $"{elsewhere.BaseUrl}/robado"));
        using var connection = Connect(origin);

        var act = () => connection.Session.AcquireAsync(Cancel);

        await act.Should().ThrowAsync<Exception>();
        origin.Requests.Should().NotBeEmpty().And.OnlyContain(r => r.StartsWith("/lms-mobile/api/LoginWebAPI", StringComparison.Ordinal));
        elsewhere.Requests.Should().BeEmpty("usuario y clave de LO-01 no salen hacia otro host");
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var server in _servers)
        {
            await server.DisposeAsync();
        }
    }
}

/// <summary>Servidor HTTP mínimo en loopback que anota lo que recibe y responde lo que se le indique (estado y <c>Location</c>).</summary>
internal sealed class LoopbackServer : IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Task _loop;
    private readonly Func<string, (int Status, string? Location)> _respond;
    private readonly object _gate = new();
    private readonly List<string> _requests = [];

    private LoopbackServer(string baseUrl, Func<string, (int Status, string? Location)> respond)
    {
        BaseUrl = baseUrl;
        _respond = respond;
        _listener.Prefixes.Add(baseUrl + "/");
        _listener.Start();
        _loop = Task.Run(Serve);
    }

    public string BaseUrl { get; }

    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    public static LoopbackServer Start(Func<string, (int Status, string? Location)> respond)
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return new LoopbackServer($"http://127.0.0.1:{port}", respond);
    }

    private async Task Serve()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception error) when (error is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            using var reader = new StreamReader(context.Request.InputStream);
            var body = await reader.ReadToEndAsync();
            lock (_gate)
            {
                _requests.Add($"{context.Request.Url!.AbsolutePath} auth={context.Request.Headers["Authorization"]} body={body}");
            }

            var (status, location) = _respond(context.Request.Url!.AbsolutePath);
            context.Response.StatusCode = status;
            if (location is not null)
            {
                context.Response.Headers["Location"] = location;
            }

            context.Response.Close();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Close();
        await _loop;
    }
}
