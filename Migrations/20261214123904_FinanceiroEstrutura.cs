using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace AgenciaOS.Migrations
{
    /// <inheritdoc />
    public partial class FinanceiroEstrutura : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AtualizadoEm",
                table: "Financeiros",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<bool>(
                name: "Cancelado",
                table: "Financeiros",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "CanceladoEm",
                table: "Financeiros",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CanceladoPorId",
                table: "Financeiros",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CategoriaFinanceiraId",
                table: "Financeiros",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CentroCustoId",
                table: "Financeiros",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ContaBancariaId",
                table: "Financeiros",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ContratoId",
                table: "Financeiros",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DataCompetencia",
                table: "Financeiros",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<DateTime>(
                name: "DataEmissao",
                table: "Financeiros",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Desconto",
                table: "Financeiros",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "FormaPagamento",
                table: "Financeiros",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FornecedorId",
                table: "Financeiros",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Juros",
                table: "Financeiros",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "MotivoCancelamento",
                table: "Financeiros",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NumeroDocumento",
                table: "Financeiros",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "Versao",
                table: "Financeiros",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "PermissoesFinanceiro",
                table: "AspNetUsers",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AnexosFinanceiros",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    FinanceiroId = table.Column<int>(type: "integer", nullable: false),
                    NomeOriginal = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ChaveArmazenamento = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Provedor = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TipoMime = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    TamanhoBytes = table.Column<long>(type: "bigint", nullable: false),
                    HashSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    EnviadoPorId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnexosFinanceiros", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AnexosFinanceiros_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AnexosFinanceiros_Financeiros_FinanceiroId",
                        column: x => x.FinanceiroId,
                        principalTable: "Financeiros",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CategoriasFinanceiras",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    Nome = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Tipo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    GrupoDre = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CategoriaPaiId = table.Column<int>(type: "integer", nullable: true),
                    Ativa = table.Column<bool>(type: "boolean", nullable: false),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CategoriasFinanceiras", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CategoriasFinanceiras_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CategoriasFinanceiras_CategoriasFinanceiras_CategoriaPaiId",
                        column: x => x.CategoriaPaiId,
                        principalTable: "CategoriasFinanceiras",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CentrosCusto",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    Nome = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Codigo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Descricao = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Ativo = table.Column<bool>(type: "boolean", nullable: false),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CentrosCusto", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CentrosCusto_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ContasBancarias",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    Nome = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Instituicao = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CodigoBanco = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    AgenciaNumero = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    NumeroConta = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SaldoInicial = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    DataSaldoInicial = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Ativa = table.Column<bool>(type: "boolean", nullable: false),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContasBancarias", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ContasBancarias_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Fornecedores",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    Nome = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Documento = table.Column<string>(type: "character varying(18)", maxLength: 18, nullable: true),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Telefone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Contato = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ChavePix = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    Observacoes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Ativo = table.Column<bool>(type: "boolean", nullable: false),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Fornecedores", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Fornecedores_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "HistoricosFinanceiros",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AgenciaId = table.Column<int>(type: "integer", nullable: false),
                    FinanceiroId = table.Column<int>(type: "integer", nullable: false),
                    Quando = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UsuarioId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    UsuarioNome = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Acao = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Detalhes = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HistoricosFinanceiros", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HistoricosFinanceiros_Agencias_AgenciaId",
                        column: x => x.AgenciaId,
                        principalTable: "Agencias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_HistoricosFinanceiros_Financeiros_FinanceiroId",
                        column: x => x.FinanceiroId,
                        principalTable: "Financeiros",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Financeiros_AgenciaId_Tipo_DataCompetencia",
                table: "Financeiros",
                columns: new[] { "AgenciaId", "Tipo", "DataCompetencia" });

            migrationBuilder.CreateIndex(
                name: "IX_Financeiros_AgenciaId_Tipo_DataVencimento",
                table: "Financeiros",
                columns: new[] { "AgenciaId", "Tipo", "DataVencimento" });

            migrationBuilder.CreateIndex(
                name: "IX_Financeiros_CategoriaFinanceiraId",
                table: "Financeiros",
                column: "CategoriaFinanceiraId");

            migrationBuilder.CreateIndex(
                name: "IX_Financeiros_CentroCustoId",
                table: "Financeiros",
                column: "CentroCustoId");

            migrationBuilder.CreateIndex(
                name: "IX_Financeiros_ContaBancariaId",
                table: "Financeiros",
                column: "ContaBancariaId");

            migrationBuilder.CreateIndex(
                name: "IX_Financeiros_ContratoId",
                table: "Financeiros",
                column: "ContratoId");

            migrationBuilder.CreateIndex(
                name: "IX_Financeiros_FornecedorId",
                table: "Financeiros",
                column: "FornecedorId");

            migrationBuilder.CreateIndex(
                name: "IX_Financeiros_GrupoParcelamentoId",
                table: "Financeiros",
                column: "GrupoParcelamentoId");

            migrationBuilder.CreateIndex(
                name: "IX_AnexosFinanceiros_AgenciaId",
                table: "AnexosFinanceiros",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_AnexosFinanceiros_FinanceiroId",
                table: "AnexosFinanceiros",
                column: "FinanceiroId");

            migrationBuilder.CreateIndex(
                name: "IX_CategoriasFinanceiras_AgenciaId",
                table: "CategoriasFinanceiras",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_CategoriasFinanceiras_AgenciaId_Tipo_Nome",
                table: "CategoriasFinanceiras",
                columns: new[] { "AgenciaId", "Tipo", "Nome" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CategoriasFinanceiras_CategoriaPaiId",
                table: "CategoriasFinanceiras",
                column: "CategoriaPaiId");

            migrationBuilder.CreateIndex(
                name: "IX_CentrosCusto_AgenciaId",
                table: "CentrosCusto",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_CentrosCusto_AgenciaId_Nome",
                table: "CentrosCusto",
                columns: new[] { "AgenciaId", "Nome" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ContasBancarias_AgenciaId",
                table: "ContasBancarias",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_Fornecedores_AgenciaId",
                table: "Fornecedores",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_Fornecedores_AgenciaId_Nome",
                table: "Fornecedores",
                columns: new[] { "AgenciaId", "Nome" });

            migrationBuilder.CreateIndex(
                name: "IX_HistoricosFinanceiros_AgenciaId",
                table: "HistoricosFinanceiros",
                column: "AgenciaId");

            migrationBuilder.CreateIndex(
                name: "IX_HistoricosFinanceiros_FinanceiroId_Quando",
                table: "HistoricosFinanceiros",
                columns: new[] { "FinanceiroId", "Quando" });

            migrationBuilder.AddForeignKey(
                name: "FK_Financeiros_CategoriasFinanceiras_CategoriaFinanceiraId",
                table: "Financeiros",
                column: "CategoriaFinanceiraId",
                principalTable: "CategoriasFinanceiras",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Financeiros_CentrosCusto_CentroCustoId",
                table: "Financeiros",
                column: "CentroCustoId",
                principalTable: "CentrosCusto",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Financeiros_ContasBancarias_ContaBancariaId",
                table: "Financeiros",
                column: "ContaBancariaId",
                principalTable: "ContasBancarias",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Financeiros_Contratos_ContratoId",
                table: "Financeiros",
                column: "ContratoId",
                principalTable: "Contratos",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Financeiros_Fornecedores_FornecedorId",
                table: "Financeiros",
                column: "FornecedorId",
                principalTable: "Fornecedores",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
                    // Dados existentes: competência = vencimento (era a única data que existia);
            // última alteração = criação. As categorias novas são atribuídas pelo FinanceiroService
            // na primeira visita da agência ao financeiro (depende das categorias padrão da agência).
            migrationBuilder.Sql("""UPDATE "Financeiros" SET "DataCompetencia" = "DataVencimento", "AtualizadoEm" = "CriadoEm";""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Financeiros_CategoriasFinanceiras_CategoriaFinanceiraId",
                table: "Financeiros");

            migrationBuilder.DropForeignKey(
                name: "FK_Financeiros_CentrosCusto_CentroCustoId",
                table: "Financeiros");

            migrationBuilder.DropForeignKey(
                name: "FK_Financeiros_ContasBancarias_ContaBancariaId",
                table: "Financeiros");

            migrationBuilder.DropForeignKey(
                name: "FK_Financeiros_Contratos_ContratoId",
                table: "Financeiros");

            migrationBuilder.DropForeignKey(
                name: "FK_Financeiros_Fornecedores_FornecedorId",
                table: "Financeiros");

            migrationBuilder.DropTable(
                name: "AnexosFinanceiros");

            migrationBuilder.DropTable(
                name: "CategoriasFinanceiras");

            migrationBuilder.DropTable(
                name: "CentrosCusto");

            migrationBuilder.DropTable(
                name: "ContasBancarias");

            migrationBuilder.DropTable(
                name: "Fornecedores");

            migrationBuilder.DropTable(
                name: "HistoricosFinanceiros");

            migrationBuilder.DropIndex(
                name: "IX_Financeiros_AgenciaId_Tipo_DataCompetencia",
                table: "Financeiros");

            migrationBuilder.DropIndex(
                name: "IX_Financeiros_AgenciaId_Tipo_DataVencimento",
                table: "Financeiros");

            migrationBuilder.DropIndex(
                name: "IX_Financeiros_CategoriaFinanceiraId",
                table: "Financeiros");

            migrationBuilder.DropIndex(
                name: "IX_Financeiros_CentroCustoId",
                table: "Financeiros");

            migrationBuilder.DropIndex(
                name: "IX_Financeiros_ContaBancariaId",
                table: "Financeiros");

            migrationBuilder.DropIndex(
                name: "IX_Financeiros_ContratoId",
                table: "Financeiros");

            migrationBuilder.DropIndex(
                name: "IX_Financeiros_FornecedorId",
                table: "Financeiros");

            migrationBuilder.DropIndex(
                name: "IX_Financeiros_GrupoParcelamentoId",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "AtualizadoEm",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "Cancelado",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "CanceladoEm",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "CanceladoPorId",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "CategoriaFinanceiraId",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "CentroCustoId",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "ContaBancariaId",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "ContratoId",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "DataCompetencia",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "DataEmissao",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "Desconto",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "FormaPagamento",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "FornecedorId",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "Juros",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "MotivoCancelamento",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "NumeroDocumento",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "Versao",
                table: "Financeiros");

            migrationBuilder.DropColumn(
                name: "PermissoesFinanceiro",
                table: "AspNetUsers");
        }
    }
}
