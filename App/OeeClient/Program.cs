using System;
using System.Globalization;
using Npgsql;

namespace OeeClient
{
    class Program
    {
        // Ajusta a Password e o nome da Database conforme a tua instancia local do PostgreSQL
        private const string ConnectionString =
            "Host=localhost;Port=5432;Username=postgres;Password=0202ehoradesair;Database=OEE";

        private static int? _idUtilizadorAtual = null;
        private static string _nomeAtual = "";
        private static string _perfilAtual = "";

        static void Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.WriteLine("==============================================");
            Console.WriteLine("   SISTEMA DE MONITORIZACAO OEE (C# + PGSQL)  ");
            Console.WriteLine("==============================================");

            if (!TestarLigacao())
            {
                Console.WriteLine("\nVerifica a ConnectionString no topo do Program.cs e se o PostgreSQL esta ativo.");
                return;
            }

            while (true)
            {
                Console.WriteLine("\n--- MENU PRINCIPAL ---");
                Console.WriteLine(_idUtilizadorAtual.HasValue
                    ? $"Sessao ativa: {_nomeAtual} ({_perfilAtual})"
                    : "Sessao: Nao autenticado");
                Console.WriteLine("1. Autenticar Utilizador (Login / Bloqueio 3 falhas)");
                Console.WriteLine("2. Registar Lote de Producao (UC-02)");
                Console.WriteLine("3. Abrir Nova Paragem (UC-03)");
                Console.WriteLine("4. Encerrar Paragem via Stored Procedure (UC-03)");
                Console.WriteLine("5. Consultar OEE por Periodo (calcular_oee_periodo)");
                Console.WriteLine("6. Consultar Pareto de Paragens (pareto_paragens_periodo)");
                Console.WriteLine("7. Listar Maquinas e Paragens em Curso");
                Console.WriteLine("0. Sair");
                Console.Write("Opcao: ");

                string? opcao = Console.ReadLine()?.Trim();
                switch (opcao)
                {
                    case "1": AutenticarUtilizador(); break;
                    case "2": RegistarProducao(); break;
                    case "3": AbrirParagem(); break;
                    case "4": EncerrarParagem(); break;
                    case "5": ConsultarOee(); break;
                    case "6": ConsultarPareto(); break;
                    case "7": ListarEstadoMaquinas(); break;
                    case "0": return;
                    default: Console.WriteLine("Opcao invalida."); break;
                }
            }
        }

        static bool TestarLigacao()
        {
            try
            {
                using var conn = new NpgsqlConnection(ConnectionString);
                conn.Open();
                Console.WriteLine("[OK] Ligacao estabelecida com sucesso ao PostgreSQL.");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERRO] Falha na ligacao a base de dados: {ex.Message}");
                return false;
            }
        }

        // FLUXO 1: Login com controlo de tentativas falhadas e bloqueio de 5 minutos (UC-01 / RS)
        static void AutenticarUtilizador()
        {
            Console.WriteLine("\n--- AUTENTICACAO ---");
            Console.Write("Username (ex: cmendes ou moliveira): ");
            string username = Console.ReadLine()?.Trim() ?? "";
            Console.Write("Password (ex: hash_sha256_op01): ");
            string password = Console.ReadLine()?.Trim() ?? "";

            using var conn = new NpgsqlConnection(ConnectionString);
            conn.Open();

            const string sqlSelect = @"
                SELECT id_utilizador, nome, password_hash, perfil, tentativas_falhadas, bloqueado_ate
                FROM Utilizador
                WHERE username = @u;";

            using var cmd = new NpgsqlCommand(sqlSelect, conn);
            cmd.Parameters.AddWithValue("u", username);

            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
            {
                Console.WriteLine("[ERRO] Utilizador nao encontrado.");
                return;
            }

            int id = reader.GetInt32(0);
            string nome = reader.GetString(1);
            string passDb = reader.GetString(2);
            string perfil = reader.GetString(3);
            int tentativas = reader.GetInt32(4);
            DateTime? bloqueadoAte = reader.IsDBNull(5) ? null : reader.GetDateTime(5);
            reader.Close();

            DateTime agora = DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified);

            if (bloqueadoAte.HasValue && bloqueadoAte.Value > agora)
            {
                Console.WriteLine($"[BLOQUEADO] Conta bloqueada ate {bloqueadoAte.Value:yyyy-MM-dd HH:mm:ss}.");
                return;
            }

            if (password == passDb)
            {
                const string sqlReset = @"
                    UPDATE Utilizador
                    SET tentativas_falhadas = 0, bloqueado_ate = NULL
                    WHERE id_utilizador = @id;";
                using var cmdReset = new NpgsqlCommand(sqlReset, conn);
                cmdReset.Parameters.AddWithValue("id", id);
                cmdReset.ExecuteNonQuery();

                _idUtilizadorAtual = id;
                _nomeAtual = nome;
                _perfilAtual = perfil;
                Console.WriteLine($"[OK] Login valido! Bem-vindo(a), {nome} [{perfil}].");
            }
            else
            {
                tentativas++;
                DateTime? novoBloqueio = tentativas >= 3 ? agora.AddMinutes(5) : null;

                const string sqlFail = @"
                    UPDATE Utilizador
                    SET tentativas_falhadas = @t, bloqueado_ate = @b
                    WHERE id_utilizador = @id;";
                using var cmdFail = new NpgsqlCommand(sqlFail, conn);
                cmdFail.Parameters.AddWithValue("t", tentativas);
                cmdFail.Parameters.AddWithValue("b", (object?)novoBloqueio ?? DBNull.Value);
                cmdFail.Parameters.AddWithValue("id", id);
                cmdFail.ExecuteNonQuery();

                if (novoBloqueio.HasValue)
                    Console.WriteLine($"[BLOQUEADO] 3 tentativas falhadas! Conta bloqueada por 5 minutos (ate {novoBloqueio:HH:mm:ss}).");
                else
                    Console.WriteLine($"[ERRO] Palavra-passe incorreta. Tentativa {tentativas} de 3.");
            }
        }

        // FLUXO 2: Registo de lote de producao (UC-02)
        static void RegistarProducao()
        {
            Console.WriteLine("\n--- REGISTAR LOTE DE PRODUCAO ---");
            try
            {
                int idMaquina = LerInteiro("ID da Maquina (1 a 4): ");
                int idProduto = LerInteiro("ID do Produto (1 a 4): ");
                int idOperador = LerInteiro("ID do Operador (1 a 3): ");
                DateTime inicio = LerDataHora("Data/Hora Inicio (ex: 2026-12-08 08:00:00): ");
                DateTime fim = LerDataHora("Data/Hora Fim    (ex: 2026-12-08 16:00:00): ");
                decimal tempoPlaneado = LerDecimal("Tempo Planeado em minutos (ex: 480): ");
                int conformes = LerInteiro("Pecas Conformes: ");
                int naoConformes = LerInteiro("Pecas Nao Conformes: ");

                using var conn = new NpgsqlConnection(ConnectionString);
                conn.Open();

                const string sql = @"
                    INSERT INTO RegistoProducao
                        (id_maquina, id_produto, id_operador, data_hora_inicio, data_hora_fim,
                         tempo_planeado_min, pecas_conformes, pecas_nao_conformes)
                    VALUES (@m, @p, @op, @ini, @fim, @tp, @conf, @nconf)
                    RETURNING id_registo;";

                using var cmd = new NpgsqlCommand(sql, conn);
                cmd.Parameters.AddWithValue("m", idMaquina);
                cmd.Parameters.AddWithValue("p", idProduto);
                cmd.Parameters.AddWithValue("op", idOperador);
                cmd.Parameters.AddWithValue("ini", inicio);
                cmd.Parameters.AddWithValue("fim", fim);
                cmd.Parameters.AddWithValue("tp", tempoPlaneado);
                cmd.Parameters.AddWithValue("conf", conformes);
                cmd.Parameters.AddWithValue("nconf", naoConformes);

                int novoId = Convert.ToInt32(cmd.ExecuteScalar());
                Console.WriteLine($"[OK] Registo de producao inserido com sucesso (id_registo = {novoId}).");
            }
            catch (PostgresException pgEx)
            {
                Console.WriteLine($"[REJEITADO PELA BD] Regra de integridade violada: {pgEx.MessageText}");
                if (!string.IsNullOrEmpty(pgEx.ConstraintName))
                    Console.WriteLine($"   Restricao: {pgEx.ConstraintName}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERRO] {ex.Message}");
            }
        }

        // FLUXO 3A: Abrir paragem (UC-03)
        static void AbrirParagem()
        {
            Console.WriteLine("\n--- ABRIR NOVA PARAGEM ---");
            try
            {
                int idMaquina = LerInteiro("ID da Maquina (1 a 4): ");
                int idMotivo = LerInteiro("ID do Motivo (1-Preventiva, 2-Setup, 3-Avaria, 4-Sensor, 5-MP, 6-Energia): ");
                int idOperador = LerInteiro("ID do Operador (1 a 3): ");
                DateTime inicio = LerDataHora("Data/Hora Inicio (ex: 2026-12-08 10:00:00): ");
                Console.Write("Observacoes: ");
                string obs = Console.ReadLine()?.Trim() ?? "";

                using var conn = new NpgsqlConnection(ConnectionString);
                conn.Open();
                using var tx = conn.BeginTransaction();

                const string sqlParagem = @"
                    INSERT INTO Paragem (id_maquina, id_motivo, id_operador, data_hora_inicio, observacoes)
                    VALUES (@m, @mot, @op, @ini, @obs)
                    RETURNING id_paragem;";

                int novoId;
                using (var cmd = new NpgsqlCommand(sqlParagem, conn, tx))
                {
                    cmd.Parameters.AddWithValue("m", idMaquina);
                    cmd.Parameters.AddWithValue("mot", idMotivo);
                    cmd.Parameters.AddWithValue("op", idOperador);
                    cmd.Parameters.AddWithValue("ini", inicio);
                    cmd.Parameters.AddWithValue("obs", obs);
                    novoId = Convert.ToInt32(cmd.ExecuteScalar());
                }

                const string sqlMaq = "UPDATE Maquina SET estado_atual = 'Parada' WHERE id_maquina = @m;";
                using (var cmdMaq = new NpgsqlCommand(sqlMaq, conn, tx))
                {
                    cmdMaq.Parameters.AddWithValue("m", idMaquina);
                    cmdMaq.ExecuteNonQuery();
                }

                tx.Commit();
                Console.WriteLine($"[OK] Paragem aberta (id_paragem = {novoId}). Maquina {idMaquina} atualizada para 'Parada'.");
            }
            catch (PostgresException pgEx)
            {
                Console.WriteLine($"[REJEITADO PELA BD] {pgEx.MessageText}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERRO] {ex.Message}");
            }
        }

        // FLUXO 3B: Encerrar paragem chamando a Stored Procedure encerrar_paragem (UC-03)
        static void EncerrarParagem()
        {
            Console.WriteLine("\n--- ENCERRAR PARAGEM (CALL encerrar_paragem) ---");
            try
            {
                int idParagem = LerInteiro("ID da Paragem a encerrar (ex: 20): ");
                DateTime fim = LerDataHora("Data/Hora Fim (ex: 2026-12-07 09:45:00): ");

                using var conn = new NpgsqlConnection(ConnectionString);
                conn.Open();

                using (var cmd = new NpgsqlCommand("CALL encerrar_paragem(@id, @fim);", conn))
                {
                    cmd.Parameters.AddWithValue("id", idParagem);
                    cmd.Parameters.AddWithValue("fim", fim);
                    cmd.ExecuteNonQuery();
                }

                const string sqlCheck = @"
                    SELECT p.id_paragem, m.nome, m.estado_atual, p.duracao_minutos
                    FROM Paragem p
                    JOIN Maquina m ON p.id_maquina = m.id_maquina
                    WHERE p.id_paragem = @id;";

                using var cmdCheck = new NpgsqlCommand(sqlCheck, conn);
                cmdCheck.Parameters.AddWithValue("id", idParagem);
                using var reader = cmdCheck.ExecuteReader();
                if (reader.Read())
                {
                    Console.WriteLine($"[OK] Paragem {reader.GetInt32(0)} encerrada com sucesso!");
                    Console.WriteLine($"     Maquina: {reader.GetString(1)} | Estado atual: {reader.GetString(2)} | Duracao: {reader.GetDecimal(3):F2} min");
                }
            }
            catch (PostgresException pgEx)
            {
                Console.WriteLine($"[REJEITADO PELA STORED PROCEDURE] {pgEx.MessageText}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERRO] {ex.Message}");
            }
        }

        // FLUXO 4A: Consulta de OEE via Function calcular_oee_periodo (UC-04 a UC-07)
        static void ConsultarOee()
        {
            Console.WriteLine("\n--- CONSULTAR OEE POR PERIODO ---");
            try
            {
                int idMaquina = LerInteiro("ID da Maquina (ex: 1 para CNC-01): ");
                DateTime inicio = LerDataHora("Inicio (ex: 2026-12-01 00:00:00): ");
                DateTime fim = LerDataHora("Fim    (ex: 2026-12-06 23:59:59): ");

                using var conn = new NpgsqlConnection(ConnectionString);
                conn.Open();

                const string sql = "SELECT * FROM calcular_oee_periodo(@m, @ini, @fim);";
                using var cmd = new NpgsqlCommand(sql, conn);
                cmd.Parameters.AddWithValue("m", idMaquina);
                cmd.Parameters.AddWithValue("ini", inicio);
                cmd.Parameters.AddWithValue("fim", fim);

                using var reader = cmd.ExecuteReader();
                if (reader.Read() && !reader.IsDBNull(0))
                {
                    Console.WriteLine("\n==============================================");
                    Console.WriteLine($" Maquina          : {reader.GetString(0)}");
                    Console.WriteLine($" Tempo Planeado   : {reader.GetDecimal(1):F2} min");
                    Console.WriteLine($" Tempo Paragens   : {reader.GetDecimal(2):F2} min");
                    Console.WriteLine($" Tempo Operacao   : {reader.GetDecimal(3):F2} min");
                    Console.WriteLine("----------------------------------------------");
                    Console.WriteLine($" Disponibilidade  : {reader.GetDecimal(4):F2}%");
                    Console.WriteLine($" Desempenho       : {reader.GetDecimal(5):F2}%");
                    Console.WriteLine($" Qualidade        : {reader.GetDecimal(6):F2}%");
                    Console.WriteLine($" OEE GLOBAL       : {reader.GetDecimal(7):F2}%");
                    Console.WriteLine("==============================================");
                }
                else
                {
                    Console.WriteLine("[AVISO] Maquina nao encontrada ou sem registos no periodo.");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERRO] {ex.Message}");
            }
        }

        // FLUXO 4B: Consulta de Pareto via Function pareto_paragens_periodo (UC-08)
        static void ConsultarPareto()
        {
            Console.WriteLine("\n--- ANALISE DE PARETO DE PARAGENS ---");
            try
            {
                DateTime inicio = LerDataHora("Inicio (ex: 2026-12-01 00:00:00): ");
                DateTime fim = LerDataHora("Fim    (ex: 2026-12-07 23:59:59): ");

                using var conn = new NpgsqlConnection(ConnectionString);
                conn.Open();

                const string sql = "SELECT * FROM pareto_paragens_periodo(@ini, @fim);";
                using var cmd = new NpgsqlCommand(sql, conn);
                cmd.Parameters.AddWithValue("ini", inicio);
                cmd.Parameters.AddWithValue("fim", fim);

                using var reader = cmd.ExecuteReader();
                Console.WriteLine("\nCodigo | Categoria        | Ocorr. | Minutos | Peso (%) | Descricao");
                Console.WriteLine("-------+------------------+--------+---------+----------+----------------------------------");
                bool encontrou = false;
                while (reader.Read())
                {
                    encontrou = true;
                    Console.WriteLine(
                        $"{reader.GetString(0),-6} | {reader.GetString(2),-16} | {reader.GetInt64(3),6} | {reader.GetDecimal(4),7:F2} | {reader.GetDecimal(5),7:F2}% | {reader.GetString(1)}");
                }
                if (!encontrou)
                    Console.WriteLine("(Sem paragens encerradas no intervalo indicado.)");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERRO] {ex.Message}");
            }
        }

        static void ListarEstadoMaquinas()
        {
            using var conn = new NpgsqlConnection(ConnectionString);
            conn.Open();

            Console.WriteLine("\n--- ESTADO ATUAL DAS MAQUINAS ---");
            using (var cmd = new NpgsqlCommand("SELECT id_maquina, nome, estado_atual FROM Maquina ORDER BY id_maquina;", conn))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                    Console.WriteLine($"ID {r.GetInt32(0)} | {r.GetString(1),-35} | Estado: {r.GetString(2)}");
            }

            Console.WriteLine("\n--- PARAGENS EM CURSO (SEM DATA DE FIM) ---");
            const string sqlAbertas = @"
                SELECT p.id_paragem, m.nome, mo.codigo, p.data_hora_inicio
                FROM Paragem p
                JOIN Maquina m ON p.id_maquina = m.id_maquina
                JOIN Motivo mo ON p.id_motivo = mo.id_motivo
                WHERE p.data_hora_fim IS NULL
                ORDER BY p.id_paragem;";
            using (var cmd = new NpgsqlCommand(sqlAbertas, conn))
            using (var r = cmd.ExecuteReader())
            {
                bool tem = false;
                while (r.Read())
                {
                    tem = true;
                    Console.WriteLine($"Paragem ID {r.GetInt32(0)} | {r.GetString(1)} | {r.GetString(2)} | Inicio: {r.GetDateTime(3):yyyy-MM-dd HH:mm:ss}");
                }
                if (!tem) Console.WriteLine("(Nenhuma paragem em aberto.)");
            }
        }

        static int LerInteiro(string prompt)
        {
            Console.Write(prompt);
            return int.Parse(Console.ReadLine()?.Trim() ?? "0");
        }

        static decimal LerDecimal(string prompt)
        {
            Console.Write(prompt);
            string txt = (Console.ReadLine()?.Trim() ?? "0").Replace(',', '.');
            return decimal.Parse(txt, CultureInfo.InvariantCulture);
        }

        static DateTime LerDataHora(string prompt)
        {
            Console.Write(prompt);
            string txt = Console.ReadLine()?.Trim() ?? "";
            DateTime dt = DateTime.ParseExact(txt, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            return DateTime.SpecifyKind(dt, DateTimeKind.Unspecified);
        }
    }
}