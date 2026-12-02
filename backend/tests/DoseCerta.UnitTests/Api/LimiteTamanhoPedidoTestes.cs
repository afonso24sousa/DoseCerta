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
    /// D1 (I085): um formulário multipart enviado por blocos (sem <c>Content-Length</c>) cujo corpo o servidor recusa por
    /// exceder o limite responde 413, sem chegar ao endpoint (antes respondia 400).
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task FormularioPorBlocosAcimaDoLimiteDa413SemChegarAoEndpoint()
    {
        var contexto = new DefaultHttpContext();
        contexto.Request.ContentType = "multipart/form-data; boundary=limite";
        contexto.Request.Body = new CorpoQueFalha(
            new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge));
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
    /// D1 (I085): um formulário por blocos dentro do limite segue para o endpoint com o formulário já lido, e um formulário
    /// com outro erro de leitura segue também, para ser tratado a jusante como antes.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task FormularioPorBlocosDentroDoLimiteOuComOutroErroSegue()
    {
        var valido = new DefaultHttpContext();
        valido.Request.ContentType = "multipart/form-data; boundary=limite";
        valido.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            "--limite\r\nContent-Disposition: form-data; name=\"nome\"\r\n\r\nAna\r\n--limite--\r\n"));
        string? nome = null;

        await LimiteTamanhoPedido.VerificarAsync(valido, async c =>
        {
            nome = (await c.Request.ReadFormAsync())["nome"];
        });

        var comErro = new DefaultHttpContext();
        comErro.Request.ContentType = "multipart/form-data; boundary=limite";
        comErro.Request.Body = new CorpoQueFalha(new BadHttpRequestException("Bad request.", StatusCodes.Status400BadRequest));
        var chegou = false;

        await LimiteTamanhoPedido.VerificarAsync(comErro, _ =>
        {
            chegou = true;
            return Task.CompletedTask;
        });

        Assert.Equal("Ana", nome);
        Assert.True(chegou);
        Assert.Equal(StatusCodes.Status200OK, comErro.Response.StatusCode);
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

    /// <summary>
    /// Corpo de pedido que falha ao ser lido, como o Kestrel quando o corpo excede o limite.
    /// </summary>
    private sealed class CorpoQueFalha(Exception erro) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw erro;

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromException<int>(erro);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(erro);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
