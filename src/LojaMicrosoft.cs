using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;

namespace AutoInstall
{
    public class ProgressoLoja
    {
        public int PercentualGeral;
        public int Concluidos;
        public int Total;
        public string NomeItem;
        public string EstadoItem;
        public int PercentualItem;
        public long BytesBaixados;
        public long BytesTotal;
        public double VelocidadeBytesPorSeg;
        public int PingMs;
        public TimeSpan DecorridoItem;
        public TimeSpan TempoSemMudanca;
        public TimeSpan? TempoRestanteItem;
        public TimeSpan? TempoRestanteGeral;
        public int Tentativa;
    }

    // Os scripts PowerShell do projeto sao embutidos no exe como recurso e
    // extraidos para %TEMP% na hora de rodar. Dois deles usam a API WinRT da
    // Loja, que so existe no Windows PowerShell 5.1 - por isso script, e nao
    // codigo C#.
    public static class ScriptEmbutido
    {
        public static string Carregar(string nome)
        {
            try
            {
                var st = Assembly.GetExecutingAssembly().GetManifestResourceStream(nome);
                if (st != null)
                    using (var sr = new StreamReader(st, Encoding.UTF8))
                        return sr.ReadToEnd();
            }
            catch { }
            // Fallback: arquivo ao lado do exe (caso compilado sem o recurso)
            try
            {
                string p = Path.Combine(
                    Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),
                    "tools", nome);
                if (File.Exists(p)) return File.ReadAllText(p);
            }
            catch { }
            return null;
        }

        // Devolve o caminho do .ps1 pronto para rodar, ou null se o recurso
        // nao estiver la.
        public static string Extrair(string nome)
        {
            string script = Carregar(nome);
            if (script == null) return null;
            string caminho = Path.Combine(Path.GetTempPath(), "slt-" + nome);
            try
            {
                File.WriteAllText(caminho, script, new UTF8Encoding(true));
                return caminho;
            }
            catch { return null; }
        }

        public static string PowerShell
        {
            get
            {
                return Path.Combine(Environment.SystemDirectory,
                    @"WindowsPowerShell\v1.0\powershell.exe");
            }
        }
    }

    // Atualiza os PROPRIOS instaladores antes de qualquer instalacao: o
    // pacote do winget (Microsoft.DesktopAppInstaller) e o cliente da Loja
    // (Microsoft.WindowsStore), pela API da Loja - que nao depende de nenhum
    // dos dois estar funcionando.
    public class LojaAppInstaller
    {
        public Action<string> AoLogar;
        public Action<int, string> AoProgredir;

        public int Atualizados;
        public int Erros;
        public bool Terminou;
        public string Falha;

        string alvoAtual;
        readonly EstimadorProgresso estimador = new EstimadorProgresso();
        readonly Stopwatch relogioAlvo = new Stopwatch();

        public bool Atualizar(ControleExecucao controle)
        {
            string caminho = ScriptEmbutido.Extrair("preparar-instaladores.ps1");
            if (caminho == null)
            {
                Log("Preparo: script de atualização dos instaladores não encontrado.");
                return false;
            }

            var r = Executor.RodarComVigilia(ScriptEmbutido.PowerShell,
                "-NoProfile -ExecutionPolicy Bypass -File \"" + caminho + "\"",
                null, TratarLinha, controle,
                TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(12), null);
            try { File.Delete(caminho); }
            catch { }

            if (r.Expirou)
            {
                Log("Preparo: tempo limite de atualização dos instaladores atingido — seguindo com a versão atual.");
                return false;
            }
            if (Falha != null)
            {
                Log("Preparo: a API da Loja falhou (" + Falha + ") — sigo com o que a máquina tem.");
                return false;
            }
            if (!Terminou)
            {
                Log(string.Format(
                    "Preparo: a atualização dos instaladores terminou sem confirmação (código {0}).",
                    r.Codigo));
                return false;
            }
            return true;
        }

        void Log(string m)
        {
            var h = AoLogar;
            if (h != null) h(m);
        }

        void Prog(int pct, string detalhe)
        {
            var h = AoProgredir;
            if (h != null) h(pct, detalhe);
        }

        // "Microsoft.WindowsStore_8wekyb3d8bbwe" -> "Microsoft Store"
        static string Amigavel(string familia)
        {
            if (familia == null) return "(pacote)";
            if (familia.StartsWith("Microsoft.DesktopAppInstaller")) return "App Installer (winget)";
            if (familia.StartsWith("Microsoft.WindowsStore")) return "Microsoft Store";
            int i = familia.IndexOf('_');
            return i > 0 ? familia.Substring(0, i) : familia;
        }

        void TratarLinha(string bruta)
        {
            if (bruta == null) return;
            string l = bruta.Trim();
            if (!l.StartsWith("SLT-")) return;

            if (l == "SLT-INICIO")
            {
                Log("Consultando a Loja por atualizações do winget e da Microsoft Store...");
                return;
            }
            if (l.StartsWith("SLT-INFO:"))
            {
                Log("Preparo: " + l.Substring(9));
                return;
            }
            if (l.StartsWith("SLT-ALVO:"))
            {
                alvoAtual = Amigavel(l.Substring(9));
                estimador.Reiniciar();
                relogioAlvo.Restart();
                Prog(0, "Verificando " + alvoAtual + "...");
                return;
            }
            if (l.StartsWith("SLT-ITEM:"))
            {
                // SLT-ITEM:pct:familia:estado:bytesB:bytesT
                string[] p = l.Split(':');
                int pct;
                if (p.Length >= 6 && int.TryParse(p[1], out pct))
                {
                    string nome = Amigavel(p[2]);
                    string estadoPt = LojaMicrosoft.TraduzirEstado(p[3]);
                    long bb, bt;
                    long.TryParse(p[4], out bb);
                    long.TryParse(p[5], out bt);
                    TimeSpan agora = relogioAlvo.Elapsed;
                    if (bb > 0 || bt > 0) estimador.RegistrarBytes(bb, bt, agora);
                    estimador.RegistrarPercentual(pct, agora);

                    string extra = "";
                    string vel = EstimadorProgresso.FormatarVelocidade(estimador.VelocidadeBytesPorSeg);
                    if (bt > 0)
                        extra = string.Format(" ({0} / {1}{2})",
                            EstimadorProgresso.FormatarBytes(bb),
                            EstimadorProgresso.FormatarBytes(bt),
                            vel.Length > 0 ? " · " + vel : "");
                    TimeSpan? eta = estimador.TempoRestante(agora);
                    string etaTxt = eta.HasValue ? " · restante ~" + EstimadorProgresso.FormatarDuracao(eta.Value) : "";
                    Prog(pct, string.Format("{0}: {1} — {2}%{3}{4}", nome, estadoPt, pct, extra, etaTxt));
                }
                return;
            }
            if (l.StartsWith("SLT-RETRY:"))
            {
                string[] p = l.Split(':');
                Log(string.Format("  [nova tentativa] {0} ({1})",
                    Amigavel(p.Length > 1 ? p[1] : null),
                    p.Length > 2 ? LojaMicrosoft.TraduzirEstado(p[2]) : "sem avanço"));
                return;
            }
            if (l.StartsWith("SLT-PROG:"))
            {
                string[] p = l.Split(':');
                int pct;
                if (p.Length >= 2 && int.TryParse(p[1], out pct))
                    Prog(pct, string.Format("Atualizando {0} — {1}%", alvoAtual, pct));
                return;
            }
            if (l.StartsWith("SLT-SEM:"))
            {
                Log("  [em dia] " + Amigavel(l.Substring(8)));
                return;
            }
            if (l.StartsWith("SLT-OK:"))
            {
                Atualizados++;
                Log("  [atualizado] " + Amigavel(l.Substring(7)));
                return;
            }
            if (l.StartsWith("SLT-ERRO:"))
            {
                Erros++;
                string[] p = l.Split(':');
                Log(string.Format("  [erro] {0}{1}", Amigavel(p.Length > 1 ? p[1] : null),
                    p.Length > 2 ? " (" + p[2] + ")" : ""));
                return;
            }
            if (l.StartsWith("SLT-FIM:"))
            {
                Terminou = true;
                return;
            }
            if (l.StartsWith("SLT-FALHA:"))
            {
                Falha = l.Substring(10);
                return;
            }
        }
    }

    // Atualiza os apps da Microsoft Store pela API WinRT AppInstallManager
    // com acompanhamento individual, velocidade, ETA, retomada de pausados e
    // protecao contra itens travados.
    public class LojaMicrosoft
    {
        public Action<string> AoLogar;
        public Action<int, string> AoProgredir;
        public Action<ProgressoLoja> AoProgressoDetalhado;

        public int Total = -1;
        public int Concluidos;
        public int Erros;
        public int TravadosPulados;
        public bool Terminou;
        public string Falha;

        readonly MedidorPing ping = new MedidorPing();
        readonly Dictionary<string, EstimadorProgresso> estimadores =
            new Dictionary<string, EstimadorProgresso>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Stopwatch> relogios =
            new Dictionary<string, Stopwatch>(StringComparer.OrdinalIgnoreCase);
        EstimadorFila fila;
        string ultimoItemReportado;

        public static string TraduzirEstado(string estado)
        {
            if (string.IsNullOrEmpty(estado)) return "Em andamento";
            switch (estado)
            {
                case "Pending": return "Aguardando na fila";
                case "Starting": return "Iniciando";
                case "AcquiringLicense": return "Verificando licença";
                case "Downloading": return "Baixando";
                case "RestoringData": return "Restaurando dados";
                case "Installing": return "Instalando";
                case "Completed": return "Concluído";
                case "Paused": return "Pausado (retomando)";
                case "PausedWiFiRecommended": return "Pausado (retomando)";
                case "PausedWiFiRequired": return "Pausado (Wi-Fi)";
                case "PausedLowBattery": return "Pausado (bateria)";
                case "ReadyToDownload": return "Pronto para baixar";
                case "Canceled": return "Cancelado";
                case "Error": return "Erro";
                default: return estado;
            }
        }

        public bool Atualizar(Estado estado, ControleExecucao controle)
        {
            string caminho = ScriptEmbutido.Extrair("loja-update.ps1");
            if (caminho == null)
            {
                Log("Loja: script de atualização não encontrado no executável.");
                return false;
            }

            ping.AtualizarSeNecessario();
            // Vigilia de 5 min sem saida no script para blindar contra deadlock da API WinRT.
            var r = Executor.RodarComVigilia(ScriptEmbutido.PowerShell,
                "-NoProfile -ExecutionPolicy Bypass -File \"" + caminho + "\"",
                null, TratarLinha, controle,
                TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(50), null);
            try { File.Delete(caminho); } catch { }

            if (controle != null && controle.Parando)
            {
                Log("Loja: acompanhamento encerrado a pedido (a Loja continua em segundo plano).");
                estado.Upgrades.Add("Microsoft Store: acompanhamento interrompido pelo técnico.");
                estado.Salvar();
                return true;
            }

            if (r.Expirou)
            {
                Log("Loja: o serviço da Microsoft Store parou de responder; avançando para a próxima etapa.");
                estado.Upgrades.Add(string.Format(
                    "Microsoft Store: {0} de {1} app(s) atualizado(s); serviço parou de responder nos restantes.",
                    Concluidos, Math.Max(Total, Concluidos)));
                estado.Salvar();
                return true;
            }

            if (Falha != null)
            {
                Log("Loja: falha na API de atualização: " + Falha);
                estado.Upgrades.Add("Microsoft Store: falhou (" + Falha + ").");
                estado.Salvar();
                return false;
            }
            if (!Terminou)
            {
                Log(string.Format("Loja: o processo terminou sem confirmação (código {0}).", r.Codigo));
                estado.Upgrades.Add(string.Format("Microsoft Store: sem confirmação (código {0}).", r.Codigo));
                estado.Salvar();
                return false;
            }

            if (Total <= 0)
                estado.Upgrades.Add("Microsoft Store: nenhum app com atualização pendente.");
            else
            {
                var detalhes = new List<string>();
                if (Erros > 0) detalhes.Add(Erros + " com erro");
                if (TravadosPulados > 0) detalhes.Add(TravadosPulados + " travado(s)/pulado(s) após novas tentativas");
                string suf = detalhes.Count > 0 ? " (" + string.Join(", ", detalhes.ToArray()) + ")" : "";
                estado.Upgrades.Add(string.Format(
                    "Microsoft Store: {0} de {1} app(s) atualizado(s){2}.",
                    Concluidos, Total, suf));
            }
            estado.Salvar();
            return true;
        }

        void Log(string m)
        {
            var h = AoLogar;
            if (h != null) h(m);
        }

        void Prog(int pct, string detalhe)
        {
            var h = AoProgredir;
            if (h != null) h(pct, detalhe);
        }

        // "Microsoft.WindowsCalculator_8wekyb3d8bbwe" -> "Microsoft.WindowsCalculator"
        public static string NomeAmigavel(string familia)
        {
            if (string.IsNullOrEmpty(familia)) return "(app)";
            int i = familia.IndexOf('_');
            return i > 0 ? familia.Substring(0, i) : familia;
        }

        EstimadorProgresso ObterEstimador(string nome)
        {
            EstimadorProgresso e;
            if (!estimadores.TryGetValue(nome, out e))
            {
                e = new EstimadorProgresso();
                estimadores[nome] = e;
            }
            return e;
        }

        Stopwatch ObterRelogio(string nome)
        {
            Stopwatch sw;
            if (!relogios.TryGetValue(nome, out sw))
            {
                sw = Stopwatch.StartNew();
                relogios[nome] = sw;
            }
            return sw;
        }

        // Publico para testes de regressao do protocolo da Loja.
        internal void TratarLinha(string bruta)
        {
            if (bruta == null) return;
            string l = bruta.Trim();
            if (!l.StartsWith("SLT-")) return;

            if (l == "SLT-INICIO")
            {
                Log("Consultando atualizações na Microsoft Store...");
                return;
            }
            if (l.StartsWith("SLT-INFO:"))
            {
                Log("Loja: " + l.Substring(9));
                return;
            }
            if (l.StartsWith("SLT-TOTAL:"))
            {
                int t;
                if (!int.TryParse(l.Substring(10), out t)) return;
                int antes = Total;
                Total = t;
                if (fila == null) fila = new EstimadorFila(Total);
                else fila.AtualizarTotal(Total);

                if (Total == 0)
                {
                    Log("Loja: nenhum app com atualização pendente (verificado mais de uma vez).");
                    Prog(100, "Microsoft Store em dia.");
                }
                else if (antes > 0)
                {
                    Log(string.Format("Loja: mais {0} app(s) na nova verificação — total {1}.",
                        Total - antes, Total));
                }
                else
                {
                    Log(string.Format("Loja: {0} app(s) com atualização — baixando e instalando...", Total));
                    Prog(0, null);
                }
                return;
            }
            if (l.StartsWith("SLT-ITEM:"))
            {
                // SLT-ITEM:pctGeral:feitos:totalGeral:nome:estado:pctItem:bytesB:bytesT:paradoSeg:tentativa
                string[] p = l.Split(':');
                int pctGeral, feitos, totalGeral, pctItem, paradoSeg, tentativa;
                long bytesB, bytesT;
                if (p.Length >= 11 &&
                    int.TryParse(p[1], out pctGeral) &&
                    int.TryParse(p[2], out feitos) &&
                    int.TryParse(p[3], out totalGeral) &&
                    int.TryParse(p[6], out pctItem) &&
                    long.TryParse(p[7], out bytesB) &&
                    long.TryParse(p[8], out bytesT) &&
                    int.TryParse(p[9], out paradoSeg) &&
                    int.TryParse(p[10], out tentativa))
                {
                    string nome = NomeAmigavel(p[4]);
                    string estadoPt = TraduzirEstado(p[5]);
                    Stopwatch sw = ObterRelogio(nome);
                    EstimadorProgresso est = ObterEstimador(nome);
                    TimeSpan agora = sw.Elapsed;

                    if (bytesB > 0 || bytesT > 0) est.RegistrarBytes(bytesB, bytesT, agora);
                    est.RegistrarPercentual(pctItem, agora);
                    ping.AtualizarSeNecessario();

                    TimeSpan semMudanca = TimeSpan.FromSeconds(Math.Max(0, paradoSeg));
                    TimeSpan? etaItem = est.TempoRestante(agora);
                    TimeSpan? etaGeral = fila != null ? fila.TempoRestanteGeral(etaItem, agora) : etaItem;

                    if (ultimoItemReportado != nome)
                    {
                        ultimoItemReportado = nome;
                        Log(string.Format("  [andamento] {0} — {1} ({2}%)", nome, estadoPt, pctItem));
                    }

                    var progLoja = new ProgressoLoja
                    {
                        PercentualGeral = Math.Max(0, Math.Min(100, pctGeral)),
                        Concluidos = feitos,
                        Total = totalGeral,
                        NomeItem = nome,
                        EstadoItem = estadoPt,
                        PercentualItem = Math.Max(0, Math.Min(100, pctItem)),
                        BytesBaixados = bytesB,
                        BytesTotal = bytesT,
                        VelocidadeBytesPorSeg = est.VelocidadeBytesPorSeg,
                        PingMs = ping.UltimoMs,
                        DecorridoItem = agora,
                        TempoSemMudanca = semMudanca,
                        TempoRestanteItem = etaItem,
                        TempoRestanteGeral = etaGeral,
                        Tentativa = tentativa
                    };

                    if (AoProgressoDetalhado != null) AoProgressoDetalhado(progLoja);

                    string detalhe = FormatarDetalhe(progLoja);
                    Prog(progLoja.PercentualGeral, detalhe);
                }
                return;
            }
            if (l.StartsWith("SLT-PROG:"))
            {
                string[] p = l.Split(':');
                int pct, feitos, total;
                if (p.Length >= 4 && int.TryParse(p[1], out pct) &&
                    int.TryParse(p[2], out feitos) && int.TryParse(p[3], out total))
                    Prog(pct, string.Format("Microsoft Store: {0} de {1} concluído(s)", feitos, total));
                return;
            }
            if (l.StartsWith("SLT-RETRY:"))
            {
                string[] p = l.Split(':');
                string nome = NomeAmigavel(p.Length > 1 ? p[1] : "");
                string estPt = p.Length > 2 ? TraduzirEstado(p[2]) : "sem avanço";
                string tent = p.Length > 3 ? p[3] : "1";
                EstimadorProgresso e;
                if (estimadores.TryGetValue(nome, out e)) e.Reiniciar();
                Stopwatch sw;
                if (relogios.TryGetValue(nome, out sw)) sw.Restart();
                Log(string.Format("  [retomando {0}/2] {1} — parado em {2}; reiniciando item na Loja...",
                    tent, nome, estPt));
                return;
            }
            if (l.StartsWith("SLT-STALL:"))
            {
                TravadosPulados++;
                string[] p = l.Split(':');
                string nome = NomeAmigavel(p.Length > 1 ? p[1] : "");
                string estPt = p.Length > 2 ? TraduzirEstado(p[2]) : "";
                string pct = p.Length > 3 ? p[3] : "0";
                RegistrarDuracaoConcluida(nome);
                Log(string.Format("  [tempo limite] {0} — travado em {1} ({2}%) após 2 tentativas; pulado para não prender a fila.",
                    nome, estPt, pct));
                return;
            }
            if (l.StartsWith("SLT-OK:"))
            {
                Concluidos++;
                string nome = NomeAmigavel(l.Substring(7));
                TimeSpan dur = RegistrarDuracaoConcluida(nome);
                string t = dur.TotalSeconds >= 1 ? " (" + EstimadorProgresso.FormatarDuracao(dur) + ")" : "";
                Log("  [ok] " + nome + t);
                return;
            }
            if (l.StartsWith("SLT-ERRO:"))
            {
                Erros++;
                string[] p = l.Split(':');
                string nome = NomeAmigavel(p.Length > 1 ? p[1] : "");
                RegistrarDuracaoConcluida(nome);
                Log("  [erro] " + nome + (p.Length > 2 ? " (" + TraduzirEstado(p[2]) + ")" : ""));
                return;
            }
            if (l == "SLT-TEMPO")
            {
                Log("Loja: tempo limite geral atingido; o restante continua em segundo plano.");
                return;
            }
            if (l.StartsWith("SLT-FIM:"))
            {
                Terminou = true;
                return;
            }
            if (l.StartsWith("SLT-FALHA:"))
            {
                Falha = l.Substring(10);
                return;
            }
        }

        TimeSpan RegistrarDuracaoConcluida(string nome)
        {
            Stopwatch sw;
            if (relogios.TryGetValue(nome, out sw))
            {
                sw.Stop();
                if (fila != null) fila.RegistrarConcluido(sw.Elapsed);
                return sw.Elapsed;
            }
            return TimeSpan.Zero;
        }

        public static string FormatarDetalhe(ProgressoLoja p)
        {
            var partes = new List<string>();
            partes.Add(string.Format("{0}: {1} ({2}%)", p.NomeItem, p.EstadoItem, p.PercentualItem));
            if (p.BytesTotal > 0)
            {
                string vel = EstimadorProgresso.FormatarVelocidade(p.VelocidadeBytesPorSeg);
                partes.Add(string.Format("{0} / {1}{2}",
                    EstimadorProgresso.FormatarBytes(p.BytesBaixados),
                    EstimadorProgresso.FormatarBytes(p.BytesTotal),
                    vel.Length > 0 ? " · " + vel : ""));
            }
            partes.Add(EstimadorProgresso.FormatarEta(p.TempoRestanteItem, p.TempoSemMudanca));
            return string.Join(" · ", partes.ToArray());
        }
    }
}
