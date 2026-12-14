using AgenciaOS.Data;
using AgenciaOS.Models;
using Microsoft.EntityFrameworkCore;

namespace AgenciaOS.Services.Financeiro;

/// <summary>
/// Conferência de integridade dos dados financeiros da agência. Só lê: aponta onde os totais guardados
/// não batem com o histórico (liquidações, movimentações, comissões), sem corrigir nada sozinho.
/// </summary>
public class IntegridadeFinanceiraService(ApplicationDbContext db)
{
    public const int MaxOcorrencias = 50;

    public enum Gravidade { Erro, Aviso }

    /// <summary>Uma ocorrência: o registro afetado, o que se esperava e o que está gravado.</summary>
    public record Ocorrencia(string Descricao, string Detalhe, string? Controller = null, int? Id = null);

    public record Verificacao(string Nome, string Explicacao, Gravidade Gravidade, int Total, List<Ocorrencia> Ocorrencias)
    {
        public bool Ok => Total == 0;
    }

    public record Resultado(DateTime GeradoEm, List<Verificacao> Verificacoes)
    {
        public int Erros => Verificacoes.Where(v => v.Gravidade == Gravidade.Erro).Sum(v => v.Total);
        public int Avisos => Verificacoes.Where(v => v.Gravidade == Gravidade.Aviso).Sum(v => v.Total);
        public bool Ok => Erros == 0;
    }

    private static string R(decimal v) => Dinheiro.Formatar(v);

    private static Verificacao Montar(string nome, string explicacao, Gravidade g, List<Ocorrencia> lista) =>
        new(nome, explicacao, g, lista.Count, lista.Take(MaxOcorrencias).ToList());

    public async Task<Resultado> VerificarAsync(CancellationToken ct = default)
    {
        var v = new List<Verificacao>();
        var titulos = db.Financeiros.AsNoTracking();
        var liquidacoes = db.LiquidacoesFinanceiras.AsNoTracking();
        var movs = db.MovimentacoesBancarias.AsNoTracking();

        // 1) Valor pago guardado no título = soma do principal das liquidações válidas
        var pagos = await titulos
            .Select(f => new
            {
                f.Id, f.Descricao, f.ValorPago,
                Soma = f.Liquidacoes.Where(l => !l.Estornada).Sum(l => (decimal?)l.ValorPrincipal) ?? 0
            })
            .Where(x => x.ValorPago != x.Soma)
            .OrderBy(x => x.Id).ToListAsync(ct);
        v.Add(Montar("Valor pago dos títulos",
            "O valor pago gravado em cada conta a pagar/receber deve ser igual à soma dos pagamentos válidos (sem estornos).",
            Gravidade.Erro,
            pagos.Select(x => new Ocorrencia(x.Descricao, $"Gravado {R(x.ValorPago)}, pagamentos somam {R(x.Soma)}", "Financeiro", x.Id)).ToList()));

        // 2) Situação "pago" coerente com o valor pago
        var situacao = await titulos
            .Where(f => !f.Cancelado && (f.Pago != (f.ValorPago >= f.Valor - f.Desconto + f.Juros && f.ValorPago > 0)))
            .Select(f => new { f.Id, f.Descricao, f.Pago, f.ValorPago, Total = f.Valor - f.Desconto + f.Juros })
            .OrderBy(x => x.Id).ToListAsync(ct);
        v.Add(Montar("Situação de quitação",
            "Um título só pode estar quitado quando o valor pago cobre o valor total, e precisa estar quitado quando cobre.",
            Gravidade.Erro,
            situacao.Select(x => new Ocorrencia(x.Descricao,
                $"{(x.Pago ? "Marcado como quitado" : "Em aberto")}, pago {R(x.ValorPago)} de {R(x.Total)}", "Financeiro", x.Id)).ToList()));

        // 3) Data de pagamento = data da última liquidação válida
        var datas = await titulos
            .Where(f => f.Pago)
            .Select(f => new { f.Id, f.Descricao, f.DataPagamento, Ultima = f.Liquidacoes.Where(l => !l.Estornada).Max(l => (DateTime?)l.Data) })
            .Where(x => x.DataPagamento != x.Ultima)
            .OrderBy(x => x.Id).ToListAsync(ct);
        v.Add(Montar("Data de pagamento",
            "A data de pagamento de um título quitado deve ser a data do último pagamento que continua valendo.",
            Gravidade.Aviso,
            datas.Select(x => new Ocorrencia(x.Descricao,
                $"Gravada {(x.DataPagamento is { } d ? d.ToString("dd/MM/yyyy") : "vazia")}, último pagamento {(x.Ultima is { } u ? u.ToString("dd/MM/yyyy") : "nenhum")}",
                "Financeiro", x.Id)).ToList()));

        // 4) Título cancelado não pode ter pagamento válido
        var cancelados = await titulos
            .Where(f => f.Cancelado && f.Liquidacoes.Any(l => !l.Estornada))
            .Select(f => new { f.Id, f.Descricao }).OrderBy(x => x.Id).ToListAsync(ct);
        v.Add(Montar("Títulos cancelados com pagamento",
            "Antes de cancelar, os pagamentos precisam ser estornados.",
            Gravidade.Erro,
            cancelados.Select(x => new Ocorrencia(x.Descricao, "Cancelado, mas com pagamento válido", "Financeiro", x.Id)).ToList()));

        // 5) Cada liquidação com dinheiro movimentado tem a movimentação no banco (e o estorno, quando estornada)
        var semMov = await liquidacoes
            .Where(l => l.ValorPrincipal + l.Juros - l.Desconto > 0)
            .Select(l => new
            {
                l.Id, l.FinanceiroId, l.Data, l.Estornada, Descricao = l.Financeiro!.Descricao, Tipo = l.Financeiro.Tipo,
                Valor = l.ValorPrincipal + l.Juros - l.Desconto,
                Normais = movs.Where(m => m.LiquidacaoId == l.Id && m.Origem == OrigemMovimentacao.Liquidacao).Select(m => new { m.Valor, m.Tipo, m.ContaBancariaId }).ToList(),
                Estornos = movs.Where(m => m.LiquidacaoId == l.Id && m.Origem == OrigemMovimentacao.EstornoLiquidacao).Select(m => new { m.Valor, m.Tipo, m.ContaBancariaId }).ToList(),
                l.ContaBancariaId
            })
            .ToListAsync(ct);
        var problemasMov = new List<Ocorrencia>();
        foreach (var l in semMov.OrderBy(x => x.Id))
        {
            var oposto = l.Tipo == TipoFinanceiro.Entrada ? TipoFinanceiro.Saida : TipoFinanceiro.Entrada;
            string? erro = null;
            if (l.Normais.Count != 1) erro = $"{l.Normais.Count} movimentações de pagamento (esperado 1)";
            else if (l.Normais[0].Valor != l.Valor || l.Normais[0].Tipo != l.Tipo || l.Normais[0].ContaBancariaId != l.ContaBancariaId)
                erro = $"Movimentação de {R(l.Normais[0].Valor)}, pagamento de {R(l.Valor)}";
            else if (l.Estornada && (l.Estornos.Count != 1 || l.Estornos[0].Valor != l.Valor || l.Estornos[0].Tipo != oposto))
                erro = l.Estornos.Count == 0 ? "Estornado, mas sem a devolução no banco" : "Devolução do estorno não confere com o pagamento";
            else if (!l.Estornada && l.Estornos.Count > 0) erro = "Tem devolução no banco sem estar estornado";
            if (erro != null)
                problemasMov.Add(new Ocorrencia($"{l.Descricao} · pagamento de {l.Data:dd/MM/yyyy}", erro, "Financeiro", l.FinanceiroId));
        }
        v.Add(Montar("Pagamentos x extrato bancário",
            "Cada pagamento ou recebimento com valor gera uma movimentação igual na conta; cada estorno gera a devolução.",
            Gravidade.Erro, problemasMov));

        // 6) Transferências: 2 movimentações (4 quando estornada), mesmo valor
        var transf = await db.TransferenciasBancarias.AsNoTracking()
            .Select(t => new
            {
                t.Id, t.Data, t.Valor, t.Estornada,
                Normais = movs.Count(m => m.TransferenciaId == t.Id && m.Origem == OrigemMovimentacao.Transferencia && m.Valor == t.Valor),
                Estornos = movs.Count(m => m.TransferenciaId == t.Id && m.Origem == OrigemMovimentacao.EstornoTransferencia && m.Valor == t.Valor),
                Todas = movs.Count(m => m.TransferenciaId == t.Id)
            })
            .Where(t => t.Normais != 2 || t.Estornos != (t.Estornada ? 2 : 0) || t.Todas != (t.Estornada ? 4 : 2))
            .OrderBy(t => t.Id).ToListAsync(ct);
        v.Add(Montar("Transferências entre contas",
            "Toda transferência sai de uma conta e entra na outra pelo mesmo valor; o estorno desfaz os dois lados.",
            Gravidade.Erro,
            transf.Select(t => new Ocorrencia($"Transferência de {R(t.Valor)} em {t.Data:dd/MM/yyyy}",
                $"{t.Todas} movimentações encontradas (esperado {(t.Estornada ? 4 : 2)})", "Transferencias", null)).ToList()));

        // 7) Movimentações antes da data do saldo inicial ficam fora do saldo
        var antes = await movs.Where(m => m.Data < m.ContaBancaria!.DataSaldoInicial)
            .Select(m => new { m.Id, m.Data, m.Descricao, m.Valor, Conta = m.ContaBancaria!.Nome, m.ContaBancariaId, Inicio = m.ContaBancaria.DataSaldoInicial })
            .OrderBy(m => m.Data).ToListAsync(ct);
        v.Add(Montar("Movimentações antes do saldo inicial",
            "Lançamentos com data anterior ao saldo inicial da conta não entram no saldo nem no extrato. Ajuste a data do saldo inicial da conta se eles devem contar.",
            Gravidade.Aviso,
            antes.Select(m => new Ocorrencia($"{m.Descricao} ({R(m.Valor)})",
                $"{m.Data:dd/MM/yyyy}, conta {m.Conta} começa em {m.Inicio:dd/MM/yyyy}", "ContasBancarias", m.ContaBancariaId)).ToList()));

        // 8) Comissões: valor = base × % e lançadas apontam para conta a pagar válida
        var comissoes = await db.Comissoes.AsNoTracking()
            .Where(c => c.Status != StatusComissao.Cancelada)
            .Select(c => new
            {
                c.Id, c.ValorBase, c.Percentual, c.Valor, c.Ajuste, c.Status, c.TituloPagamentoId,
                Titulo = c.Financeiro!.Descricao,
                TituloPagamentoCancelado = c.TituloPagamento != null && c.TituloPagamento.Cancelado
            })
            .ToListAsync(ct);
        var probCom = new List<Ocorrencia>();
        foreach (var c in comissoes.OrderBy(c => c.Id))
        {
            var esperado = Math.Round(c.ValorBase * c.Percentual / 100m, 2, MidpointRounding.AwayFromZero);
            if (c.Ajuste) esperado = -Math.Abs(esperado);
            if (c.Valor != esperado)
                probCom.Add(new Ocorrencia($"Comissão sobre {c.Titulo}", $"Gravada {R(c.Valor)}, base × % = {R(esperado)}", "Comissoes", null));
            if (c.Status == StatusComissao.Lancada && (c.TituloPagamentoId == null || c.TituloPagamentoCancelado))
                probCom.Add(new Ocorrencia($"Comissão sobre {c.Titulo}", "Marcada como lançada, mas sem conta a pagar válida", "Comissoes", null));
        }
        v.Add(Montar("Comissões",
            "O valor de cada comissão é a base vezes o percentual da regra, e as já lançadas precisam ter a conta a pagar ativa.",
            Gravidade.Erro, probCom));

        // 9) Títulos sem categoria ficam como "Sem categoria" na DRE
        var semCategoria = await titulos.Where(f => !f.Cancelado && f.CategoriaFinanceiraId == null)
            .Select(f => new { f.Id, f.Descricao, f.Tipo }).OrderBy(f => f.Id).ToListAsync(ct);
        v.Add(Montar("Lançamentos sem categoria",
            "Sem categoria, o lançamento aparece como \"Sem categoria\" na DRE. Edite e escolha uma categoria.",
            Gravidade.Aviso,
            semCategoria.Select(f => new Ocorrencia(f.Descricao, f.Tipo == TipoFinanceiro.Entrada ? "Conta a receber" : "Conta a pagar", "Financeiro", f.Id)).ToList()));

        return new Resultado(DateTime.UtcNow, v);
    }
}
