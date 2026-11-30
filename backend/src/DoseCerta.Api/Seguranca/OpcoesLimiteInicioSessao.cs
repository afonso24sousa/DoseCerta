// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

namespace DoseCerta.Api.Seguranca;

/// <summary>
/// Limite de pedidos de início de sessão (OP-02) por origem, lido da secção <c>LimiteInicioSessao</c> da configuração.
/// </summary>
public sealed class OpcoesLimiteInicioSessao
{
    /// <summary>
    /// Nome da secção de configuração.
    /// </summary>
    public const string Seccao = "LimiteInicioSessao";

    /// <summary>
    /// Nome da política de limitação aplicada à OP-02.
    /// </summary>
    public const string Politica = "InicioSessao";

    /// <summary>
    /// Gets or sets o número máximo de pedidos de início de sessão por janela e por origem.
    /// </summary>
    public int MaximoTentativas { get; set; } = 5;

    /// <summary>
    /// Gets or sets a duração da janela, em segundos.
    /// </summary>
    public int JanelaSegundos { get; set; } = 60;
}
