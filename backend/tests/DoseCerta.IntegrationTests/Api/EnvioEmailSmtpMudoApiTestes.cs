// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using DoseCerta.Api.Arranque;
using DoseCerta.Api.Processos;
using DoseCerta.Domain.Enumerados;
using DoseCerta.IntegrationTests.Suporte;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DoseCerta.IntegrationTests.Api;

/// <summary>
/// Defeito D6 da I087: com um servidor SMTP que aceita a ligação e nunca responde, o envio termina por tempo esgotado,
/// conta como tentativa falhada e o ciclo do processo periódico continua, em vez de ficar bloqueado.
/// </summary>
[Collection(ColecaoApi.Nome)]
public sealed class EnvioEmailSmtpMudoApiTestes : IDisposable
{
    private readonly FabricaApi fabrica;
    private readonly TcpListener smtpMudo = new(IPAddress.Loopback, 0);
    private readonly List<TcpClient> ligacoes = [];
    private readonly WebApplicationFactory<PontoEntradaApi> fabricaComSmtpMudo;

    /// <summary>
    /// Initializes a new instance of the <see cref="EnvioEmailSmtpMudoApiTestes"/> class.
    /// </summary>
    /// <param name="fabrica">Fábrica da API partilhada.</param>
    public EnvioEmailSmtpMudoApiTestes(FabricaApi fabrica)
    {
        this.fabrica = fabrica;
        this.smtpMudo.Start();
        _ = this.AceitarSemResponderAsync();
        var porta = ((IPEndPoint)this.smtpMudo.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture);
        this.fabricaComSmtpMudo = fabrica.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:Servidor"] = IPAddress.Loopback.ToString(),
            ["Email:Porta"] = porta,
            ["Email:UsarTls"] = "false",
            ["Email:Remetente"] = "dosecerta@exemplo.pt",
            ["Email:TempoLimiteSegundos"] = "1",
        })));
    }

    /// <summary>
    /// O ciclo termina dentro do tempo limite; o e-mail do convite fica com a 1.ª tentativa falhada e o reenvio agendado.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task CicloTerminaEOEnvioContaComoFalhado()
    {
        var cuidador = await ClienteApi.NovoUtilizadorAutenticadoAsync(this.fabrica, "Zé Cuidador");
        var convidado = await ClienteApi.NovoUtilizadorAutenticadoAsync(this.fabrica, "Rui Convidado");
        using var clienteCuidador = cuidador.Cliente;
        using var clienteConvidado = convidado.Cliente;
        var fichaId = await ClienteFichas.CriarFichaAsync(cuidador.Cliente);
        using var resposta = await ClienteAssociacao.ConvidarAsync(cuidador.Cliente, fichaId, new { email = convidado.Email, papel = "Familiar" });
        resposta.EnsureSuccessStatusCode();
        var conviteId = (await ClienteApi.JsonAsync(resposta)).GetProperty("id").GetGuid();
        var processo = this.fabricaComSmtpMudo.Services.GetServices<IHostedService>().OfType<ProcessoPeriodico>().Single();

        await processo.ExecutarCicloAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));

        var envio = await this.fabrica.ComContextoAsync(c => c.EnviosEmail.SingleAsync(e => e.ConviteId == conviteId));
        Assert.Equal(EstadoEnvioEmail.Pendente, envio.Estado);
        Assert.NotNull(envio.PrimeiraTentativaEmUtc);
        Assert.Equal(envio.UltimaTentativaEmUtc!.Value.AddMinutes(5), envio.ProximaTentativaEmUtc);
        Assert.NotEmpty(this.ligacoes);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this.fabricaComSmtpMudo.Dispose();
        this.smtpMudo.Stop();
        foreach (var ligacao in this.ligacoes)
        {
            ligacao.Dispose();
        }
    }

    private async Task AceitarSemResponderAsync()
    {
        try
        {
            while (true)
            {
                this.ligacoes.Add(await this.smtpMudo.AcceptTcpClientAsync().ConfigureAwait(false));
            }
        }
        catch (Exception erro) when (erro is SocketException or ObjectDisposedException)
        {
            // O servidor de teste foi parado.
        }
    }
}
