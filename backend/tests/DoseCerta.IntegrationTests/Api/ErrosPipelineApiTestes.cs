// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using System.Net;
using System.Net.Http.Json;
using System.Text;
using DoseCerta.Application.Repositorios;
using DoseCerta.IntegrationTests.Suporte;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace DoseCerta.IntegrationTests.Api;

/// <summary>
/// Testes de integração do corpo comum de erro nos casos que o pipeline resolve antes de um controlador (404, 405, 415) e no
/// conflito de versão (409), com a API completa (I082, RNF-028, RNF-044).
/// </summary>
[Collection(ColecaoApi.Nome)]
public class ErrosPipelineApiTestes
{
    private readonly FabricaApi fabrica;

    /// <summary>
    /// Initializes a new instance of the <see cref="ErrosPipelineApiTestes"/> class.
    /// </summary>
    /// <param name="fabrica">Fábrica da API partilhada.</param>
    public ErrosPipelineApiTestes(FabricaApi fabrica)
    {
        this.fabrica = fabrica;
    }

    /// <summary>
    /// Um caminho que não existe devolve 404 com o corpo comum.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task RotaInexistenteDevolve404ComCorpoComum()
    {
        var sessao = await ClienteApi.NovoUtilizadorAutenticadoAsync(this.fabrica);
        using var cliente = sessao.Cliente;

        using var resposta = await cliente.GetAsync("api/v1/nao-existe");

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
        Assert.Equal("RECURSO_NAO_ENCONTRADO", await ClienteApi.CodigoErroAsync(resposta));
    }

    /// <summary>
    /// Um identificador que não é GUID não casa com nenhuma rota e devolve 404 com o corpo comum.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task IdentificadorNaoGuidDevolve404ComCorpoComum()
    {
        var sessao = await ClienteApi.NovoUtilizadorAutenticadoAsync(this.fabrica);
        using var cliente = sessao.Cliente;

        using var resposta = await cliente.GetAsync("api/v1/fichas/abc");

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
        Assert.Equal("RECURSO_NAO_ENCONTRADO", await ClienteApi.CodigoErroAsync(resposta));
    }

    /// <summary>
    /// Um método HTTP que o caminho não suporta devolve 405 com o corpo comum.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task MetodoNaoSuportadoDevolve405ComCorpoComum()
    {
        var sessao = await ClienteApi.NovoUtilizadorAutenticadoAsync(this.fabrica);
        using var cliente = sessao.Cliente;

        using var resposta = await cliente.PatchAsync("api/v1/fichas", JsonContent.Create(new { }));

        Assert.Equal(HttpStatusCode.MethodNotAllowed, resposta.StatusCode);
        Assert.Equal("METODO_NAO_PERMITIDO", await ClienteApi.CodigoErroAsync(resposta));
    }

    /// <summary>
    /// Um <c>Content-Type</c> que o caminho não aceita devolve 415 com o corpo comum, num caminho autenticado e noutro público.
    /// </summary>
    /// <param name="caminho">Caminho do pedido.</param>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Theory]
    [InlineData("api/v1/fichas")]
    [InlineData("api/v1/auth/login")]
    public async Task TipoDeConteudoNaoAceiteDevolve415ComCorpoComum(string caminho)
    {
        var sessao = await ClienteApi.NovoUtilizadorAutenticadoAsync(this.fabrica);
        using var cliente = sessao.Cliente;
        using var conteudo = new StringContent("<x/>", Encoding.UTF8, "application/xml");

        using var resposta = await cliente.PostAsync(caminho, conteudo);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, resposta.StatusCode);
        Assert.Equal("TIPO_DE_CONTEUDO_NAO_SUPORTADO", await ClienteApi.CodigoErroAsync(resposta));
        Assert.Equal("application/json", resposta.Content.Headers.ContentType?.MediaType);
    }

    /// <summary>
    /// Uma gravação concorrente devolve 409 com o código <c>CONFLITO_DE_VERSAO</c> e sem o detalhe interno da exceção.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task ConflitoDeVersaoDevolve409SemDetalheInterno()
    {
        var principal = await ClienteApi.NovoUtilizadorAutenticadoAsync(this.fabrica);
        using var clientePrincipal = principal.Cliente;
        var fichaId = await ClienteFichas.CriarFichaAsync(principal.Cliente);
        await using var fabricaComConflito = this.fabrica.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddScoped<IOcorrenciaRepositorio, OcorrenciaRepositorioComConflito>()));
        using var cliente = fabricaComConflito.CreateClient();
        cliente.DefaultRequestHeaders.Authorization = principal.Cliente.DefaultRequestHeaders.Authorization;

        using var resposta = await cliente.PostAsJsonAsync(
            $"api/v1/fichas/{fichaId}/ocorrencias",
            new { descricao = "Queda.", ocorridaEm = "2026-10-07T15:05:00+01:00" });

        Assert.Equal(HttpStatusCode.Conflict, resposta.StatusCode);
        Assert.Equal("CONFLITO_DE_VERSAO", await ClienteApi.CodigoErroAsync(resposta));
        var texto = await resposta.Content.ReadAsStringAsync();
        Assert.DoesNotContain(OcorrenciaRepositorioComConflito.DetalheInterno, texto, StringComparison.Ordinal);
    }
}
