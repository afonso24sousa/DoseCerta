// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using System.Net;
using System.Net.Http.Headers;
using DoseCerta.IntegrationTests.Suporte;
using Microsoft.EntityFrameworkCore;

namespace DoseCerta.IntegrationTests.Api;

/// <summary>
/// Testes de integração do limite do tamanho dos pedidos (L-03): acima de 30 000 000 bytes a resposta é
/// <c>413 FICHEIRO_DEMASIADO_GRANDE</c> em JSON e em multipart, sem gravar nada.
/// </summary>
[Collection(ColecaoApi.Nome)]
public class LimiteTamanhoPedidoApiTestes
{
    private const int AcimaDoLimite = 30_000_001;

    private readonly FabricaApi fabrica;

    /// <summary>
    /// Initializes a new instance of the <see cref="LimiteTamanhoPedidoApiTestes"/> class.
    /// </summary>
    /// <param name="fabrica">Fábrica da API partilhada.</param>
    public LimiteTamanhoPedidoApiTestes(FabricaApi fabrica)
    {
        this.fabrica = fabrica;
    }

    /// <summary>
    /// OP-09 em JSON com mais de 30 000 000 bytes: 413 FICHEIRO_DEMASIADO_GRANDE e a ficha não é criada.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task CriarFichaComCorpoJsonAcimaDoLimiteDa413()
    {
        var contaCliente = await ClienteApi.NovoUtilizadorAutenticadoAsync(this.fabrica);
        using var cliente = contaCliente.Cliente;
        var id = contaCliente.Id;
        using var conteudo = new ByteArrayContent(new byte[AcimaDoLimite]);
        conteudo.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using var resposta = await cliente.PostAsync("api/v1/fichas", conteudo);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, resposta.StatusCode);
        Assert.Equal("FICHEIRO_DEMASIADO_GRANDE", await ClienteApi.CodigoErroAsync(resposta));
        Assert.Equal(0, await this.fabrica.ComContextoAsync(c => c.Fichas.CountAsync(f => f.CriadaPorId == id)));
    }

    /// <summary>
    /// OP-09 em multipart com um documento que faz o pedido passar os 30 000 000 bytes: 413 FICHEIRO_DEMASIADO_GRANDE.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task CriarFichaComDocumentoAcimaDoLimiteDa413()
    {
        var contaCliente = await ClienteApi.NovoUtilizadorAutenticadoAsync(this.fabrica);
        using var cliente = contaCliente.Cliente;
        var grande = new byte[AcimaDoLimite];
        ClienteFichas.Pdf.CopyTo(grande, 0);
        using var formulario = ClienteFichas.Multipart(ClienteFichas.PedidoTerceiro(), (grande, "grande.pdf", "ReceitaMedica"));

        using var resposta = await cliente.PostAsync("api/v1/fichas", formulario);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, resposta.StatusCode);
        Assert.Equal("FICHEIRO_DEMASIADO_GRANDE", await ClienteApi.CodigoErroAsync(resposta));
    }

    /// <summary>
    /// OP-15 com um documento de mais de 30 000 000 bytes: 413 FICHEIRO_DEMASIADO_GRANDE (antes dava 400 VALIDACAO_INVALIDA).
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task CarregarDocumentoAcimaDoLimiteDa413()
    {
        var contaCliente = await ClienteApi.NovoUtilizadorAutenticadoAsync(this.fabrica);
        using var cliente = contaCliente.Cliente;
        var fichaId = await ClienteFichas.CriarFichaAsync(cliente);
        var grande = new byte[AcimaDoLimite];
        ClienteFichas.Pdf.CopyTo(grande, 0);
        using var formulario = ClienteFichas.Carregamento(grande, "grande.pdf");

        using var resposta = await cliente.PostAsync($"api/v1/fichas/{fichaId}/documentos", formulario);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, resposta.StatusCode);
        Assert.Equal("FICHEIRO_DEMASIADO_GRANDE", await ClienteApi.CodigoErroAsync(resposta));
        Assert.Equal(0, await this.fabrica.ComContextoAsync(c => c.Documentos.CountAsync(d => d.FichaId == fichaId)));
    }
}
