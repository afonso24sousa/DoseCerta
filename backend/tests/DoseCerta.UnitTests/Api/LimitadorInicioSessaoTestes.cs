// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

using DoseCerta.Api.Seguranca;
using Microsoft.Extensions.Options;

namespace DoseCerta.UnitTests.Api;

/// <summary>
/// Testes unitários do limite de tentativas falhadas de início de sessão (OP-02, I080).
/// </summary>
public class LimitadorInicioSessaoTestes
{
    /// <summary>
    /// As opções têm os valores por omissão definidos na documentação da OP-02.
    /// </summary>
    [Fact]
    public void OpcoesTemValoresPorOmissao()
    {
        var opcoes = new OpcoesLimiteInicioSessao();

        Assert.Equal(5, opcoes.MaximoTentativas);
        Assert.Equal(60, opcoes.JanelaSegundos);
    }

    /// <summary>
    /// A chave ignora espaços e maiúsculas no e-mail e separa origens e contas diferentes.
    /// </summary>
    [Fact]
    public void ChaveNormalizaOEmailESeparaOrigensEContas()
    {
        Assert.Equal(LimitadorInicioSessao.Chave("1.1.1.1", "Ana@exemplo.pt"), LimitadorInicioSessao.Chave("1.1.1.1", "  ana@EXEMPLO.pt "));
        Assert.NotEqual(LimitadorInicioSessao.Chave("1.1.1.1", "ana@exemplo.pt"), LimitadorInicioSessao.Chave("1.1.1.1", "rui@exemplo.pt"));
        Assert.NotEqual(LimitadorInicioSessao.Chave("1.1.1.1", "ana@exemplo.pt"), LimitadorInicioSessao.Chave("2.2.2.2", "ana@exemplo.pt"));
    }

    /// <summary>
    /// Cada tentativa consome o limite da própria chave; uma tentativa reposta (início de sessão certo) não conta.
    /// </summary>
    [Fact]
    public void SoAsTentativasNaoRepostasConsomemOLimiteDaPropriaChave()
    {
        using var limitador = new LimitadorInicioSessao(Options.Create(new OpcoesLimiteInicioSessao { MaximoTentativas = 2, JanelaSegundos = 60 }));
        var ana = LimitadorInicioSessao.Chave("1.1.1.1", "ana@exemplo.pt");
        var rui = LimitadorInicioSessao.Chave("1.1.1.1", "rui@exemplo.pt");

        for (var i = 0; i < 5; i++)
        {
            Assert.True(limitador.TentarConsumir(ana, out _));
            limitador.Repor(ana);
        }

        Assert.True(limitador.TentarConsumir(ana, out _));
        Assert.True(limitador.TentarConsumir(ana, out _));

        Assert.False(limitador.TentarConsumir(ana, out var espera));
        Assert.InRange(espera, 1, 60);
        Assert.True(limitador.TentarConsumir(rui, out _));
    }

    /// <summary>
    /// Pedidos em paralelo sobre a mesma chave não ultrapassam o limite (A1 da auditoria).
    /// </summary>
    [Fact]
    public void PedidosEmParaleloNaoUltrapassamOLimite()
    {
        using var limitador = new LimitadorInicioSessao(Options.Create(new OpcoesLimiteInicioSessao { MaximoTentativas = 3, JanelaSegundos = 60 }));
        var chave = LimitadorInicioSessao.Chave("1.1.1.1", "ana@exemplo.pt");
        var concedidas = 0;

        Parallel.For(0, 100, _ =>
        {
            if (limitador.TentarConsumir(chave, out _))
            {
                Interlocked.Increment(ref concedidas);
            }
        });

        Assert.Equal(3, concedidas);
    }
}
