// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using DoseCerta.Application.Abstracoes;
using DoseCerta.Application.Ocorrencias;
using DoseCerta.Application.Repositorios;
using DoseCerta.Domain.Entidades;

namespace DoseCerta.IntegrationTests.Suporte;

/// <summary>
/// Repositório das ocorrências que simula uma gravação concorrente: ao adicionar, lança um <see cref="ConflitoDeVersaoException"/>
/// com texto interno, como faz a unidade de trabalho quando outra pessoa alterou o registo (RNF-044).
/// </summary>
public sealed class OcorrenciaRepositorioComConflito : IOcorrenciaRepositorio
{
    /// <summary>
    /// Texto interno da exceção, que nunca pode chegar ao cliente.
    /// </summary>
    public const string DetalheInterno = "tabela dbo.Ocorrencia RowVersion divergente";

    /// <inheritdoc/>
    public Task<IReadOnlyList<RegistoPartilhado>> DaFichaAsync(Guid fichaId, DateTime? deUtc, DateTime? ateUtc, CancellationToken cancelamento)
    {
        return Task.FromResult<IReadOnlyList<RegistoPartilhado>>(Array.Empty<RegistoPartilhado>());
    }

    /// <inheritdoc/>
    public void Adicionar(Ocorrencia ocorrencia)
    {
        throw new ConflitoDeVersaoException(DetalheInterno);
    }
}
