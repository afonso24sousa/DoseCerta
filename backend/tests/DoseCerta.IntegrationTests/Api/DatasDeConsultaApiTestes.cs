// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using System.Net;
using DoseCerta.IntegrationTests.Suporte;

namespace DoseCerta.IntegrationTests.Api;

/// <summary>
/// Testes de integração da validação estrita das datas dos parâmetros de consulta em OP-32, OP-42, OP-45, OP-48, OP-49 e OP-51
/// (I083, RNF-028): só <c>AAAA-MM-DD</c> de um dia que existe; as datas válidas continuam a funcionar.
/// </summary>
[Collection(ColecaoApi.Nome)]
public class DatasDeConsultaApiTestes
{
    private readonly FabricaApi fabrica;

    /// <summary>
    /// Initializes a new instance of the <see cref="DatasDeConsultaApiTestes"/> class.
    /// </summary>
    /// <param name="fabrica">Fábrica da API partilhada.</param>
    public DatasDeConsultaApiTestes(FabricaApi fabrica)
    {
        this.fabrica = fabrica;
    }

    /// <summary>
    /// Gets as operações e os parâmetros de data: o caminho tem <c>{ficha}</c> e <c>{valor}</c>, e o último elemento é o campo.
    /// </summary>
    public static TheoryData<string, string> Parametros => new()
    {
        { "api/v1/fichas/{ficha}/tomas?de={valor}&ate=2027-03-10", "de" },
        { "api/v1/fichas/{ficha}/tomas?de=2027-03-01&ate={valor}", "ate" },
        { "api/v1/fichas/{ficha}/compromissos?de={valor}", "de" },
        { "api/v1/fichas/{ficha}/compromissos?ate={valor}", "ate" },
        { "api/v1/agenda?vista=dia&data={valor}", "data" },
        { "api/v1/fichas/{ficha}/registos?tipo=Ocorrencia&de={valor}", "de" },
        { "api/v1/fichas/{ficha}/registos?tipo=Ocorrencia&ate={valor}", "ate" },
        { "api/v1/fichas/{ficha}/registos?tipo=Nota&de={valor}", "de" },
        { "api/v1/fichas/{ficha}/registos?tipo=Nota&ate={valor}", "ate" },
        { "api/v1/notificacoes?de={valor}", "de" },
        { "api/v1/notificacoes?ate={valor}", "ate" },
    };

    /// <summary>
    /// Uma data noutro formato, inexistente ou vazia (<c>de=</c>) dá <c>400 VALIDACAO_INVALIDA</c> com o campo da data e a regra, sem ser interpretada nem ignorada.
    /// </summary>
    /// <param name="caminho">Caminho com os marcadores <c>{ficha}</c> e <c>{valor}</c>.</param>
    /// <param name="campo">Parâmetro de data em teste.</param>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Theory]
    [MemberData(nameof(Parametros))]
    public async Task DataInvalidaDa400ComOCampo(string caminho, string campo)
    {
        var (cliente, fichaId) = await this.ClienteComFichaAsync();
        using (cliente)
        {
            foreach (var valor in new[] { "10-03-2027", "2027-02-30", string.Empty })
            {
                using var resposta = await cliente.GetAsync(Caminho(caminho, fichaId, valor));

                Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
                var corpo = await ClienteApi.JsonAsync(resposta);
                Assert.Equal("VALIDACAO_INVALIDA", corpo.GetProperty("codigo").GetString());
                var erro = Assert.Single(corpo.GetProperty("campos").EnumerateArray());
                Assert.Equal(campo, erro.GetProperty("campo").GetString());
                Assert.Equal("Tem de ser uma data válida no formato AAAA-MM-DD.", erro.GetProperty("regra").GetString());
            }
        }
    }

    /// <summary>
    /// Uma data <c>AAAA-MM-DD</c> válida continua a dar <c>200</c> em cada operação.
    /// </summary>
    /// <param name="caminho">Caminho com os marcadores <c>{ficha}</c> e <c>{valor}</c>.</param>
    /// <param name="campo">Parâmetro de data em teste.</param>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Theory]
    [MemberData(nameof(Parametros))]
    public async Task DataValidaContinuaADar200(string caminho, string campo)
    {
        Assert.NotEmpty(campo);
        var (cliente, fichaId) = await this.ClienteComFichaAsync();
        using (cliente)
        {
            using var resposta = await cliente.GetAsync(Caminho(caminho, fichaId, "2027-03-10"));

            Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        }
    }

    /// <summary>
    /// Um parâmetro enviado sem valor e sem o sinal de igual (<c>?de</c>) é recusado como o vazio, e a ausência do parâmetro continua a dar <c>200</c>.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task ParametroSemValorDa400EAusenciaDa200()
    {
        var (cliente, _) = await this.ClienteComFichaAsync();
        using (cliente)
        {
            using var semValor = await cliente.GetAsync("api/v1/notificacoes?de");
            using var ausente = await cliente.GetAsync("api/v1/notificacoes");

            Assert.Equal(HttpStatusCode.BadRequest, semValor.StatusCode);
            Assert.Equal("VALIDACAO_INVALIDA", await ClienteApi.CodigoErroAsync(semValor));
            Assert.Equal(HttpStatusCode.OK, ausente.StatusCode);
        }
    }

    /// <summary>
    /// OP-50 (I046, fora do âmbito da I083): uma data noutro formato dá <c>400</c>, mas <c>data=</c> vazio conta como omitido e dá
    /// <c>200</c> com a lista do dia de hoje, como regista a documentação da API (secção 3.3 e OP-50).
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task ListaDiariaRecusaFormatoETrataVazioComoOmitido()
    {
        var (cliente, _) = await this.ClienteComFichaAsync();
        using (cliente)
        {
            using var formatoErrado = await cliente.GetAsync("api/v1/lista-diaria?data=10-03-2027");
            using var vazio = await cliente.GetAsync("api/v1/lista-diaria?data=");

            Assert.Equal(HttpStatusCode.BadRequest, formatoErrado.StatusCode);
            Assert.Equal("VALIDACAO_INVALIDA", await ClienteApi.CodigoErroAsync(formatoErrado));
            Assert.Equal(HttpStatusCode.OK, vazio.StatusCode);
        }
    }

    private static string Caminho(string modelo, Guid fichaId, string valor)
    {
        return modelo.Replace("{ficha}", fichaId.ToString(), StringComparison.Ordinal).Replace("{valor}", valor, StringComparison.Ordinal);
    }

    private async Task<(HttpClient Cliente, Guid FichaId)> ClienteComFichaAsync()
    {
        var sessao = await ClienteApi.NovoUtilizadorAutenticadoAsync(this.fabrica);
        var fichaId = await ClienteFichas.CriarFichaAsync(sessao.Cliente);
        return (sessao.Cliente, fichaId);
    }
}
