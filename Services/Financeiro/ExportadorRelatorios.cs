using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AgenciaOS.Services.Financeiro;

public enum TipoColuna { Texto, Data, Moeda, Percentual, Numero }

public record ColunaRelatorio(string Titulo, TipoColuna Tipo = TipoColuna.Texto, bool Somar = false);

/// <summary>Estilo de uma linha: normal, grupo (negrito com fundo), subtotal (negrito destacado) ou secundária (itálico).</summary>
public enum EstiloLinha { Normal, Grupo, Subtotal, Secundaria }

/// <summary>
/// Relatório já calculado, pronto para virar planilha ou PDF. Os valores são os mesmos das telas
/// (vêm dos mesmos serviços); o exportador só formata.
/// </summary>
public class TabelaRelatorio
{
    public string Titulo { get; init; } = "";
    public string? Subtitulo { get; init; }
    public List<(string Nome, string Valor)> Filtros { get; init; } = [];
    public List<ColunaRelatorio> Colunas { get; init; } = [];
    public List<(object?[] Valores, EstiloLinha Estilo)> Linhas { get; } = [];
    /// <summary>Linha de totais: colunas com Somar = soma das linhas normais; pode ser substituída.</summary>
    public object?[]? Totais { get; set; }
    public string? Rodape { get; init; }
    public bool Paisagem { get; init; }
    /// <summary>Tabelas extras (ex.: resumo por faixa), mostradas antes da principal.</summary>
    public List<TabelaRelatorio> Resumos { get; } = [];

    public void Adicionar(EstiloLinha estilo, params object?[] valores) => Linhas.Add((valores, estilo));
    public void Adicionar(params object?[] valores) => Linhas.Add((valores, EstiloLinha.Normal));

    /// <summary>Calcula a linha de totais somando as colunas marcadas (só linhas normais), com o rótulo na primeira coluna.</summary>
    public TabelaRelatorio ComTotais(string rotulo = "Total")
    {
        if (!Colunas.Any(c => c.Somar)) return this;
        var t = new object?[Colunas.Count];
        t[0] = rotulo;
        for (var i = 0; i < Colunas.Count; i++)
            if (Colunas[i].Somar)
                t[i] = Linhas.Where(l => l.Estilo == EstiloLinha.Normal).Sum(l => l.Valores[i] is decimal d ? d : l.Valores[i] is int n ? n : 0m);
        Totais = t;
        return this;
    }
}

/// <summary>Gera .xlsx (ClosedXML, licença MIT) e .pdf (QuestPDF Community) a partir de uma <see cref="TabelaRelatorio"/>.</summary>
public static class ExportadorRelatorios
{
    private static readonly CultureInfo Pt = DataFinanceira.PtBr;
    public const string MimeExcel = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string MimePdf = "application/pdf";
    public const int MaxLinhas = 20000;

    static ExportadorRelatorios()
    {
        // Licença Community: gratuita para empresas com receita bruta anual abaixo de US$ 1 milhão (mesma usada no relatório de marketing).
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static string NomeArquivo(TabelaRelatorio t, string extensao)
    {
        var baseNome = t.Titulo.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in baseNome)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : '-');
        }
        var nome = string.Join('-', sb.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));
        return $"{(nome.Length > 0 ? nome : "relatorio")}-{DateTime.UtcNow.AddHours(-3):yyyyMMdd-HHmm}.{extensao}";
    }

    private static string Texto(object? v, TipoColuna tipo) => v switch
    {
        null => "",
        decimal d when tipo == TipoColuna.Moeda => d.ToString("#,##0.00;-#,##0.00", Pt),
        decimal d when tipo == TipoColuna.Percentual => d.ToString("0.#", Pt) + "%",
        decimal d => d.ToString("#,##0.##", Pt),
        int n => n.ToString("#,##0", Pt),
        DateTime dt => dt.ToString("dd/MM/yyyy"),
        bool b => b ? "Sim" : "Não",
        _ => v.ToString() ?? ""
    };

    // ── Excel ─────────────────────────────────────────────────────────

    public static byte[] Excel(TabelaRelatorio t, string nomeAgencia)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(Aba(t.Titulo));
        var linha = 1;
        ws.Cell(linha, 1).Value = t.Titulo;
        ws.Cell(linha, 1).Style.Font.SetBold().Font.SetFontSize(14);
        linha++;
        ws.Cell(linha, 1).Value = $"{nomeAgencia} · gerado em {DateTime.UtcNow.AddHours(-3):dd/MM/yyyy HH:mm}";
        ws.Cell(linha, 1).Style.Font.SetFontColor(XLColor.Gray);
        if (!string.IsNullOrEmpty(t.Subtitulo)) { linha++; ws.Cell(linha, 1).Value = t.Subtitulo; }
        foreach (var (nome, valor) in t.Filtros)
        {
            linha++;
            ws.Cell(linha, 1).Value = nome;
            ws.Cell(linha, 1).Style.Font.SetBold();
            ws.Cell(linha, 2).Value = valor;
        }
        linha += 2;

        foreach (var r in t.Resumos)
        {
            ws.Cell(linha, 1).Value = r.Titulo;
            ws.Cell(linha, 1).Style.Font.SetBold();
            linha = EscreverTabela(ws, r, linha + 1) + 2;
        }
        var fim = EscreverTabela(ws, t, linha, congelar: true);
        if (!string.IsNullOrEmpty(t.Rodape))
        {
            ws.Cell(fim + 2, 1).Value = t.Rodape;
            ws.Cell(fim + 2, 1).Style.Font.SetItalic().Font.SetFontColor(XLColor.Gray);
        }
        ws.Columns(1, Math.Max(1, t.Colunas.Count)).AdjustToContents(1, Math.Min(fim, 2000), 8, 60);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static string Aba(string titulo)
    {
        var s = new string(titulo.Where(c => !"[]:*?/\\".Contains(c)).ToArray());
        return s.Length > 31 ? s[..31] : s.Length == 0 ? "Relatório" : s;
    }

    /// <summary>Escreve cabeçalho, linhas e totais a partir da linha indicada; devolve a última linha escrita.</summary>
    private static int EscreverTabela(IXLWorksheet ws, TabelaRelatorio t, int linha, bool congelar = false)
    {
        var cab = linha;
        for (var c = 0; c < t.Colunas.Count; c++)
        {
            var cell = ws.Cell(linha, c + 1);
            cell.Value = t.Colunas[c].Titulo;
            cell.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#EEF2FF"));
            if (t.Colunas[c].Tipo is TipoColuna.Moeda or TipoColuna.Percentual or TipoColuna.Numero) cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
        }
        if (congelar) ws.SheetView.FreezeRows(cab);
        foreach (var (valores, estilo) in t.Linhas.Take(MaxLinhas))
        {
            linha++;
            Escrever(ws, t, linha, valores);
            var faixa = ws.Range(linha, 1, linha, t.Colunas.Count);
            switch (estilo)
            {
                case EstiloLinha.Grupo: faixa.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#F8FAFC")); break;
                case EstiloLinha.Subtotal: faixa.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#EEF2FF")); break;
                case EstiloLinha.Secundaria: faixa.Style.Font.SetItalic().Font.SetFontColor(XLColor.Gray); break;
            }
        }
        if (t.Totais != null)
        {
            linha++;
            Escrever(ws, t, linha, t.Totais);
            var faixa = ws.Range(linha, 1, linha, t.Colunas.Count);
            faixa.Style.Font.SetBold().Border.SetTopBorder(XLBorderStyleValues.Thin);
        }
        if (t.Linhas.Count > 0 && t.Colunas.Count > 0)
            ws.Range(cab, 1, linha, t.Colunas.Count).SetAutoFilter(false);
        return linha;
    }

    private static void Escrever(IXLWorksheet ws, TabelaRelatorio t, int linha, object?[] valores)
    {
        for (var c = 0; c < t.Colunas.Count && c < valores.Length; c++)
        {
            var cell = ws.Cell(linha, c + 1);
            var tipo = t.Colunas[c].Tipo;
            switch (valores[c])
            {
                case null: break;
                case decimal d when tipo == TipoColuna.Percentual:
                    cell.Value = d / 100m;
                    cell.Style.NumberFormat.Format = "0.0%";
                    break;
                case decimal d:
                    cell.Value = d;
                    cell.Style.NumberFormat.Format = tipo == TipoColuna.Moeda ? "#,##0.00;[Red]-#,##0.00" : "#,##0.##";
                    break;
                case int n: cell.Value = n; break;
                case DateTime dt:
                    cell.Value = dt.Date;
                    cell.Style.NumberFormat.Format = "dd/mm/yyyy";
                    break;
                case bool b: cell.Value = b ? "Sim" : "Não"; break;
                default: cell.Value = valores[c]!.ToString(); break;
            }
        }
    }

    // ── PDF ───────────────────────────────────────────────────────────

    public static byte[] Pdf(TabelaRelatorio t, string nomeAgencia)
    {
        var cor = Color.FromHex("#6366F1");
        var paisagem = t.Paisagem || t.Colunas.Count > 8;
        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(paisagem ? PageSizes.A4.Landscape() : PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(s => s.FontSize(t.Colunas.Count > 10 ? 7f : 8.5f).FontColor("#1e293b"));

                page.Header().Column(h =>
                {
                    h.Item().Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text(t.Titulo).FontSize(16).Bold().FontColor(cor);
                            if (!string.IsNullOrEmpty(t.Subtitulo)) c.Item().Text(t.Subtitulo).FontSize(9).FontColor("#64748b");
                        });
                        row.ConstantItem(170).AlignRight().Text($"{nomeAgencia}\nGerado em {DateTime.UtcNow.AddHours(-3):dd/MM/yyyy HH:mm}").FontSize(7.5f).FontColor("#94a3b8");
                    });
                    if (t.Filtros.Count > 0)
                        h.Item().PaddingTop(4).Text(string.Join("   ·   ", t.Filtros.Select(f => $"{f.Nome}: {f.Valor}"))).FontSize(7.5f).FontColor("#475569");
                    h.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(cor);
                });

                page.Content().PaddingTop(8).Column(col =>
                {
                    col.Spacing(10);
                    foreach (var r in t.Resumos)
                    {
                        col.Item().Text(r.Titulo).Bold().FontSize(9.5f);
                        col.Item().Element(e => Tabela(e, r));
                    }
                    col.Item().Element(e => Tabela(e, t));
                    if (t.Linhas.Count > MaxLinhas)
                        col.Item().Text($"Mostrando as primeiras {MaxLinhas:N0} linhas de {t.Linhas.Count:N0}. Use a planilha para o restante.").FontColor("#b45309");
                    if (!string.IsNullOrEmpty(t.Rodape)) col.Item().Text(t.Rodape).FontSize(7.5f).Italic().FontColor("#64748b");
                });

                page.Footer().AlignRight().Text(x =>
                {
                    x.Span("Página ").FontSize(7.5f).FontColor("#94a3b8");
                    x.CurrentPageNumber().FontSize(7.5f).FontColor("#94a3b8");
                    x.Span(" de ").FontSize(7.5f).FontColor("#94a3b8");
                    x.TotalPages().FontSize(7.5f).FontColor("#94a3b8");
                });
            });
        }).GeneratePdf();
    }

    private static void Tabela(IContainer container, TabelaRelatorio t)
    {
        bool Numerica(int i) => t.Colunas[i].Tipo is TipoColuna.Moeda or TipoColuna.Percentual or TipoColuna.Numero;
        container.Table(table =>
        {
            table.ColumnsDefinition(cols =>
            {
                for (var i = 0; i < t.Colunas.Count; i++)
                {
                    if (i == 0 || t.Colunas[i].Tipo == TipoColuna.Texto) cols.RelativeColumn(i == 0 ? 2.2f : 1.6f);
                    else cols.RelativeColumn(1);
                }
            });
            table.Header(header =>
            {
                for (var i = 0; i < t.Colunas.Count; i++)
                {
                    var c = header.Cell().Background("#EEF2FF").PaddingVertical(4).PaddingHorizontal(3);
                    (Numerica(i) ? c.AlignRight() : c).Text(t.Colunas[i].Titulo).Bold();
                }
            });

            void Linha(object?[] valores, EstiloLinha estilo, bool total = false)
            {
                var fundo = estilo switch { EstiloLinha.Grupo => "#F8FAFC", EstiloLinha.Subtotal => "#EEF2FF", _ => "#FFFFFF" };
                for (var i = 0; i < t.Colunas.Count; i++)
                {
                    var v = i < valores.Length ? valores[i] : null;
                    var cell = table.Cell().Background(fundo).BorderBottom(total ? 0 : 0.5f).BorderTop(total ? 1 : 0).BorderColor("#E2E8F0")
                        .PaddingVertical(3).PaddingHorizontal(3);
                    var texto = (Numerica(i) ? cell.AlignRight() : cell).Text(Texto(v, t.Colunas[i].Tipo));
                    if (estilo is EstiloLinha.Grupo or EstiloLinha.Subtotal || total) texto.Bold();
                    if (estilo == EstiloLinha.Secundaria) texto.Italic().FontColor("#64748b");
                    else if (v is decimal d && d < 0 && t.Colunas[i].Tipo == TipoColuna.Moeda) texto.FontColor("#DC2626");
                }
            }
            foreach (var (valores, estilo) in t.Linhas.Take(MaxLinhas)) Linha(valores, estilo);
            if (t.Totais != null) Linha(t.Totais, EstiloLinha.Normal, total: true);
        });
    }
}
