using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace AgenciaOS.Migrations
{
    /// <inheritdoc />
    public partial class FinanceiroGestao : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "OrcamentoId",
                table: "Financeiros",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Orcamentos",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    Nome = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ClienteId = table.Column<int>(type: "integer", nullable: true),
                    CentroCustoId = table.Column<int>(type: "integer", nullable: true),
                    ContratoId = table.Column<int>(type: "integer", nullable: true),
                    ResponsavelId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    DataInicio = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DataFim = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Observacoes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CriadoPorId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    AtualizadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Versao = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Orcamentos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Orcamentos_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Orcamentos_AspNetUsers_ResponsavelId",
                        column: x => x.ResponsavelId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Orcamentos_CentrosCusto_CentroCustoId",
                        column: x => x.CentroCustoId,
                        principalTable: "CentrosCusto",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Orcamentos_Clientes_ClienteId",
                        column: x => x.ClienteId,
                        principalTable: "Clientes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Orcamentos_Contratos_ContratoId",
                        column: x => x.ContratoId,
                        principalTable: "Contratos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "HistoricosOrcamento",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    OrcamentoId = table.Column<int>(type: "integer", nullable: false),
                    Quando = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UsuarioId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    UsuarioNome = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Acao = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Detalhes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HistoricosOrcamento", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HistoricosOrcamento_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HistoricosOrcamento_Orcamentos_OrcamentoId",
                        column: x => x.OrcamentoId,
                        principalTable: "Orcamentos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrcamentoItens",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    OrcamentoId = table.Column<int>(type: "integer", nullable: false),
                    Tipo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    CategoriaFinanceiraId = table.Column<int>(type: "integer", nullable: false),
                    Descricao = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ValorPrevisto = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrcamentoItens", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrcamentoItens_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrcamentoItens_CategoriasFinanceiras_CategoriaFinanceiraId",
                        column: x => x.CategoriaFinanceiraId,
                        principalTable: "CategoriasFinanceiras",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_OrcamentoItens_Orcamentos_OrcamentoId",
                        column: x => x.OrcamentoId,
                        principalTable: "Orcamentos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RegrasComissao",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    Nome = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    UsuarioId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    Percentual = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    ClienteId = table.Column<int>(type: "integer", nullable: true),
                    ContratoId = table.Column<int>(type: "integer", nullable: true),
                    CategoriaFinanceiraId = table.Column<int>(type: "integer", nullable: true),
                    OrcamentoId = table.Column<int>(type: "integer", nullable: true),
                    DataInicio = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DataFim = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Ativa = table.Column<bool>(type: "boolean", nullable: false),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CriadoPorId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegrasComissao", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RegrasComissao_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RegrasComissao_AspNetUsers_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RegrasComissao_CategoriasFinanceiras_CategoriaFinanceiraId",
                        column: x => x.CategoriaFinanceiraId,
                        principalTable: "CategoriasFinanceiras",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RegrasComissao_Clientes_ClienteId",
                        column: x => x.ClienteId,
                        principalTable: "Clientes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RegrasComissao_Contratos_ContratoId",
                        column: x => x.ContratoId,
                        principalTable: "Contratos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RegrasComissao_Orcamentos_OrcamentoId",
                        column: x => x.OrcamentoId,
                        principalTable: "Orcamentos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Comissoes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    RegraComissaoId = table.Column<int>(type: "integer", nullable: false),
                    UsuarioId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    LiquidacaoId = table.Column<int>(type: "integer", nullable: false),
                    FinanceiroId = table.Column<int>(type: "integer", nullable: false),
                    DataReferencia = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ValorBase = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Percentual = table.Column<decimal>(type: "numeric(7,4)", precision: 7, scale: 4, nullable: false),
                    Valor = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Ajuste = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    AprovadaEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AprovadaPorId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    TituloPagamentoId = table.Column<int>(type: "integer", nullable: true),
                    CanceladaEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    MotivoCancelamento = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Comissoes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Comissoes_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Comissoes_AspNetUsers_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Comissoes_Financeiros_FinanceiroId",
                        column: x => x.FinanceiroId,
                        principalTable: "Financeiros",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Comissoes_Financeiros_TituloPagamentoId",
                        column: x => x.TituloPagamentoId,
                        principalTable: "Financeiros",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Comissoes_LiquidacoesFinanceiras_LiquidacaoId",
                        column: x => x.LiquidacaoId,
                        principalTable: "LiquidacoesFinanceiras",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Comissoes_RegrasComissao_RegraComissaoId",
                        column: x => x.RegraComissaoId,
                        principalTable: "RegrasComissao",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Financeiros_OrcamentoId",
                table: "Financeiros",
                column: "OrcamentoId");

            migrationBuilder.CreateIndex(
                name: "IX_Comissoes_AgenciaId",
                table: "Comissoes",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_Comissoes_AgenciaId_Status_UsuarioId",
                table: "Comissoes",
                columns: new[] { "AgenciaId", "Status", "UsuarioId" });

            migrationBuilder.CreateIndex(
                name: "IX_Comissoes_FinanceiroId",
                table: "Comissoes",
                column: "FinanceiroId");

            migrationBuilder.CreateIndex(
                name: "IX_Comissoes_LiquidacaoId",
                table: "Comissoes",
                column: "LiquidacaoId");

            migrationBuilder.CreateIndex(
                name: "IX_Comissoes_RegraComissaoId_LiquidacaoId_Ajuste",
                table: "Comissoes",
                columns: new[] { "RegraComissaoId", "LiquidacaoId", "Ajuste" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Comissoes_TituloPagamentoId",
                table: "Comissoes",
                column: "TituloPagamentoId");

            migrationBuilder.CreateIndex(
                name: "IX_Comissoes_UsuarioId",
                table: "Comissoes",
                column: "UsuarioId");

            migrationBuilder.CreateIndex(
                name: "IX_HistoricosOrcamento_AgenciaId",
                table: "HistoricosOrcamento",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_HistoricosOrcamento_OrcamentoId",
                table: "HistoricosOrcamento",
                column: "OrcamentoId");

            migrationBuilder.CreateIndex(
                name: "IX_OrcamentoItens_AgenciaId",
                table: "OrcamentoItens",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_OrcamentoItens_CategoriaFinanceiraId",
                table: "OrcamentoItens",
                column: "CategoriaFinanceiraId");

            migrationBuilder.CreateIndex(
                name: "IX_OrcamentoItens_OrcamentoId",
                table: "OrcamentoItens",
                column: "OrcamentoId");

            migrationBuilder.CreateIndex(
                name: "IX_Orcamentos_AgenciaId",
                table: "Orcamentos",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_Orcamentos_AgenciaId_Status",
                table: "Orcamentos",
                columns: new[] { "AgenciaId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Orcamentos_CentroCustoId",
                table: "Orcamentos",
                column: "CentroCustoId");

            migrationBuilder.CreateIndex(
                name: "IX_Orcamentos_ClienteId",
                table: "Orcamentos",
                column: "ClienteId");

            migrationBuilder.CreateIndex(
                name: "IX_Orcamentos_ContratoId",
                table: "Orcamentos",
                column: "ContratoId");

            migrationBuilder.CreateIndex(
                name: "IX_Orcamentos_ResponsavelId",
                table: "Orcamentos",
                column: "ResponsavelId");

            migrationBuilder.CreateIndex(
                name: "IX_RegrasComissao_AgenciaId",
                table: "RegrasComissao",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_RegrasComissao_AgenciaId_Ativa",
                table: "RegrasComissao",
                columns: new[] { "AgenciaId", "Ativa" });

            migrationBuilder.CreateIndex(
                name: "IX_RegrasComissao_CategoriaFinanceiraId",
                table: "RegrasComissao",
                column: "CategoriaFinanceiraId");

            migrationBuilder.CreateIndex(
                name: "IX_RegrasComissao_ClienteId",
                table: "RegrasComissao",
                column: "ClienteId");

            migrationBuilder.CreateIndex(
                name: "IX_RegrasComissao_ContratoId",
                table: "RegrasComissao",
                column: "ContratoId");

            migrationBuilder.CreateIndex(
                name: "IX_RegrasComissao_OrcamentoId",
                table: "RegrasComissao",
                column: "OrcamentoId");

            migrationBuilder.CreateIndex(
                name: "IX_RegrasComissao_UsuarioId",
                table: "RegrasComissao",
                column: "UsuarioId");

            migrationBuilder.AddForeignKey(
                name: "FK_Financeiros_Orcamentos_OrcamentoId",
                table: "Financeiros",
                column: "OrcamentoId",
                principalTable: "Orcamentos",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Financeiros_Orcamentos_OrcamentoId",
                table: "Financeiros");

            migrationBuilder.DropTable(
                name: "Comissoes");

            migrationBuilder.DropTable(
                name: "HistoricosOrcamento");

            migrationBuilder.DropTable(
                name: "OrcamentoItens");

            migrationBuilder.DropTable(
                name: "RegrasComissao");

            migrationBuilder.DropTable(
                name: "Orcamentos");

            migrationBuilder.DropIndex(
                name: "IX_Financeiros_OrcamentoId",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "OrcamentoId",
                table: "Financeiros");
        }
    }
}
