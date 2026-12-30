using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using WUApiLib;

namespace AutoInstall
{
    public class ItemUpdate
    {
        public string Titulo;
        public bool Opcional;
        public bool Driver;
        public bool Interativa;
        public bool Baixado;
        public long TamanhoBytes;
        public string Resultado;
    }

    public class ResultadoBusca
    {
        public UpdateCollection Colecao;
        public List<ItemUpdate> Itens = new List<ItemUpdate>();
        public int Opcionais;
        public int Drivers;
        public int Interativas;
        public int Total { get { return Itens.Count; } }
        public int Baixados { get { return Itens.FindAll(i => i.Baixado).Count; } }
        public int Instalados { get { return Itens.FindAll(i => i.Resultado == "ok" || i.Resultado == "ok com avisos").Count; } }
    }

    public class ProgressoUpdate
    {
        public bool EhDownload;
        public int PercentualGeral;
        public int IndiceItem;
        public int TotalItens;
        public int PercentualItem;
        public string Titulo;
        public string FaseItem;
        public long BytesBaixados;
        public long BytesTotal;
        public double VelocidadeBytesPorSeg;
        public int PingMs;
        public TimeSpan DecorridoItem;
        public TimeSpan TempoSemMudanca;
        public TimeSpan? TempoRestanteItem;
        public TimeSpan? TempoRestanteGeral;
        public int Tentativa;
        public int TotalTentativas;
    }

    public class AtualizadorWindows
    {
        public Action<int, int, int, string> AoProgredirDownload;
        public Action<int, int, int, string> AoProgredirInstalacao;
        public Action<ProgressoUpdate> AoProgressoDetalhado;
        public Action<string> AoLogar;
        public Action<string> AoAguardar;
        public bool RebootNecessario;
        IUpdateSession3 sessao;
        readonly MedidorPing ping = new MedidorPing();

        void Log(string mensagem) { if (AoLogar != null) AoLogar(mensagem); }

        IUpdateSession3 ObterSessao()
        {
            if (sessao != null) return sessao;
            Log("Inicializando o agente do Windows Update...");
            sessao = (IUpdateSession3)Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session"));
            sessao.ClientApplicationID = "SmellsLikeTech AutoInstall";
            try
            {
                var usm = (IUpdateServiceManager2)Activator.CreateInstance(
                    Type.GetTypeFromProgID("Microsoft.Update.ServiceManager"));
                usm.ClientApplicationID = "SmellsLikeTech AutoInstall";
                // 1 (pending) + 4 (AU): nao faz o registro ONLINE sincrono (2),
                // que podia bloquear antes mesmo de iniciar a busca monitorada.
                usm.AddService2("7971f918-a847-4430-9279-4a52d1efe18d", 5, "");
            }
            catch (Exception ex) { Log("Microsoft Update: " + Erro(ex)); }
            return sessao;
        }

        public static string Erro(Exception ex)
        {
            return ex.Message + string.Format(" (0x{0:X8})", ex.HResult);
        }

        public static string TraduzirFaseDownload(int fase)
        {
            if (fase == (int)DownloadPhase.dphInitializing) return "Inicializando";
            if (fase == (int)DownloadPhase.dphDownloading) return "Baixando";
            if (fase == (int)DownloadPhase.dphVerifying) return "Verificando integridade";
            return "Baixando";
        }

        public static string DescreverFaseInstalacao(int pct)
        {
            if (pct <= 0) return "Preparando instalação";
            if (pct >= 100) return "Finalizando pacote";
            return "Instalando";
        }

        internal struct ResultadoComItem
        {
            public OperationResultCode Codigo;
            public int HResult;
        }

        internal static void RegistrarResultadoDownload(ItemUpdate item,
            Func<bool> confirmarDownload, Func<ResultadoComItem> lerResultado, Action<string> log)
        {
            bool baixado = false;
            Exception erroConfirmacao = null;
            try { baixado = confirmarDownload(); }
            catch (Exception ex) { erroConfirmacao = ex; }

            ResultadoComItem? resultado = null;
            Exception erroResultado = null;
            try { resultado = lerResultado(); }
            catch (Exception ex) { erroResultado = ex; }

            item.Baixado = baixado;
            if (baixado)
            {
                item.Resultado = null;
                if (erroResultado != null && log != null)
                    log(item.Titulo + " — download confirmado pelo agente; resultado detalhado indisponível: " + Erro(erroResultado));
                return;
            }

            var detalhes = new List<string>();
            if (resultado.HasValue)
                detalhes.Add(string.Format("{0} (0x{1:X8})", resultado.Value.Codigo, resultado.Value.HResult));
            if (erroResultado != null) detalhes.Add("resultado: " + Erro(erroResultado));
            if (erroConfirmacao != null) detalhes.Add("confirmação: " + Erro(erroConfirmacao));
            item.Resultado = "download não confirmado" +
                (detalhes.Count > 0 ? ": " + string.Join("; ", detalhes.ToArray()) : "");
            if (log != null) log(item.Titulo + " — " + item.Resultado);
        }

        internal static void RegistrarResultadoInstalacao(ItemUpdate item,
            Func<ResultadoComItem> lerResultado, Action<string> log)
        {
            try
            {
                ResultadoComItem r = lerResultado();
                item.Resultado = r.Codigo == OperationResultCode.orcSucceeded ? "ok" :
                    r.Codigo == OperationResultCode.orcSucceededWithErrors ? "ok com avisos" :
                    string.Format("instalação falhou: {0} (0x{1:X8})", r.Codigo, r.HResult);
            }
            catch (Exception ex)
            {
                item.Resultado = "resultado da instalação indisponível: " + Erro(ex);
            }
            if (log != null) log(item.Titulo + " — " + item.Resultado);
        }

        public ResultadoBusca Buscar(ControleExecucao controle)
        {
            if (controle != null && !controle.Prosseguir()) throw new OperationCanceledException();
            ping.AtualizarSeNecessario();
            IUpdateSearcher buscador = ObterSessao().CreateUpdateSearcher();
            buscador.Online = true;
            Log("Busca assíncrona iniciada (limite: 6 minutos por tentativa).");
            ISearchJob job = buscador.BeginSearch("IsInstalled=0 and IsHidden=0", new CallbackFim(), null);
            ISearchResult resultado;
            try
            {
                Esperar(delegate { return job.IsCompleted; }, null, job.RequestAbort, controle,
                    TimeSpan.FromMinutes(6), "Busca", delegate(TimeSpan decorrido, TimeSpan semMudanca)
                    {
                        ping.AtualizarSeNecessario();
                        if (AoAguardar != null)
                            AoAguardar(string.Format("Consultando catálogo Microsoft · {0} · {1}",
                                EstimadorProgresso.FormatarRelogio(decorrido), ping.Texto()));
                    });
                resultado = buscador.EndSearch(job);
            }
            finally { LimparSeConcluido(delegate { return job.IsCompleted; }, job.CleanUp); }

            if (resultado.ResultCode != OperationResultCode.orcSucceeded)
                throw new InvalidOperationException("Busca incompleta: " + resultado.ResultCode +
                    ". O resultado não será tratado como Windows atualizado.");

            var rb = new ResultadoBusca();
            rb.Colecao = NovaColecao();
            var encontrados = resultado.Updates;
            for (int i = 0; i < encontrados.Count; i++)
            {
                if (controle != null && controle.Parando) throw new OperationCanceledException();
                IUpdate u = encontrados[i];
                bool driver = u.Type == UpdateType.utDriver;
                bool opcional = driver;
                var u3 = u as IUpdate3;
                if (u3 != null) { try { if (u3.BrowseOnly) opcional = true; } catch { } }
                bool interativa = false;
                try { interativa = u.InstallationBehavior.CanRequestUserInput; } catch { }
                long tamanho = 0;
                try { tamanho = (long)u.MaxDownloadSize; } catch { }
                try { if (!u.EulaAccepted) u.AcceptEula(); }
                catch (Exception ex) { Log("Não foi possível aceitar a licença de " + u.Title + ": " + Erro(ex)); }
                rb.Colecao.Add(u);
                rb.Itens.Add(new ItemUpdate { Titulo = u.Title, Opcional = opcional,
                    Driver = driver, Interativa = interativa, TamanhoBytes = tamanho });
                if (opcional) rb.Opcionais++;
                if (driver) rb.Drivers++;
                if (interativa) rb.Interativas++;
            }
            return rb;
        }

        // Baixa cada atualizacao individualmente com persistencia (ate 3 tentativas
        // por item, limite de 3 minutos sem avanco), telemetria real de velocidade,
        // ping Microsoft e tempo estimado. Uma atualizacao travada nao derruba as demais.
        public void Baixar(ResultadoBusca busca, ControleExecucao controle)
        {
            if (busca == null || busca.Total == 0) return;
            ping.AtualizarSeNecessario();
            var fila = new EstimadorFila(busca.Total);

            for (int i = 0; i < busca.Total; i++)
            {
                if (controle != null && !controle.Prosseguir())
                    throw new OperationCanceledException("Download interrompido pelo técnico.");

                ItemUpdate item = busca.Itens[i];
                IUpdate update = busca.Colecao[i];
                int indiceHumano = i + 1;

                bool jaNoCache = false;
                try { jaNoCache = update.IsDownloaded; } catch { }
                if (jaNoCache)
                {
                    item.Baixado = true;
                    item.Resultado = null;
                    Log(string.Format("[{0}/{1}] Já baixada no cache: {2}", indiceHumano, busca.Total, item.Titulo));
                    NotificarDetalhe(new ProgressoUpdate
                    {
                        EhDownload = true,
                        PercentualGeral = indiceHumano * 100 / busca.Total,
                        IndiceItem = indiceHumano,
                        TotalItens = busca.Total,
                        PercentualItem = 100,
                        Titulo = item.Titulo,
                        FaseItem = "Já baixada",
                        BytesBaixados = item.TamanhoBytes,
                        BytesTotal = item.TamanhoBytes,
                        PingMs = ping.UltimoMs,
                        Tentativa = 1,
                        TotalTentativas = 3
                    });
                    continue;
                }

                var relogioItem = Stopwatch.StartNew();
                BaixarUmItem(item, update, i, busca.Total, fila, controle);
                relogioItem.Stop();
                fila.RegistrarConcluido(relogioItem.Elapsed);
            }
        }

        void BaixarUmItem(ItemUpdate item, IUpdate update, int indiceZero, int total,
            EstimadorFila fila, ControleExecucao controle)
        {
            const int MAX_TENTATIVAS = 3;
            int indiceHumano = indiceZero + 1;

            for (int tentativa = 1; tentativa <= MAX_TENTATIVAS; tentativa++)
            {
                if (controle != null && !controle.Prosseguir())
                    throw new OperationCanceledException("Download interrompido pelo técnico.");

                string tamTxt = item.TamanhoBytes > 0
                    ? " (" + EstimadorProgresso.FormatarBytes(item.TamanhoBytes) + ")"
                    : "";
                Log(string.Format("[{0}/{1}] Baixando{2}: {3}{4}",
                    indiceHumano, total,
                    tentativa > 1 ? string.Format(" (tentativa {0}/{1})", tentativa, MAX_TENTATIVAS) : "",
                    item.Titulo, tamTxt));

                var estimador = new EstimadorProgresso();
                var relogio = Stopwatch.StartNew();
                int pctAtual = 0;
                long bytesBaixados = 0;
                long bytesTotal = item.TamanhoBytes;
                string faseAtual = "Inicializando";

                try
                {
                    var col = NovaColecao();
                    col.Add(update);
                    IUpdateDownloader dl = ObterSessao().CreateUpdateDownloader();
                    dl.Updates = col;
                    try { dl.Priority = DownloadPriority.dpHigh; } catch { }
                    IDownloadJob job = dl.BeginDownload(new CallbackDownload(), new CallbackFim(), null);
                    IDownloadResult resultado;
                    try
                    {
                        Esperar(delegate { return job.IsCompleted; }, delegate
                        {
                            IDownloadProgress p = job.GetProgress();
                            TimeSpan agora = relogio.Elapsed;
                            pctAtual = Math.Max(0, Math.Min(100, p.CurrentUpdatePercentComplete));
                            long tb = 0, tt = 0;
                            try { tb = (long)p.TotalBytesDownloaded; } catch { }
                            try { tt = (long)p.TotalBytesToDownload; } catch { }
                            if (tt <= 0) tt = item.TamanhoBytes;
                            bytesBaixados = tb;
                            bytesTotal = tt;
                            faseAtual = TraduzirFaseDownload((int)p.CurrentUpdateDownloadPhase);

                            if (tb > 0 || tt > 0) estimador.RegistrarBytes(tb, tt, agora);
                            estimador.RegistrarPercentual(pctAtual, agora);
                            ping.AtualizarSeNecessario();

                            TimeSpan? etaItem = estimador.TempoRestante(agora);
                            TimeSpan? etaGeral = fila.TempoRestanteGeral(etaItem, agora);
                            int geral = (indiceZero * 100 + pctAtual) / total;

                            NotificarDetalhe(new ProgressoUpdate
                            {
                                EhDownload = true,
                                PercentualGeral = Math.Max(0, Math.Min(100, geral)),
                                IndiceItem = indiceHumano,
                                TotalItens = total,
                                PercentualItem = pctAtual,
                                Titulo = item.Titulo,
                                FaseItem = faseAtual,
                                BytesBaixados = bytesBaixados,
                                BytesTotal = bytesTotal,
                                VelocidadeBytesPorSeg = estimador.VelocidadeBytesPorSeg,
                                PingMs = ping.UltimoMs,
                                DecorridoItem = agora,
                                TempoSemMudanca = estimador.TempoSemMudanca(agora),
                                TempoRestanteItem = etaItem,
                                TempoRestanteGeral = etaGeral,
                                Tentativa = tentativa,
                                TotalTentativas = MAX_TENTATIVAS
                            });

                            // Bytes ou fase avancando renovam o prazo de 3 minutos.
                            return tb + ":" + pctAtual + ":" + (int)p.CurrentUpdateDownloadPhase;
                        }, job.RequestAbort, controle, TimeSpan.FromMinutes(3), "Download", null);

                        resultado = dl.EndDownload(job);
                    }
                    finally { LimparSeConcluido(delegate { return job.IsCompleted; }, job.CleanUp); }

                    RegistrarResultadoDownload(item,
                        delegate { return update.IsDownloaded; },
                        delegate
                        {
                            var r = resultado.GetUpdateResult(0);
                            return new ResultadoComItem { Codigo = r.ResultCode, HResult = r.HResult };
                        }, Log);

                    if (item.Baixado)
                    {
                        Log(string.Format("  [download ok] {0} ({1})",
                            item.Titulo, EstimadorProgresso.FormatarDuracao(relogio.Elapsed)));
                        return;
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (WindowsUpdateEmAndamentoException) { throw; }
                catch (TimeoutException ex)
                {
                    item.Resultado = "download travou sem progresso (" + ex.Message + ")";
                    Log(string.Format("  [tempo limite {0}/{1}] {2} — sem avanço por 3 min.",
                        tentativa, MAX_TENTATIVAS, item.Titulo));
                }
                catch (Exception ex)
                {
                    item.Resultado = "falha no download: " + Erro(ex);
                    Log(string.Format("  [erro {0}/{1}] {2} — {3}",
                        tentativa, MAX_TENTATIVAS, item.Titulo, Erro(ex)));
                }

                if (tentativa < MAX_TENTATIVAS)
                {
                    Log(string.Format("  Repetindo download de {0} em 8 segundos...", item.Titulo));
                    if (!AguardarCurto(8, controle))
                        throw new OperationCanceledException("Download interrompido pelo técnico.");
                }
            }
        }

        // Instala cada atualizacao baixada individualmente, mantendo status real,
        // progresso por item e ETA honesto a cada segundo, sem abortar instalacao ativa.
        public void Instalar(ResultadoBusca busca, ControleExecucao controle)
        {
            IUpdateSession3 s = ObterSessao();
            int total = busca.Baixados;
            RebootNecessario = false;
            var normais = new List<int>();
            var exclusivas = new List<int>();
            for (int i = 0; i < busca.Total; i++)
            {
                if (!busca.Itens[i].Baixado) continue;
                int impacto = 0;
                try { impacto = (int)busca.Colecao[i].InstallationBehavior.Impact; } catch { }
                if (impacto == 2) exclusivas.Add(i);
                else normais.Add(i);
            }

            var ordem = new List<int>();
            ordem.AddRange(normais);
            ordem.AddRange(exclusivas);

            var fila = new EstimadorFila(total);
            int concluidas = 0;
            for (int k = 0; k < ordem.Count; k++)
            {
                int idxOriginal = ordem[k];
                bool ehExclusiva = exclusivas.Contains(idxOriginal);
                if (controle != null && !controle.Prosseguir()) break;
                if (ehExclusiva && RebootNecessario) break;

                var relogioItem = Stopwatch.StartNew();
                bool pedirRebootAntes = InstalarUmItem(s, busca, idxOriginal, concluidas, total, fila, controle);
                relogioItem.Stop();
                fila.RegistrarConcluido(relogioItem.Elapsed);
                concluidas++;

                if (pedirRebootAntes || (ehExclusiva && RebootNecessario)) break;
            }
            foreach (var item in busca.Itens)
                if (item.Resultado == null) item.Resultado = "pendente (instalação não iniciada)";
        }

        bool InstalarUmItem(IUpdateSession3 s, ResultadoBusca busca, int idxOriginal,
            int jaConcluidas, int total, EstimadorFila fila, ControleExecucao controle)
        {
            if (controle != null && !controle.Prosseguir()) return false;
            ItemUpdate item = busca.Itens[idxOriginal];
            int indiceHumano = jaConcluidas + 1;
            var estimador = new EstimadorProgresso();
            var relogio = Stopwatch.StartNew();

            try
            {
                IUpdateInstaller inst = s.CreateUpdateInstaller();
                if (inst.IsBusy) throw new WindowsUpdateEmAndamentoException(
                    "Outra instalação do Windows Update está em andamento. Aguarde sua conclusão antes de retomar.");
                if (inst.RebootRequiredBeforeInstallation)
                {
                    RebootNecessario = true;
                    Log("O Windows exige reinicialização antes de instalar as atualizações restantes.");
                    return true;
                }

                Log(string.Format("[{0}/{1}] Instalando: {2}", indiceHumano, total, item.Titulo));
                var col = NovaColecao();
                col.Add(busca.Colecao[idxOriginal]);
                inst.Updates = col;
                inst.AllowSourcePrompts = false;
                var inst2 = inst as IUpdateInstaller2;
                if (inst2 != null) inst2.ForceQuiet = true;

                IInstallationJob job = inst.BeginInstall(new CallbackInstalacao(), new CallbackFim(), null);
                IInstallationResult resultado;
                try
                {
                    Esperar(delegate { return job.IsCompleted; }, delegate
                    {
                        IInstallationProgress p = job.GetProgress();
                        TimeSpan agora = relogio.Elapsed;
                        int pctItem = Math.Max(0, Math.Min(100, p.CurrentUpdatePercentComplete));
                        estimador.RegistrarPercentual(pctItem, agora);
                        ping.AtualizarSeNecessario();

                        TimeSpan? etaItem = estimador.TempoRestante(agora);
                        TimeSpan? etaGeral = fila.TempoRestanteGeral(etaItem, agora);
                        int geral = total > 0 ? (jaConcluidas * 100 + pctItem) / total : 100;

                        NotificarDetalhe(new ProgressoUpdate
                        {
                            EhDownload = false,
                            PercentualGeral = Math.Max(0, Math.Min(100, geral)),
                            IndiceItem = indiceHumano,
                            TotalItens = total,
                            PercentualItem = pctItem,
                            Titulo = item.Titulo,
                            FaseItem = DescreverFaseInstalacao(pctItem),
                            PingMs = ping.UltimoMs,
                            DecorridoItem = agora,
                            TempoSemMudanca = estimador.TempoSemMudanca(agora),
                            TempoRestanteItem = etaItem,
                            TempoRestanteGeral = etaGeral,
                            Tentativa = 1,
                            TotalTentativas = 1
                        });

                        return pctItem.ToString();
                    }, null, null, TimeSpan.Zero, "Instalação", null); // Nunca aborta uma instalacao ativa.

                    resultado = inst.EndInstall(job);
                }
                finally { LimparSeConcluido(delegate { return job.IsCompleted; }, job.CleanUp); }

                RegistrarResultadoInstalacao(item,
                    delegate
                    {
                        var r = resultado.GetUpdateResult(0);
                        return new ResultadoComItem { Codigo = r.ResultCode, HResult = r.HResult };
                    }, Log);
                Log(string.Format("  Tempo desta atualização: {0}", EstimadorProgresso.FormatarDuracao(relogio.Elapsed)));

                if (resultado.RebootRequired) RebootNecessario = true;
            }
            catch (WindowsUpdateEmAndamentoException) { throw; }
            catch (Exception ex)
            {
                if (item.Resultado == null) item.Resultado = "falhou: " + Erro(ex);
                Log("Falha na instalação de " + item.Titulo + ": " + Erro(ex));
            }
            return false;
        }

        void NotificarDetalhe(ProgressoUpdate p)
        {
            if (AoProgressoDetalhado != null) AoProgressoDetalhado(p);
            if (p.EhDownload && AoProgredirDownload != null)
                AoProgredirDownload(p.PercentualGeral, p.IndiceItem, p.PercentualItem, p.Titulo);
            else if (!p.EhDownload && AoProgredirInstalacao != null)
                AoProgredirInstalacao(p.PercentualGeral, p.IndiceItem, p.PercentualItem, p.Titulo);
        }

        static bool AguardarCurto(int segundos, ControleExecucao controle)
        {
            for (int i = 0; i < segundos * 4; i++)
            {
                if (controle != null && controle.Parando) return false;
                Thread.Sleep(250);
            }
            return true;
        }

        internal static void NotificarProgressoInstalacao(ResultadoBusca busca, List<int> indices,
            int jaConcluidas, int total, int indiceParte, int percentualParte, int percentualItem,
            Action<int, int, int, string> progresso)
        {
            if (progresso == null || indices.Count == 0 || total <= 0) return;
            int k = Math.Max(0, Math.Min(indiceParte, indices.Count - 1));
            int original = indices[k];
            int geral = (jaConcluidas * 100 + percentualParte * indices.Count) / total;
            // A posicao na fila baixada e diferente do indice na busca original:
            // itens sem download e exclusivas podem deixar lacunas na busca.
            progresso(Math.Max(0, Math.Min(geral, 100)), jaConcluidas + k + 1, percentualItem,
                busca.Itens[original].Titulo);
        }

        void Esperar(Func<bool> concluido, Func<string> progresso, Action abortar,
            ControleExecucao controle, TimeSpan limite, string operacao,
            Action<TimeSpan, TimeSpan> aoTick)
        {
            try
            {
                EsperaWindowsUpdate.AguardarComTick(concluido, progresso, abortar, controle, limite,
                    AoAguardar, Log, operacao, aoTick);
            }
            catch (TimeoutException) { throw; }
            catch (OperationCanceledException) { throw; }
            catch (WindowsUpdateEmAndamentoException) { throw; }
            catch (Exception ex)
            {
                // Uma falha de consulta nao prova que o instalador terminou.
                throw new WindowsUpdateEmAndamentoException("Perdi a comunicação com o Windows Update: " + Erro(ex) +
                    ". As próximas etapas foram suspensas; o estado foi preservado.");
            }
        }

        static UpdateCollection NovaColecao()
        {
            return (UpdateCollection)Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl"));
        }

        static void LimparSeConcluido(Func<bool> concluido, Action limpar)
        {
            // CleanUp tambem espera: chama-lo em job ativo recriaria o travamento.
            try { if (concluido()) limpar(); } catch { }
        }

        // Callbacks publicos e visiveis ao COM apesar do ComVisible(false) do
        // assembly. Nao acessam a UI nem seguram referencias ao job. O polling
        // de IsCompleted/GetProgress funciona mesmo se uma notificacao se perder.
        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        public class CallbackFim : ISearchCompletedCallback, IDownloadCompletedCallback, IInstallationCompletedCallback
        {
            public void Invoke(ISearchJob job, ISearchCompletedCallbackArgs e) { }
            public void Invoke(IDownloadJob job, IDownloadCompletedCallbackArgs e) { }
            public void Invoke(IInstallationJob job, IInstallationCompletedCallbackArgs e) { }
        }
        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        public class CallbackDownload : IDownloadProgressChangedCallback
        {
            public void Invoke(IDownloadJob job, IDownloadProgressChangedCallbackArgs e) { }
        }
        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        public class CallbackInstalacao : IInstallationProgressChangedCallback
        {
            public void Invoke(IInstallationJob job, IInstallationProgressChangedCallbackArgs e) { }
        }
    }
}
