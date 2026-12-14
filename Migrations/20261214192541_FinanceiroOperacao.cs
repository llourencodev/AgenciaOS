using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace AgenciaOS.Migrations
{
    /// <inheritdoc />
    public partial class FinanceiroOperacao : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RecorrenciaId",
                table: "Financeiros",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ValorPago",
                table: "Financeiros",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "LiquidacoesFinanceiras",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    FinanceiroId = table.Column<int>(type: "integer", nullable: false),
                    Data = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ValorPrincipal = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Juros = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Desconto = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    ContaBancariaId = table.Column<int>(type: "integer", nullable: false),
                    FormaPagamento = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Observacao = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ChaveIdempotencia = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Estornada = table.Column<bool>(type: "boolean", nullable: false),
                    EstornadaEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    MotivoEstorno = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EstornadaPorId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    CriadoPorId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    CriadoPorNome = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LiquidacoesFinanceiras", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LiquidacoesFinanceiras_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LiquidacoesFinanceiras_ContasBancarias_ContaBancariaId",
                        column: x => x.ContaBancariaId,
                        principalTable: "ContasBancarias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LiquidacoesFinanceiras_Financeiros_FinanceiroId",
                        column: x => x.FinanceiroId,
                        principalTable: "Financeiros",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RecorrenciasFinanceiras",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    Tipo = table.Column<int>(type: "integer", nullable: false),
                    Descricao = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Valor = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    IntervaloMeses = table.Column<int>(type: "integer", nullable: false),
                    InicioCompetencia = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FimCompetencia = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DiaVencimento = table.Column<int>(type: "integer", nullable: false),
                    MesesAposCompetencia = table.Column<int>(type: "integer", nullable: false),
                    CategoriaFinanceiraId = table.Column<int>(type: "integer", nullable: true),
                    CentroCustoId = table.Column<int>(type: "integer", nullable: true),
                    ClienteId = table.Column<int>(type: "integer", nullable: true),
                    FornecedorId = table.Column<int>(type: "integer", nullable: true),
                    ContratoId = table.Column<int>(type: "integer", nullable: true),
                    ContaBancariaId = table.Column<int>(type: "integer", nullable: true),
                    FormaPagamento = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    ResponsavelId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    Observacoes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Ativa = table.Column<bool>(type: "boolean", nullable: false),
                    EncerradaEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CriadoPorId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AtualizadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecorrenciasFinanceiras", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecorrenciasFinanceiras_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecorrenciasFinanceiras_CategoriasFinanceiras_CategoriaFina~",
                        column: x => x.CategoriaFinanceiraId,
                        principalTable: "CategoriasFinanceiras",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecorrenciasFinanceiras_CentrosCusto_CentroCustoId",
                        column: x => x.CentroCustoId,
                        principalTable: "CentrosCusto",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecorrenciasFinanceiras_Clientes_ClienteId",
                        column: x => x.ClienteId,
                        principalTable: "Clientes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecorrenciasFinanceiras_ContasBancarias_ContaBancariaId",
                        column: x => x.ContaBancariaId,
                        principalTable: "ContasBancarias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecorrenciasFinanceiras_Contratos_ContratoId",
                        column: x => x.ContratoId,
                        principalTable: "Contratos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_RecorrenciasFinanceiras_Fornecedores_FornecedorId",
                        column: x => x.FornecedorId,
                        principalTable: "Fornecedores",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TransferenciasBancarias",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    ContaOrigemId = table.Column<int>(type: "integer", nullable: false),
                    ContaDestinoId = table.Column<int>(type: "integer", nullable: false),
                    Data = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Valor = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Descricao = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ChaveIdempotencia = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Estornada = table.Column<bool>(type: "boolean", nullable: false),
                    EstornadaEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    MotivoEstorno = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EstornadaPorId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    CriadoPorId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    CriadoPorNome = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TransferenciasBancarias", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TransferenciasBancarias_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TransferenciasBancarias_ContasBancarias_ContaDestinoId",
                        column: x => x.ContaDestinoId,
                        principalTable: "ContasBancarias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TransferenciasBancarias_ContasBancarias_ContaOrigemId",
                        column: x => x.ContaOrigemId,
                        principalTable: "ContasBancarias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MovimentacoesBancarias",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    ContaBancariaId = table.Column<int>(type: "integer", nullable: false),
                    Data = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Tipo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Valor = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Origem = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Descricao = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    LiquidacaoId = table.Column<int>(type: "integer", nullable: true),
                    TransferenciaId = table.Column<int>(type: "integer", nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovimentacoesBancarias", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MovimentacoesBancarias_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MovimentacoesBancarias_ContasBancarias_ContaBancariaId",
                        column: x => x.ContaBancariaId,
                        principalTable: "ContasBancarias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MovimentacoesBancarias_LiquidacoesFinanceiras_LiquidacaoId",
                        column: x => x.LiquidacaoId,
                        principalTable: "LiquidacoesFinanceiras",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MovimentacoesBancarias_TransferenciasBancarias_Transferenci~",
                        column: x => x.TransferenciaId,
                        principalTable: "TransferenciasBancarias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Financeiros_RecorrenciaId_DataCompetencia",
                table: "Financeiros",
                columns: new[] { "RecorrenciaId", "DataCompetencia" },
                unique: true,
                filter: "\"RecorrenciaId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LiquidacoesFinanceiras_AgenciaId",
                table: "LiquidacoesFinanceiras",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_LiquidacoesFinanceiras_AgenciaId_ChaveIdempotencia",
                table: "LiquidacoesFinanceiras",
                columns: new[] { "AgenciaId", "ChaveIdempotencia" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LiquidacoesFinanceiras_AgenciaId_Data",
                table: "LiquidacoesFinanceiras",
                columns: new[] { "AgenciaId", "Data" });

            migrationBuilder.CreateIndex(
                name: "IX_LiquidacoesFinanceiras_ContaBancariaId",
                table: "LiquidacoesFinanceiras",
                column: "ContaBancariaId");

            migrationBuilder.CreateIndex(
                name: "IX_LiquidacoesFinanceiras_FinanceiroId",
                table: "LiquidacoesFinanceiras",
                column: "FinanceiroId");

            migrationBuilder.CreateIndex(
                name: "IX_MovimentacoesBancarias_AgenciaId",
                table: "MovimentacoesBancarias",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_MovimentacoesBancarias_AgenciaId_ContaBancariaId_Data",
                table: "MovimentacoesBancarias",
                columns: new[] { "AgenciaId", "ContaBancariaId", "Data" });

            migrationBuilder.CreateIndex(
                name: "IX_MovimentacoesBancarias_AgenciaId_Data",
                table: "MovimentacoesBancarias",
                columns: new[] { "AgenciaId", "Data" });

            migrationBuilder.CreateIndex(
                name: "IX_MovimentacoesBancarias_ContaBancariaId",
                table: "MovimentacoesBancarias",
                column: "ContaBancariaId");

            migrationBuilder.CreateIndex(
                name: "IX_MovimentacoesBancarias_LiquidacaoId",
                table: "MovimentacoesBancarias",
                column: "LiquidacaoId");

            migrationBuilder.CreateIndex(
                name: "IX_MovimentacoesBancarias_TransferenciaId",
                table: "MovimentacoesBancarias",
                column: "TransferenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_RecorrenciasFinanceiras_AgenciaId",
                table: "RecorrenciasFinanceiras",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_RecorrenciasFinanceiras_AgenciaId_Ativa",
                table: "RecorrenciasFinanceiras",
                columns: new[] { "AgenciaId", "Ativa" });

            migrationBuilder.CreateIndex(
                name: "IX_RecorrenciasFinanceiras_CategoriaFinanceiraId",
                table: "RecorrenciasFinanceiras",
                column: "CategoriaFinanceiraId");

            migrationBuilder.CreateIndex(
                name: "IX_RecorrenciasFinanceiras_CentroCustoId",
                table: "RecorrenciasFinanceiras",
                column: "CentroCustoId");

            migrationBuilder.CreateIndex(
                name: "IX_RecorrenciasFinanceiras_ClienteId",
                table: "RecorrenciasFinanceiras",
                column: "ClienteId");

            migrationBuilder.CreateIndex(
                name: "IX_RecorrenciasFinanceiras_ContaBancariaId",
                table: "RecorrenciasFinanceiras",
                column: "ContaBancariaId");

            migrationBuilder.CreateIndex(
                name: "IX_RecorrenciasFinanceiras_ContratoId",
                table: "RecorrenciasFinanceiras",
                column: "ContratoId");

            migrationBuilder.CreateIndex(
                name: "IX_RecorrenciasFinanceiras_FornecedorId",
                table: "RecorrenciasFinanceiras",
                column: "FornecedorId");

            migrationBuilder.CreateIndex(
                name: "IX_TransferenciasBancarias_AgenciaId",
                table: "TransferenciasBancarias",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_TransferenciasBancarias_AgenciaId_ChaveIdempotencia",
                table: "TransferenciasBancarias",
                columns: new[] { "AgenciaId", "ChaveIdempotencia" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TransferenciasBancarias_AgenciaId_Data",
                table: "TransferenciasBancarias",
                columns: new[] { "AgenciaId", "Data" });

            migrationBuilder.CreateIndex(
                name: "IX_TransferenciasBancarias_ContaDestinoId",
                table: "TransferenciasBancarias",
                column: "ContaDestinoId");

            migrationBuilder.CreateIndex(
                name: "IX_TransferenciasBancarias_ContaOrigemId",
                table: "TransferenciasBancarias",
                column: "ContaOrigemId");

            migrationBuilder.AddForeignKey(
                name: "FK_Financeiros_RecorrenciasFinanceiras_RecorrenciaId",
                table: "Financeiros",
                column: "RecorrenciaId",
                principalTable: "RecorrenciasFinanceiras",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // ── Conversão dos títulos já pagos para o modelo de liquidações ──
            // 1) Títulos pagos sem conta (baixados antes das contas bancárias): conta "Caixa (lançamentos antigos)" por agência
            migrationBuilder.Sql("""
                INSERT INTO "ContasBancarias" ("AgenciaId", "Nome", "Tipo", "SaldoInicial", "DataSaldoInicial", "Ativa", "CriadoEm")
                SELECT f."AgenciaId", 'Caixa (lançamentos antigos)', 'Caixa', 0, MIN(COALESCE(f."DataPagamento", f."DataVencimento")), TRUE, NOW()
                FROM "Financeiros" f
                WHERE f."Pago" AND f."ContaBancariaId" IS NULL
                GROUP BY f."AgenciaId";
                """);
            migrationBuilder.Sql("""
                UPDATE "Financeiros" f SET "ContaBancariaId" = c."Id"
                FROM "ContasBancarias" c
                WHERE f."Pago" AND f."ContaBancariaId" IS NULL AND c."AgenciaId" = f."AgenciaId" AND c."Nome" = 'Caixa (lançamentos antigos)';
                """);
            // 2) Uma liquidação por título pago, na data do pagamento, pelo valor total
            migrationBuilder.Sql("""
                INSERT INTO "LiquidacoesFinanceiras" ("AgenciaId", "FinanceiroId", "Data", "ValorPrincipal", "Juros", "Desconto", "ContaBancariaId",
                    "FormaPagamento", "Observacao", "ChaveIdempotencia", "Estornada", "CriadoEm")
                SELECT f."AgenciaId", f."Id", COALESCE(f."DataPagamento", f."DataVencimento"), f."Valor" - f."Desconto" + f."Juros", 0, 0, f."ContaBancariaId",
                    f."FormaPagamento", 'Baixa registrada antes dos pagamentos parciais', 'migracao-' || f."Id", FALSE, f."AtualizadoEm"
                FROM "Financeiros" f
                WHERE f."Pago";
                """);
            // 3) A movimentação bancária de cada liquidação convertida
            migrationBuilder.Sql("""
                INSERT INTO "MovimentacoesBancarias" ("AgenciaId", "ContaBancariaId", "Data", "Tipo", "Valor", "Origem", "Descricao", "LiquidacaoId", "CriadoEm")
                SELECT l."AgenciaId", l."ContaBancariaId", l."Data", CASE WHEN f."Tipo" = 0 THEN 'Entrada' ELSE 'Saida' END, l."ValorPrincipal", 'Liquidacao',
                    LEFT(CASE WHEN f."Tipo" = 0 THEN 'Recebimento: ' ELSE 'Pagamento: ' END || f."Descricao", 400), l."Id", l."CriadoEm"
                FROM "LiquidacoesFinanceiras" l
                JOIN "Financeiros" f ON f."Id" = l."FinanceiroId"
                WHERE l."ChaveIdempotencia" LIKE 'migracao-%' AND l."ValorPrincipal" > 0;
                """);
            // 4) Total liquidado no título
            migrationBuilder.Sql("""
                UPDATE "Financeiros" SET "ValorPago" = "Valor" - "Desconto" + "Juros", "DataPagamento" = COALESCE("DataPagamento", "DataVencimento")
                WHERE "Pago";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Financeiros_RecorrenciasFinanceiras_RecorrenciaId",
                table: "Financeiros");

            migrationBuilder.DropTable(
                name: "MovimentacoesBancarias");

            migrationBuilder.DropTable(
                name: "RecorrenciasFinanceiras");

            migrationBuilder.DropTable(
                name: "LiquidacoesFinanceiras");

            migrationBuilder.DropTable(
                name: "TransferenciasBancarias");

            migrationBuilder.DropIndex(
                name: "IX_Financeiros_RecorrenciaId_DataCompetencia",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "RecorrenciaId",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "ValorPago",
                table: "Financeiros");
        }
    }
}
