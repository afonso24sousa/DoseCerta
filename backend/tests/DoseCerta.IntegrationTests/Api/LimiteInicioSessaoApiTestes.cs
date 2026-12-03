// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using System.Net;
using System.Net.Http.Json;
using DoseCerta.IntegrationTests.Suporte;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace DoseCerta.IntegrationTests.Api;

/// <summary>
/// Testes de integração do limite de pedidos de início de sessão (OP-02, I080).
/// </summary>
[Collection(ColecaoApi.Nome)]
public class LimiteInicioSessaoApiTestes
{
    private const int Maximo = 3;

    private readonly FabricaApi fabrica;

    /// <summary>
    /// Initializes a new instance of the <see cref="LimiteInicioSessaoApiTestes"/> class.
    /// </summary>
    /// <param name="fabrica">Fábrica da API partilhada.</param>
    public LimiteInicioSessaoApiTestes(FabricaApi fabrica)
    {
        this.fabrica = fabrica;
    }

    /// <summary>
    /// Acima do limite, a OP-02 responde 429 com o corpo comum, o código do catálogo e o cabeçalho Retry-After.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task AcimaDoLimiteResponde429ComRetryAfter()
    {
        using var api = this.ApiComLimite(Maximo, 60);
        using var cliente = api.CreateClient();
        var email = DadosTeste.EmailUnico("limite");

        for (var i = 0; i < Maximo; i++)
        {
            using var falhada = await cliente.PostAsJsonAsync("api/v1/auth/login", new { email, palavraPasse = "Errada123" });
            Assert.Equal(HttpStatusCode.Unauthorized, falhada.StatusCode);
        }

        using var recusada = await cliente.PostAsJsonAsync("api/v1/auth/login", new { email, palavraPasse = "Errada123" });

        Assert.Equal(HttpStatusCode.TooManyRequests, recusada.StatusCode);
        Assert.Equal("DEMASIADAS_TENTATIVAS", await ClienteApi.CodigoErroAsync(recusada));
        Assert.True(int.Parse(recusada.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture) > 0);
        var corpo = await recusada.Content.ReadAsStringAsync();
        Assert.DoesNotContain(email, corpo, StringComparison.Ordinal);
    }

    /// <summary>
    /// O limite aplica-se só à OP-02: as restantes operações continuam a responder, mesmo com o limite esgotado.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task LimiteAplicaSeSoAOp02()
    {
        using var api = this.ApiComLimite(1, 60);
        using var cliente = api.CreateClient();
        using var primeira = await cliente.PostAsJsonAsync("api/v1/auth/login", new { email = "x@exemplo.pt", palavraPasse = "Errada123" });
        using var segunda = await cliente.PostAsJsonAsync("api/v1/auth/login", new { email = "x@exemplo.pt", palavraPasse = "Errada123" });
        Assert.Equal(HttpStatusCode.TooManyRequests, segunda.StatusCode);

        using var registo = await cliente.PostAsJsonAsync(
            "api/v1/auth/registo",
            new { nome = "Pessoa Fictícia", email = DadosTeste.EmailUnico(), palavraPasse = ClienteApi.PalavraPasse });

        Assert.Equal(HttpStatusCode.Created, registo.StatusCode);
    }

    /// <summary>
    /// Esgotar o limite de uma conta não afeta outra conta, nem os inícios de sessão certos, a partir da mesma origem.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task LimiteNaoAfetaOutrasContasNemInicioDeSessaoCerto()
    {
        using var api = this.ApiComLimite(2, 60);
        using var cliente = api.CreateClient();
        var (emailA, _) = await ClienteApi.CriarContaAsync(cliente);
        var (emailB, _) = await ClienteApi.CriarContaAsync(cliente);

        for (var i = 0; i < 2; i++)
        {
            using var falhada = await cliente.PostAsJsonAsync("api/v1/auth/login", new { email = emailA, palavraPasse = "Errada123" });
            Assert.Equal(HttpStatusCode.Unauthorized, falhada.StatusCode);
        }

        using var bloqueadaA = await cliente.PostAsJsonAsync("api/v1/auth/login", new { email = emailA.ToUpperInvariant(), palavraPasse = "Errada123" });
        Assert.Equal(HttpStatusCode.TooManyRequests, bloqueadaA.StatusCode);

        for (var i = 0; i < 4; i++)
        {
            using var certaB = await cliente.PostAsJsonAsync("api/v1/auth/login", new { email = emailB, palavraPasse = ClienteApi.PalavraPasse });
            Assert.Equal(HttpStatusCode.OK, certaB.StatusCode);
        }

        using var falhadaB = await cliente.PostAsJsonAsync("api/v1/auth/login", new { email = emailB, palavraPasse = "Errada123" });
        Assert.Equal(HttpStatusCode.Unauthorized, falhadaB.StatusCode);
    }

    /// <summary>
    /// Pedidos em paralelo com o mesmo IP e e-mail não contornam o limite: no máximo <c>MaximoTentativas</c> respostas 401.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task PedidosEmParaleloNaoContornamOLimite()
    {
        using var api = this.ApiComLimite(Maximo, 60);
        using var cliente = api.CreateClient();
        var (email, _) = await ClienteApi.CriarContaAsync(cliente);

        var respostas = await Task.WhenAll(Enumerable.Range(0, 30).Select(async _ =>
        {
            using var resposta = await cliente.PostAsJsonAsync("api/v1/auth/login", new { email, palavraPasse = "Errada123" });
            return resposta.StatusCode;
        }));

        Assert.True(respostas.Count(c => c == HttpStatusCode.Unauthorized) <= Maximo);
        Assert.Equal(30, respostas.Count(c => c is HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests));
        Assert.True(respostas.Count(c => c == HttpStatusCode.TooManyRequests) >= 30 - Maximo);
    }

    /// <summary>
    /// Passada a janela, o início de sessão com credenciais válidas volta a funcionar.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task PassadaAJanelaVoltaAFuncionar()
    {
        using var api = this.ApiComLimite(1, 2);
        using var cliente = api.CreateClient();
        var (email, _) = await ClienteApi.CriarContaAsync(cliente);
        using var errada = await cliente.PostAsJsonAsync("api/v1/auth/login", new { email, palavraPasse = "Errada123" });
        using var bloqueada = await cliente.PostAsJsonAsync("api/v1/auth/login", new { email, palavraPasse = ClienteApi.PalavraPasse });
        Assert.Equal(HttpStatusCode.TooManyRequests, bloqueada.StatusCode);

        await Task.Delay(TimeSpan.FromSeconds(2.5));
        using var certa = await cliente.PostAsJsonAsync("api/v1/auth/login", new { email, palavraPasse = ClienteApi.PalavraPasse });

        Assert.Equal(HttpStatusCode.OK, certa.StatusCode);
    }

    private WebApplicationFactoryAjustada ApiComLimite(int maximo, int janelaSegundos)
    {
        return new WebApplicationFactoryAjustada(this.fabrica, maximo, janelaSegundos);
    }

    private sealed class WebApplicationFactoryAjustada : IDisposable
    {
        private readonly Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<DoseCerta.Api.Arranque.PontoEntradaApi> fabrica;

        public WebApplicationFactoryAjustada(FabricaApi origem, int maximo, int janelaSegundos)
        {
            this.fabrica = origem.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LimiteInicioSessao:MaximoTentativas"] = maximo.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["LimiteInicioSessao:JanelaSegundos"] = janelaSegundos.ToString(System.Globalization.CultureInfo.InvariantCulture),
            })));
        }

        public HttpClient CreateClient()
        {
            return this.fabrica.CreateClient();
        }

        public void Dispose()
        {
            this.fabrica.Dispose();
        }
    }
}
