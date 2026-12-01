// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using System.Globalization;
using DoseCerta.Domain.Comum;
using Microsoft.AspNetCore.Http;

namespace DoseCerta.Api.Controllers;

/// <summary>
/// Leitura estrita das datas dos parâmetros de consulta: só o formato <c>AAAA-MM-DD</c> de um dia que existe (RNF-028).
/// </summary>
public static class DataDeConsulta
{
    private const string Formato = "yyyy-MM-dd";

    /// <summary>
    /// Lê a data de um parâmetro de consulta, distinguindo o parâmetro ausente (<c>sem de</c>) do parâmetro vazio (<c>de=</c>).
    /// O ASP.NET Core entrega o texto vazio como <see langword="null"/>; por isso, se o parâmetro vier na consulta, o valor
    /// nulo é tratado como texto vazio e recusado.
    /// </summary>
    /// <param name="valor">Valor ligado pelo ASP.NET Core ao parâmetro da ação.</param>
    /// <param name="campo">Nome do parâmetro, indicado no erro.</param>
    /// <param name="consulta">Consulta do pedido, onde se vê se o parâmetro foi enviado.</param>
    /// <returns>A data lida, ou <see langword="null"/> se o parâmetro não foi enviado.</returns>
    /// <exception cref="ValidacaoException">Se o parâmetro vier vazio ou não for uma data <c>AAAA-MM-DD</c> que exista.</exception>
    public static DateOnly? Ler(string? valor, string campo, IQueryCollection consulta)
    {
        ArgumentNullException.ThrowIfNull(consulta);
        return Ler(valor ?? (consulta.ContainsKey(campo) ? string.Empty : null), campo);
    }

    /// <summary>
    /// Lê a data de um parâmetro de consulta.
    /// </summary>
    /// <param name="valor">Texto recebido; <see langword="null"/> quando o parâmetro não foi enviado.</param>
    /// <param name="campo">Nome do parâmetro, indicado no erro.</param>
    /// <returns>A data lida, ou <see langword="null"/> se o parâmetro não foi enviado.</returns>
    /// <exception cref="ValidacaoException">Se o texto não for uma data <c>AAAA-MM-DD</c> que exista.</exception>
    public static DateOnly? Ler(string? valor, string campo)
    {
        if (valor is null)
        {
            return null;
        }

        if (!DateOnly.TryParseExact(valor, Formato, CultureInfo.InvariantCulture, DateTimeStyles.None, out var data))
        {
            throw ValidacaoException.DoCampo(campo, "Tem de ser uma data válida no formato AAAA-MM-DD.");
        }

        return data;
    }
}
