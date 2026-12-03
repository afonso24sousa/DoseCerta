// Copyright (c) Grupo G07 - DoseCerta. Todos os direitos reservados.

namespace DoseCerta.Api.Seguranca;

/// <summary>
/// Limite de tentativas falhadas de início de sessão (OP-02) por IP e e-mail, lido da secção <c>LimiteInicioSessao</c> da configuração.
/// </summary>
public sealed class OpcoesLimiteInicioSessao
{
    /// <summary>
    /// Nome da secção de configuração.
    /// </summary>
    public const string Seccao = "LimiteInicioSessao";

    /// <summary>
    /// Gets or sets o número máximo de tentativas falhadas por janela, por IP e e-mail.
    /// </summary>
    public int MaximoTentativas { get; set; } = 5;

    /// <summary>
    /// Gets or sets a duração da janela, em segundos.
    /// </summary>
    public int JanelaSegundos { get; set; } = 60;
}
