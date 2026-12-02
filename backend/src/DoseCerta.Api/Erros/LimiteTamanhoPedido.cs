// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using DoseCerta.Domain.Comum;

namespace DoseCerta.Api.Erros;

/// <summary>
/// Limite do tamanho do corpo dos pedidos (L-03). Um pedido acima do limite do servidor responde
/// <c>413 FICHEIRO_DEMASIADO_GRANDE</c>, como um documento acima de 10 MB (RNF-008), em vez de <c>400 VALIDACAO_INVALIDA</c>
/// ou da ligação terminada, em OP-09, OP-11, OP-15, OP-27, OP-30 e nos restantes endpoints.
/// </summary>
public static class LimiteTamanhoPedido
{
    /// <summary>
    /// Tamanho máximo do corpo de um pedido, em bytes: o limite por omissão do Kestrel, agora explícito.
    /// </summary>
    public const long TamanhoMaximoBytes = 30_000_000;

    /// <summary>
    /// Mensagem da recusa de um pedido acima do limite.
    /// </summary>
    public const string Mensagem =
        "O pedido é demasiado grande: o tamanho máximo do pedido é 30 000 000 bytes e cada ficheiro pode ter até 10 MB.";

    /// <summary>
    /// Corpo da resposta <c>413 FICHEIRO_DEMASIADO_GRANDE</c>.
    /// </summary>
    /// <returns>O erro no formato comum da API.</returns>
    public static ProblemaApi Problema()
    {
        return new ProblemaApi(CodigosErro.FicheiroDemasiadoGrande, Mensagem);
    }

    /// <summary>
    /// Indica se uma exceção corresponde a um corpo acima do limite do servidor (o Kestrel lança-a ao ler o corpo). A
    /// exceção pode vir embrulhada noutra (por exemplo, numa <c>ValueProviderException</c> guardada no estado do modelo ao
    /// ler um formulário multipart enviado por blocos), por isso é percorrida a cadeia de <see cref="Exception.InnerException"/>.
    /// </summary>
    /// <param name="erro">Exceção a verificar.</param>
    /// <returns><see langword="true"/> se a exceção, ou uma das exceções internas, for de um pedido demasiado grande.</returns>
    public static bool EPedidoDemasiadoGrande(Exception? erro)
    {
        for (var atual = erro; atual is not null; atual = atual.InnerException)
        {
            if (atual is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Middleware: recusa com 413, antes de ler o corpo, um pedido cujo <c>Content-Length</c> excede o limite. Num formulário
    /// enviado por blocos (sem <c>Content-Length</c>), lê o formulário aqui: se o servidor recusar o corpo por exceder o
    /// limite, responde 413. Isto é necessário porque, quando o MVC lê o formulário, guarda o erro no estado do modelo só
    /// como mensagem (sem a exceção), e a resposta seria 400. O formulário lido fica guardado no pedido e é reutilizado pelo
    /// MVC e pelos controladores; os outros erros de leitura seguem para o pipeline como antes. Nos restantes pedidos por
    /// blocos, o erro é traduzido pelo <see cref="FiltroDeErros"/> e pela <see cref="RespostaValidacaoModelo"/>.
    /// </summary>
    /// <param name="contexto">Contexto do pedido.</param>
    /// <param name="seguinte">Restante pipeline.</param>
    /// <returns>Uma tarefa que termina com a resposta.</returns>
    public static async Task VerificarAsync(HttpContext contexto, RequestDelegate seguinte)
    {
        ArgumentNullException.ThrowIfNull(contexto);
        ArgumentNullException.ThrowIfNull(seguinte);

        if (contexto.Request.ContentLength > TamanhoMaximoBytes)
        {
            await ResponderAsync(contexto).ConfigureAwait(false);
            return;
        }

        if (contexto.Request.ContentLength is null && contexto.Request.HasFormContentType)
        {
            try
            {
                await contexto.Request.ReadFormAsync(contexto.RequestAborted).ConfigureAwait(false);
            }
            catch (IOException erro) when (EPedidoDemasiadoGrande(erro))
            {
                await ResponderAsync(contexto).ConfigureAwait(false);
                return;
            }
            catch (IOException)
            {
                // Outro erro de leitura: a leitura falhada fica guardada no pedido e é tratada a jusante, como antes.
            }
            catch (InvalidDataException)
            {
                // Formulário mal formado: tratado a jusante, como antes.
            }
        }

        await seguinte(contexto).ConfigureAwait(false);
    }

    private static async Task ResponderAsync(HttpContext contexto)
    {
        contexto.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        await contexto.Response.WriteAsJsonAsync(Problema(), contexto.RequestAborted).ConfigureAwait(false);
    }
}
