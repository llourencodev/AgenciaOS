using System.Security.Claims;
using AgenciaOS.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace AgenciaOS.Services.Financeiro;

/// <summary>
/// Permissões finas do Financeiro, sempre verificadas no servidor.
/// Admin tem todas. Equipe: Usuario.PermissoesFinanceiro vazio = todas (mesma regra de AbasPermitidas,
/// para não tirar acesso de quem já usava o financeiro); preenchido = só as listadas.
/// Cliente e colaborador externo nunca acessam o financeiro.
/// </summary>
public class AcessoFinanceiro(UserManager<Usuario> userManager)
{
    private IReadOnlySet<string>? _cache;

    public async Task<IReadOnlySet<string>> PermissoesAsync(ClaimsPrincipal user)
    {
        if (_cache != null) return _cache;
        var todas = PermissoesFinanceiras.Todas.Select(p => p.Codigo).ToHashSet();
        if (user.IsInRole("Admin")) return _cache = todas;
        if (!user.IsInRole("Equipe")) return _cache = new HashSet<string>();

        var u = await userManager.GetUserAsync(user);
        if (u == null || !u.Ativo) return _cache = new HashSet<string>();
        var lista = Ler(u.PermissoesFinanceiro);
        return _cache = lista.Count == 0 ? todas : lista;
    }

    public async Task<bool> PermiteAsync(ClaimsPrincipal user, string permissao) =>
        (await PermissoesAsync(user)).Contains(permissao);

    public static HashSet<string> Ler(string? valor) =>
        (valor ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(PermissoesFinanceiras.Existe).ToHashSet();

    /// <summary>
    /// Normaliza o que veio do formulário. Todas marcadas = null (acesso completo, inclusive a permissões futuras).
    /// Nenhuma marcada = só visualizar (para tirar o acesso de vez, remove-se a aba Financeiro).
    /// </summary>
    public static string? Gravar(IEnumerable<string>? marcadas)
    {
        var lista = (marcadas ?? []).Where(PermissoesFinanceiras.Existe).Distinct().ToList();
        if (lista.Count == PermissoesFinanceiras.Todas.Length) return null;
        // Qualquer permissão pressupõe poder visualizar
        if (!lista.Contains(PermissoesFinanceiras.Visualizar)) lista.Insert(0, PermissoesFinanceiras.Visualizar);
        return string.Join(",", lista);
    }
}

/// <summary>Exige uma permissão do Financeiro para a action/controller (vale também para chamadas diretas por URL).</summary>
public class PermissaoFinanceiraAttribute : TypeFilterAttribute
{
    public PermissaoFinanceiraAttribute(string permissao) : base(typeof(PermissaoFinanceiraFilter))
    {
        Arguments = [permissao];
    }
}

public class PermissaoFinanceiraFilter(string permissao, AcessoFinanceiro acesso) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext ctx)
    {
        if (ctx.HttpContext.User.Identity?.IsAuthenticated != true) return; // [Authorize] já responde
        if (!await acesso.PermiteAsync(ctx.HttpContext.User, permissao))
            ctx.Result = new ForbidResult();
    }
}
