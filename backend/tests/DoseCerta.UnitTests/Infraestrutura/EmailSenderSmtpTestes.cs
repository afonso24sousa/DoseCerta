// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using DoseCerta.Infrastructure.Email;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DoseCerta.UnitTests.Infraestrutura;

/// <summary>
/// Testes do tempo limite do <see cref="EmailSenderSmtp"/> com um servidor SMTP que aceita a ligação e nunca responde
/// (defeito D6 da I087).
/// </summary>
public sealed class EmailSenderSmtpTestes : IDisposable
{
    private readonly TcpListener smtpMudo = new(IPAddress.Loopback, 0);
    private readonly List<TcpClient> ligacoes = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="EmailSenderSmtpTestes"/> class.
    /// </summary>
    public EmailSenderSmtpTestes()
    {
        this.smtpMudo.Start();
        _ = this.AceitarSemResponderAsync();
    }

    /// <summary>
    /// Com o servidor mudo, o envio termina como falha (false) dentro do tempo limite, em vez de ficar bloqueado.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task ServidorMudoFalhaDentroDoTempoLimite()
    {
        var remetente = this.Remetente(tempoLimiteSegundos: 1);
        var relogio = Stopwatch.StartNew();

        var aceite = await remetente.EnviarAsync("rui@exemplo.pt", "Assunto", "Corpo", CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.False(aceite);
        Assert.InRange(relogio.Elapsed, TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// O cancelamento pedido pelo chamador (paragem da API) continua a ser propagado e não é contado como falha de envio.
    /// </summary>
    /// <returns>Uma tarefa assíncrona.</returns>
    [Fact]
    public async Task CancelamentoDoChamadorEPropagado()
    {
        var remetente = this.Remetente(tempoLimiteSegundos: 30);
        using var paragem = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => remetente.EnviarAsync("rui@exemplo.pt", "Assunto", "Corpo", paragem.Token).WaitAsync(TimeSpan.FromSeconds(20)));
    }

    /// <summary>
    /// O tempo limite por omissão é de 30 segundos.
    /// </summary>
    [Fact]
    public void TempoLimitePorOmissaoE30Segundos()
    {
        Assert.Equal(30, new OpcoesEmail().TempoLimiteSegundos);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this.smtpMudo.Stop();
        foreach (var ligacao in this.ligacoes)
        {
            ligacao.Dispose();
        }
    }

    private EmailSenderSmtp Remetente(int tempoLimiteSegundos)
    {
        var opcoes = new OpcoesEmail
        {
            Servidor = IPAddress.Loopback.ToString(),
            Porta = ((IPEndPoint)this.smtpMudo.LocalEndpoint).Port,
            UsarTls = false,
            Remetente = "dosecerta@exemplo.pt",
            TempoLimiteSegundos = tempoLimiteSegundos,
        };
        return new EmailSenderSmtp(Options.Create(opcoes), NullLogger<EmailSenderSmtp>.Instance);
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
