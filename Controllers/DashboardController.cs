using AgenciaOS.Data;
using AgenciaOS.Models;
using AgenciaOS.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Controllers;

[Authorize]
public class DashboardController(ApplicationDbContext db, UserManager<Usuario> userManager) : Controller
{
    public async Task<IActionResult> Index()
    {
        var usuario = await userManager.GetUserAsync(User);
        if (usuario == null) return RedirectToAction("Login", "Account");

        var vm = new DashboardViewModel();

        if (usuario.Tipo == TipoUsuario.Cliente)
        {
            var cliente = await db.Clientes.FirstOrDefaultAsync(c => c.UsuarioClienteId == usuario.Id);
            if (cliente != null)
            {
                vm.ClienteId = cliente.Id;
                vm.NomeCliente = cliente.NomeEmpresa;
                var agora = DateTime.Now;
                vm.ConteudosMes = await db.Conteudos.CountAsync(c => c.ClienteId == cliente.Id
                    && c.DataPrevista.Month == agora.Month && c.DataPrevista.Year == agora.Year);
                vm.AprovacoesPendentes = await db.Conteudos.CountAsync(c => c.ClienteId == cliente.Id && c.Status == StatusConteudo.AguardandoAprovacao);
                vm.ConteudosAprovados = await db.Conteudos.CountAsync(c => c.ClienteId == cliente.Id && c.Status == StatusConteudo.Aprovado);
                vm.ConteudosPublicados = await db.Conteudos.CountAsync(c => c.ClienteId == cliente.Id && c.Status == StatusConteudo.Publicado);
                vm.UltimosConteudos = await db.Conteudos.Where(c => c.ClienteId == cliente.Id)
                    .OrderByDescending(c => c.CriadoEm).Take(5).ToListAsync();
            }
            return View("DashboardCliente", vm);
        }

        // Colaborador externo enxerga só as tarefas atribuídas a ele
        var tarefas = usuario.Tipo == TipoUsuario.ColaboradorExterno && !User.IsInRole("Admin")
            ? db.Tarefas.Where(t => t.ResponsavelId == usuario.Id)
            : db.Tarefas;

        vm.TotalClientes = await db.Clientes.CountAsync(c => c.Ativo);
        vm.TarefasPendentes = await tarefas.CountAsync(t => t.Status != StatusTarefa.Concluido);
        vm.TarefasAtrasadas = await tarefas.CountAsync(t => t.Status != StatusTarefa.Concluido && t.Prazo < DateTime.UtcNow);
        vm.AprovacoesPendentes = await db.Conteudos.CountAsync(c => c.Status == StatusConteudo.AguardandoAprovacao);
        vm.ConteudosAtrasados = await db.Conteudos.CountAsync(c => c.DataPrevista < DateTime.UtcNow && c.Status != StatusConteudo.Publicado);

        vm.UltimasTarefas = await tarefas.Include(t => t.Cliente).Include(t => t.Responsavel)
            .Where(t => t.Status != StatusTarefa.Concluido)
            .OrderBy(t => t.Prazo).Take(5).ToListAsync();

        vm.UltimosConteudos = await db.Conteudos.Include(c => c.Cliente)
            .Where(c => c.Status == StatusConteudo.AguardandoAprovacao)
            .OrderByDescending(c => c.CriadoEm).Take(5).ToListAsync();

        // Colaborador externo não vê o financeiro da agência (o módulo Financeiro já é só Admin/Equipe)
        if (!User.IsInRole("Admin") && !User.IsInRole("Equipe"))
            return View(vm);

        // Recebido/pago no mês: pela data em que o dinheiro entrou/saiu (cancelados não contam)
        var inicio = AgenciaOS.Services.Financeiro.DataFinanceira.InicioMes(AgenciaOS.Services.Financeiro.DataFinanceira.Hoje.Year, AgenciaOS.Services.Financeiro.DataFinanceira.Hoje.Month);
        var fim = inicio.AddMonths(1);
        var realizados = db.Financeiros.Where(f => f.Pago && !f.Cancelado && f.DataPagamento >= inicio && f.DataPagamento < fim);
        vm.ReceitaMes = await realizados.Where(f => f.Tipo == TipoFinanceiro.Entrada).SumAsync(f => (decimal?)(f.Valor - f.Desconto + f.Juros)) ?? 0;
        vm.DespesaMes = await realizados.Where(f => f.Tipo == TipoFinanceiro.Saida).SumAsync(f => (decimal?)(f.Valor - f.Desconto + f.Juros)) ?? 0;

        return View(vm);
    }
}
