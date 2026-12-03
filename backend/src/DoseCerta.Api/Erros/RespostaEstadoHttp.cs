// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using DoseCerta.Domain.Comum;
using Microsoft.AspNetCore.Diagnostics;

namespace DoseCerta.Api.Erros;

/// <summary>
/// Escreve o corpo comum de erro (<see cref="ProblemaApi"/>) nas respostas 404, 405 e 415 produzidas
/// pelo pipeline antes de chegarem a um controlador, que de outro modo saem sem corpo (RNF-028).
/// </summary>
public static class RespostaEstadoHttp
{
    /// <summary>
    /// Escreve o corpo comum quando a resposta tem um dos estados tratados e ainda não tem corpo.
    /// </summary>
    /// <param name="contexto">Contexto das páginas de estado.</param>
    /// <returns>Uma tarefa que termina quando a resposta estiver escrita.</returns>
    public static Task EscreverAsync(StatusCodeContext contexto)
    {
        ArgumentNullException.ThrowIfNull(contexto);
        var resposta = contexto.HttpContext.Response;
        var problema = resposta.StatusCode switch
        {
            StatusCodes.Status404NotFound => new ProblemaApi(
                CodigosErro.RecursoNaoEncontrado,
                "O recurso pedido não foi encontrado."),
            StatusCodes.Status405MethodNotAllowed => new ProblemaApi(
                CodigosErro.MetodoNaoPermitido,
                "O método HTTP usado não é suportado por este caminho."),
            StatusCodes.Status415UnsupportedMediaType => new ProblemaApi(
                CodigosErro.TipoDeConteudoNaoSuportado,
                "O tipo de conteúdo do pedido não é suportado por este caminho."),
            _ => null,
        };

        return problema is null ? Task.CompletedTask : resposta.WriteAsJsonAsync(problema);
    }
}
