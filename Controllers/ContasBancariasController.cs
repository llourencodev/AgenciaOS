using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.Services.Financeiro;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Controllers;

[Authorize(Roles = "Admin,Equipe")]
[PermissaoFinanceira(PermissoesFinanceiras.Visualizar)]
public class ContasBancariasController(ApplicationDbContext db, CaixaService caixa) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct) => View(await caixa.SaldosAsync(incluirInativas: true, ct));

    /// <summary>Extrato da conta: movimentações (pagamentos, recebimentos, transferências e estornos) com o saldo após cada uma.</summary>
    public async Task<IActionResult> Detalhes(int id, DateTime? de, DateTime? ate, int pagina = 1, CancellationToken ct = default)
    {
        var extrato = await caixa.ExtratoAsync(id, de, ate, pagina, ct);
        return extrato == null ? NotFound() : View(extrato);
    }

    [HttpGet]
    [PermissaoFinanceira(PermissoesFinanceiras.Configurar)]
    public async Task<IActionResult> Form(int? id, CancellationToken ct)
    {
        if (id == null) return View(new ContaBancaria { DataSaldoInicial = DataFinanceira.Hoje });
        var c = await db.ContasBancarias.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound();
        ViewData["SaldoInicialTexto"] = Dinheiro.Campo(c.SaldoInicial);
        return View(c);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Configurar)]
    public async Task<IActionResult> Salvar(int id, string? nome, string? instituicao, string? codigoBanco, string? agenciaNumero, string? numeroConta,
        TipoContaBancaria tipo, string? saldoInicial, DateTime? dataSaldoInicial, CancellationToken ct)
    {
        var dados = new ContaBancaria
        {
            Id = id, Nome = (nome ?? "").Trim(), Instituicao = Limpo(instituicao), CodigoBanco = Limpo(codigoBanco),
            AgenciaNumero = Limpo(agenciaNumero), NumeroConta = Limpo(numeroConta), Tipo = tipo,
            DataSaldoInicial = DataFinanceira.Dia(dataSaldoInicial ?? DataFinanceira.Hoje)
        };
        var erros = new List<string>();
        if (string.IsNullOrWhiteSpace(dados.Nome)) erros.Add("Informe o nome da conta.");
        else if (dados.Nome.Length > 100) erros.Add("Nome com no máximo 100 caracteres.");
        if (dados.Instituicao?.Length > 100 || dados.CodigoBanco?.Length > 10 || dados.AgenciaNumero?.Length > 20 || dados.NumeroConta?.Length > 30)
            erros.Add("Algum campo passou do tamanho máximo.");
        if (!Enum.IsDefined(tipo)) erros.Add("Tipo de conta inválido.");
        decimal saldo = 0;
        if (!string.IsNullOrWhiteSpace(saldoInicial) && !Dinheiro.TryParse(saldoInicial, out saldo)) erros.Add("Saldo inicial inválido.");
        if (dataSaldoInicial == null) erros.Add("Informe a data do saldo inicial.");
        dados.SaldoInicial = saldo;

        ContaBancaria? c = null;
        if (id != 0)
        {
            c = await db.ContasBancarias.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c == null) return NotFound();
            // Saldo inicial e data mudam o saldo de tudo que já foi liquidado: só enquanto a conta não tem movimentação
            var temMovimento = await caixa.ContaTemMovimentoAsync(id, ct);
            if (temMovimento && (c.SaldoInicial != dados.SaldoInicial || c.DataSaldoInicial != dados.DataSaldoInicial))
                erros.Add("Esta conta já tem pagamentos/recebimentos: o saldo inicial e a data dele não podem mais ser alterados.");
        }
        if (erros.Count > 0)
        {
            ViewData["Erro"] = string.Join(" ", erros);
            ViewData["SaldoInicialTexto"] = saldoInicial;
            return View("Form", dados);
        }

        if (c == null) { c = new ContaBancaria(); db.ContasBancarias.Add(c); }
        c.Nome = dados.Nome; c.Instituicao = dados.Instituicao; c.CodigoBanco = dados.CodigoBanco; c.AgenciaNumero = dados.AgenciaNumero;
        c.NumeroConta = dados.NumeroConta; c.Tipo = dados.Tipo; c.SaldoInicial = dados.SaldoInicial; c.DataSaldoInicial = dados.DataSaldoInicial;
        await db.SaveChangesAsync(ct);
        TempData["Sucesso"] = id == 0 ? "Conta cadastrada." : "Conta atualizada.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [PermissaoFinanceira(PermissoesFinanceiras.Configurar)]
    public async Task<IActionResult> Ativar(int id, CancellationToken ct)
    {
        var c = await db.ContasBancarias.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c == null) return NotFound();
        c.Ativa = !c.Ativa;
        await db.SaveChangesAsync(ct);
        TempData["Sucesso"] = c.Ativa ? "Conta reativada." : "Conta desativada. O histórico dela continua disponível.";
        return RedirectToAction(nameof(Index));
    }

    private static string? Limpo(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
