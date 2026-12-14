using System.ComponentModel.DataAnnotations;

namespace AgenciaOS.Models;

/// <summary>
/// Chamado de suporte aberto por um usuário de uma agência (melhoria, erro ou dúvida sobre o sistema).
/// A equipe da plataforma (SuperAdmin) acompanha todos os chamados e atualiza o status.
/// </summary>
public class Chamado : IPertenceAgencia
{
    public int Id { get; set; }
    public int AgenciaId { get; set; }

    [Required(ErrorMessage = "Informe um título.")]
    [StringLength(150, ErrorMessage = "O título pode ter no máximo 150 caracteres.")]
    public string Titulo { get; set; } = "";

    /// <summary>Situação descrita pelo usuário: o que aconteceu ou o que gostaria de melhorar.</summary>
    [Required(ErrorMessage = "Descreva a situação.")]
    [StringLength(4000, ErrorMessage = "A descrição pode ter no máximo 4000 caracteres.")]
    public string Situacao { get; set; } = "";

    public TipoChamado Tipo { get; set; } = TipoChamado.Melhoria;
    public StatusChamado Status { get; set; } = StatusChamado.Aberto;

    /// <summary>Resposta da equipe Midia+ (opcional), visível para quem abriu.</summary>
    [StringLength(4000)]
    public string? Resposta { get; set; }

    // Imagem anexada (armazenamento privado, mesma validação dos arquivos)
    public string? ImagemChave { get; set; }
    public string? ImagemNome { get; set; }
    public string? ImagemMime { get; set; }
    public long? ImagemTamanho { get; set; }

    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public DateTime? AtualizadoEm { get; set; }

    public string? AutorId { get; set; }
    public Usuario? Autor { get; set; }

    public bool TemImagem => !string.IsNullOrEmpty(ImagemChave);
}

public enum TipoChamado { Melhoria, Erro, Duvida }

public enum StatusChamado { Aberto, EmAnalise, Concluido }

public static class ChamadoTextos
{
    public static string Nome(this TipoChamado t) => t switch
    {
        TipoChamado.Melhoria => "Melhoria",
        TipoChamado.Erro => "Erro",
        TipoChamado.Duvida => "Dúvida",
        _ => t.ToString()
    };

    public static string Icone(this TipoChamado t) => t switch
    {
        TipoChamado.Melhoria => "bi-lightbulb-fill",
        TipoChamado.Erro => "bi-bug-fill",
        TipoChamado.Duvida => "bi-question-circle-fill",
        _ => "bi-chat-dots-fill"
    };

    public static string Nome(this StatusChamado s) => s switch
    {
        StatusChamado.Aberto => "Aberto",
        StatusChamado.EmAnalise => "Em análise",
        StatusChamado.Concluido => "Concluído",
        _ => s.ToString()
    };

    public static string Cor(this StatusChamado s) => s switch
    {
        StatusChamado.Aberto => "#f59e0b",
        StatusChamado.EmAnalise => "#6366f1",
        StatusChamado.Concluido => "#10b981",
        _ => "#6b7280"
    };
}
