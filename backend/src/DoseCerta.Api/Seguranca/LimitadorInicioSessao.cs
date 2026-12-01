// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using System.Globalization;
using System.Threading.RateLimiting;
using DoseCerta.Application.Comum;
using Microsoft.Extensions.Options;

namespace DoseCerta.Api.Seguranca;

/// <summary>
/// Limita as tentativas <b>falhadas</b> de início de sessão (OP-02), por origem (IP) e por e-mail normalizado.
/// Usa o <see cref="PartitionedRateLimiter{TResource}"/> do ASP.NET Core: só as tentativas falhadas consomem uma
/// permissão, por isso os inícios de sessão certos e as tentativas sobre outras contas não são afetados.
/// </summary>
public sealed class LimitadorInicioSessao : IDisposable
{
    private readonly PartitionedRateLimiter<string> limitador;

    /// <summary>
    /// Initializes a new instance of the <see cref="LimitadorInicioSessao"/> class.
    /// </summary>
    /// <param name="opcoes">Limite e janela, da secção <c>LimiteInicioSessao</c>.</param>
    public LimitadorInicioSessao(IOptions<OpcoesLimiteInicioSessao> opcoes)
    {
        ArgumentNullException.ThrowIfNull(opcoes);
        var valores = opcoes.Value;
        this.limitador = PartitionedRateLimiter.Create<string, string>(chave =>
            RateLimitPartition.GetFixedWindowLimiter(
                chave,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = valores.MaximoTentativas,
                    Window = TimeSpan.FromSeconds(valores.JanelaSegundos),
                    QueueLimit = 0,
                }));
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
    /// Indica se a chave já esgotou as tentativas falhadas da janela corrente (não consome nenhuma).
    /// </summary>
    /// <param name="chave">Chave devolvida por <see cref="Chave"/>.</param>
    /// <param name="esperaSegundos">Segundos até nova tentativa, quando bloqueada.</param>
    /// <returns><see langword="true"/> se o início de sessão deve ser recusado com 429.</returns>
    public bool EstaBloqueada(string chave, out int esperaSegundos)
    {
        using var lease = this.limitador.AttemptAcquire(chave, 0);
        esperaSegundos = 0;
        if (lease.IsAcquired)
        {
            return false;
        }

        esperaSegundos = lease.TryGetMetadata(MetadataName.RetryAfter, out var espera)
            ? (int)Math.Ceiling(espera.TotalSeconds)
            : 60;
        return true;
    }

    /// <summary>
    /// Regista uma tentativa falhada (credenciais inválidas) para a chave.
    /// </summary>
    /// <param name="chave">Chave devolvida por <see cref="Chave"/>.</param>
    public void RegistarFalha(string chave)
    {
        using var lease = this.limitador.AttemptAcquire(chave, 1);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this.limitador.Dispose();
    }
}
