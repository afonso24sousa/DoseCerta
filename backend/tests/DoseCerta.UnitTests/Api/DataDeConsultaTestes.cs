// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using DoseCerta.Api.Controllers;
using DoseCerta.Domain.Comum;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace DoseCerta.UnitTests.Api;

/// <summary>
/// Testes unitários da leitura estrita das datas dos parâmetros de consulta (I083, RNF-028).
/// </summary>
public class DataDeConsultaTestes
{
    /// <summary>
    /// Um parâmetro não enviado não é um erro: devolve <see langword="null"/>.
    /// </summary>
    [Fact]
    public void ParametroAusenteDevolveNulo()
    {
        Assert.Null(DataDeConsulta.Ler(null, "de"));
    }

    /// <summary>
    /// Uma data <c>AAAA-MM-DD</c> válida é lida, incluindo o 29 de fevereiro de um ano bissexto.
    /// </summary>
    /// <param name="texto">Texto recebido.</param>
    /// <param name="ano">Ano esperado.</param>
    /// <param name="mes">Mês esperado.</param>
    /// <param name="dia">Dia esperado.</param>
    [Theory]
    [InlineData("2027-03-10", 2027, 3, 10)]
    [InlineData("2028-02-29", 2028, 2, 29)]
    public void DataValidaELida(string texto, int ano, int mes, int dia)
    {
        Assert.Equal(new DateOnly(ano, mes, dia), DataDeConsulta.Ler(texto, "de"));
    }

    /// <summary>
    /// Uma data noutro formato ou inexistente dá <c>VALIDACAO_INVALIDA</c> com o nome do campo, sem ser interpretada.
    /// </summary>
    /// <param name="texto">Texto recebido.</param>
    [Theory]
    [InlineData("10-03-2027")]
    [InlineData("2027/03/10")]
    [InlineData("2027-3-10")]
    [InlineData("2027-02-30")]
    [InlineData("2027-02-29")]
    [InlineData("2027-13-01")]
    [InlineData("2027-03-10T10:00:00")]
    [InlineData("")]
    [InlineData("amanha")]
    public void DataInvalidaDaValidacaoInvalidaComOCampo(string texto)
    {
        var erro = Assert.Throws<ValidacaoException>(() => DataDeConsulta.Ler(texto, "ate"));

        Assert.Equal(CodigosErro.ValidacaoInvalida, erro.Codigo);
        var campo = Assert.Single(erro.Campos);
        Assert.Equal("ate", campo.Campo);
        Assert.Equal("Tem de ser uma data válida no formato AAAA-MM-DD.", campo.Regra);
    }

    /// <summary>
    /// Com a consulta do pedido, um parâmetro que não foi enviado devolve <see langword="null"/>.
    /// </summary>
    [Fact]
    public void ParametroForaDaConsultaDevolveNulo()
    {
        var consulta = new QueryCollection(new Dictionary<string, StringValues> { ["ate"] = "2027-03-10" });

        Assert.Null(DataDeConsulta.Ler(null, "de", consulta));
    }

    /// <summary>
    /// Um parâmetro enviado vazio (<c>de=</c>), que o ASP.NET Core liga como <see langword="null"/>, é recusado com o campo.
    /// </summary>
    [Fact]
    public void ParametroVazioNaConsultaDaValidacaoInvalida()
    {
        var consulta = new QueryCollection(new Dictionary<string, StringValues> { ["de"] = string.Empty });

        var erro = Assert.Throws<ValidacaoException>(() => DataDeConsulta.Ler(null, "de", consulta));

        Assert.Equal("de", Assert.Single(erro.Campos).Campo);
    }

    /// <summary>
    /// Um parâmetro enviado com uma data válida é lido.
    /// </summary>
    [Fact]
    public void ParametroComDataValidaNaConsultaELido()
    {
        var consulta = new QueryCollection(new Dictionary<string, StringValues> { ["de"] = "2027-03-10" });

        Assert.Equal(new DateOnly(2027, 3, 10), DataDeConsulta.Ler("2027-03-10", "de", consulta));
    }
}
