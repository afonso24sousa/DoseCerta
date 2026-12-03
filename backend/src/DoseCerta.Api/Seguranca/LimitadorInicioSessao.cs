// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using System.Globalization;
using DoseCerta.Application.Comum;
using Microsoft.Extensions.Options;

namespace DoseCerta.Api.Seguranca;

/// <summary>
/// Limita as tentativas <b>falhadas</b> de início de sessão (OP-02), por origem (IP) e por e-mail normalizado.
/// Cada pedido consome uma tentativa <b>antes</b> de autenticar, de forma atómica, para que pedidos em paralelo
/// não contornem o limite; um início de sessão certo repõe-na, por isso só as falhas contam e as outras contas
/// não são afetadas.
/// </summary>
public sealed class LimitadorInicioSessao : IDisposable
{
    // Acima deste número de chaves, as janelas já expiradas são removidas para a memória não crescer sem limite.
    private const int ChavesAntesDeLimpar = 1024;

    private readonly object bloqueio = new();
    private readonly Dictionary<string, (int Usadas, long InicioMs)> janelas = new(StringComparer.Ordinal);
    private readonly int maximo;
    private readonly long janelaMs;

    /// <summary>
    /// Initializes a new instance of the <see cref="LimitadorInicioSessao"/> class.
    /// </summary>
    /// <param name="opcoes">Limite e janela, da secção <c>LimiteInicioSessao</c>.</param>
    public LimitadorInicioSessao(IOptions<OpcoesLimiteInicioSessao> opcoes)
    {
        ArgumentNullException.ThrowIfNull(opcoes);
        this.maximo = opcoes.Value.MaximoTentativas;
        this.janelaMs = opcoes.Value.JanelaSegundos * 1000L;
    }

    /// <summary>
    /// Compõe a chave do limite: IP de origem e e-mail normalizado (sem espaços e sem distinguir maiúsculas).
    /// </summary>
    /// <param name="ip">Endereço IP de origem.</param>
    /// <param name="email">E-mail submetido.</param>
    /// <returns>A chave da partição.</returns>
    public static string Chave(string? ip, string? email)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{ip ?? "desconhecida"}|{ValidadorDados.Normalizar(email)?.ToUpperInvariant()}");
    }

    /// <summary>
    /// Consome uma tentativa da chave, de forma atómica, antes de autenticar.
    /// </summary>
    /// <param name="chave">Chave devolvida por <see cref="Chave"/>.</param>
    /// <param name="esperaSegundos">Segundos até nova tentativa, quando recusada.</param>
    /// <returns><see langword="false"/> se a chave já esgotou as tentativas da janela (responder 429).</returns>
    public bool TentarConsumir(string chave, out int esperaSegundos)
    {
        var agora = Environment.TickCount64;
        lock (this.bloqueio)
        {
            if (this.janelas.Count >= ChavesAntesDeLimpar)
            {
                foreach (var expirada in this.janelas.Where(j => agora - j.Value.InicioMs >= this.janelaMs).Select(j => j.Key).ToList())
                {
                    this.janelas.Remove(expirada);
                }
            }

            if (!this.janelas.TryGetValue(chave, out var janela) || agora - janela.InicioMs >= this.janelaMs)
            {
                janela = (0, agora);
            }

            if (janela.Usadas >= this.maximo)
            {
                esperaSegundos = Math.Max(1, (int)Math.Ceiling((this.janelaMs - (agora - janela.InicioMs)) / 1000.0));
                return false;
            }

            this.janelas[chave] = (janela.Usadas + 1, janela.InicioMs);
            esperaSegundos = 0;
            return true;
        }
    }

    /// <summary>
    /// Repõe a tentativa consumida por um início de sessão certo, que não conta para o limite.
    /// </summary>
    /// <param name="chave">Chave devolvida por <see cref="Chave"/>.</param>
    public void Repor(string chave)
    {
        lock (this.bloqueio)
        {
            if (this.janelas.TryGetValue(chave, out var janela) && janela.Usadas > 0)
            {
                this.janelas[chave] = (janela.Usadas - 1, janela.InicioMs);
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        // Sem recursos não geridos; mantém-se IDisposable para não alterar o registo nem os testes.
    }
}
