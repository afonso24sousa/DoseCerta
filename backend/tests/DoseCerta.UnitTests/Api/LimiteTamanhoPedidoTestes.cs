// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using System.Text.Json;
using DoseCerta.Api.Erros;
using DoseCerta.Domain.Comum;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;

namespace DoseCerta.UnitTests.Api;

/// <summary>
/// Testes unitários do limite do tamanho dos pedidos (L-03): acima do limite do servidor a resposta é
/// <c>413 FICHEIRO_DEMASIADO_GRANDE</c>.
/// </summary>
public class LimiteTamanhoPedidoTestes
{
    /// <summary>
    /// Um pedido com <c>Content-Length</c> acima do limite é recusado com 413 antes de chegar ao endpoint.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task PedidoAcimaDoLimiteDa413SemChegarAoEndpoint()
    {
        var contexto = new DefaultHttpContext();
        contexto.Request.ContentLength = LimiteTamanhoPedido.TamanhoMaximoBytes + 1;
        contexto.Response.Body = new MemoryStream();
        var chegou = false;

        await LimiteTamanhoPedido.VerificarAsync(contexto, _ =>
        {
            chegou = true;
            return Task.CompletedTask;
        });

        Assert.False(chegou);
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, contexto.Response.StatusCode);
        contexto.Response.Body.Position = 0;
        using var json = await JsonDocument.ParseAsync(contexto.Response.Body);
        Assert.Equal(CodigosErro.FicheiroDemasiadoGrande, json.RootElement.GetProperty("codigo").GetString());
    }

    /// <summary>
    /// Um pedido no limite, ou sem <c>Content-Length</c>, segue para o endpoint.
    /// </summary>
    /// <param name="tamanho">Valor do <c>Content-Length</c>, ou nulo.</param>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Theory]
    [InlineData(LimiteTamanhoPedido.TamanhoMaximoBytes)]
    [InlineData(1024L)]
    [InlineData(null)]
    public async Task PedidoDentroDoLimiteSegue(long? tamanho)
    {
        var contexto = new DefaultHttpContext();
        contexto.Request.ContentLength = tamanho;
        var chegou = false;

        await LimiteTamanhoPedido.VerificarAsync(contexto, _ =>
        {
            chegou = true;
            return Task.CompletedTask;
        });

        Assert.True(chegou);
        Assert.Equal(StatusCodes.Status200OK, contexto.Response.StatusCode);
    }

    /// <summary>
    /// O corpo que excede o limite ao ser lido (pedido por blocos) dá 413; os outros pedidos mal formados continuam a dar 400.
    /// </summary>
    [Fact]
    public void ConverterPedidoDemasiadoGrandeDa413()
    {
        var (estado, corpo) = FiltroDeErros.Converter(
            new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge));
        var (estadoMalFormado, corpoMalFormado) = FiltroDeErros.Converter(new BadHttpRequestException("mal formado"));

        Assert.Equal(StatusCodes.Status413PayloadTooLarge, estado);
        Assert.Equal(CodigosErro.FicheiroDemasiadoGrande, corpo.Codigo);
        Assert.Equal(StatusCodes.Status400BadRequest, estadoMalFormado);
        Assert.Equal(CodigosErro.ValidacaoInvalida, corpoMalFormado.Codigo);
    }

    /// <summary>
    /// Se a leitura do corpo JSON falhar por exceder o limite, a resposta é 413 e não 400 no campo <c>corpo</c>.
    /// </summary>
    [Fact]
    public void RespostaValidacaoComCorpoDemasiadoGrandeDa413()
    {
        var estado = new ModelStateDictionary();
        estado.AddModelError(
            string.Empty,
            new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge),
            new EmptyModelMetadataProvider().GetMetadataForType(typeof(object)));
        var contexto = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor(), estado);

        var resultado = Assert.IsType<ObjectResult>(RespostaValidacaoModelo.Criar(contexto));

        Assert.Equal(StatusCodes.Status413PayloadTooLarge, resultado.StatusCode);
        Assert.Equal(CodigosErro.FicheiroDemasiadoGrande, Assert.IsType<ProblemaApi>(resultado.Value).Codigo);
    }

    /// <summary>
    /// D1 (I085): no multipart enviado por blocos, a exceção do Kestrel chega ao estado do modelo embrulhada numa
    /// <see cref="ValueProviderException"/>; a resposta continua a ser 413.
    /// </summary>
    [Fact]
    public void RespostaValidacaoComCorpoDemasiadoGrandeEmbrulhadoDa413()
    {
        var estado = new ModelStateDictionary();
        estado.AddModelError(
            string.Empty,
            new ValueProviderException(
                "Failed to read the request form. Request body too large.",
                new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge)),
            new EmptyModelMetadataProvider().GetMetadataForType(typeof(object)));
        var contexto = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor(), estado);

        var resultado = Assert.IsType<ObjectResult>(RespostaValidacaoModelo.Criar(contexto));

        Assert.Equal(StatusCodes.Status413PayloadTooLarge, resultado.StatusCode);
        Assert.Equal(CodigosErro.FicheiroDemasiadoGrande, Assert.IsType<ProblemaApi>(resultado.Value).Codigo);
    }

    /// <summary>
    /// D1 (I085): a exceção de 413 é reconhecida em qualquer nível da cadeia de exceções internas, e outras não.
    /// </summary>
    [Fact]
    public void EPedidoDemasiadoGrandePercorreExcecoesInternas()
    {
        var kestrel = new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge);

        Assert.True(LimiteTamanhoPedido.EPedidoDemasiadoGrande(
            new InvalidOperationException("externa", new ValueProviderException("form", kestrel))));
        Assert.False(LimiteTamanhoPedido.EPedidoDemasiadoGrande(
            new ValueProviderException("form", new BadHttpRequestException("Bad request.", StatusCodes.Status400BadRequest))));
        Assert.False(LimiteTamanhoPedido.EPedidoDemasiadoGrande(null));
    }
}
