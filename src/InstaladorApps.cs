using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace AutoInstall
{
    // Instalacao dos programas escolhidos na primeira tela e atualizacao geral
    // dos que ja estao na maquina.
    //
    // Cada app do catalogo traz uma ou mais vias de instalacao em ordem de
    // preferencia (winget, Microsoft Store, script PowerShell, instalador
    // oficial do fabricante). Elas sao tentadas uma a uma ate a maquina provar
    // que o programa esta la — quem decide se instalou e o sistema, nunca o
    // codigo de saida do instalador.
    public class ProgressoPacote
    {
        public int PercentualGeral;
        public int IndiceItem;
        public int TotalItens;
        public string NomeItem;
        public string Subtitulo;
        public string FaseItem;
        public int PercentualItem;
        public long BytesBaixados;
        public long BytesTotal;
        public double VelocidadeBytesPorSeg;
        public int PingMs;
        public TimeSpan DecorridoItem;
        public TimeSpan TempoSemMudanca;
        public TimeSpan? TempoRestanteItem;
        public TimeSpan? TempoRestanteGeral;
    }

    public class InstaladorApps
    {
        const string ARGS_COMUNS =
            " --accept-package-agreements --accept-source-agreements --disable-interactivity";

        // 0x8A15002B: "nenhuma atualizacao aplicavel" - ja esta na ultima versao.
        const int COD_SEM_ATUALIZACAO = unchecked((int)0x8A15002B);
        // 0x8A150011: o hash do instalador nao confere com o do manifesto.
        const int COD_HASH = unchecked((int)0x8A150011);
        const int COD_TEMPO_ESGOTADO = -2;

        string winget;
        bool hashLiberado;
        readonly MedidorPing ping = new MedidorPing();

        // ------------------------------------------------------------------
        // winget: localizar e, se preciso, instalar (comum logo apos formatar)
        // ------------------------------------------------------------------

        string Localizar()
        {
            try
            {
                string alias = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Microsoft\WindowsApps\winget.exe");
                if (File.Exists(alias)) return alias;
            }
            catch { }
            var r = Executor.Rodar("where.exe", "winget.exe");
            if (r.Ok)
            {
                foreach (string l in r.Saida.Replace("\r", "\n").Split('\n'))
                {
                    string cand = l.Trim();
                    if (cand.Length > 0 && File.Exists(cand)) return cand;
                }
            }
            return null;
        }

        public bool TemWinget { get { return winget != null; } }

        public bool Garantir(Action<string> log)
        {
            winget = Localizar();
            if (winget != null)
            {
                var t = Executor.Rodar(winget, "--version");
                if (t.Ok) { log("winget disponível (" + t.Saida.Trim() + ")."); return true; }
            }

            log("winget não encontrado; instalando o App Installer da Microsoft...");
            try { BootstrapWinget(log); }
            catch (Exception ex) { log("Falha ao baixar/instalar o winget: " + ex.Message); }

            winget = Localizar();
            if (winget != null && Executor.Rodar(winget, "--version").Ok)
            {
                log("winget instalado com sucesso.");
                return true;
            }
            winget = null;
            log("AVISO: winget indisponível — só as vias alternativas de cada programa serão usadas.");
            return false;
        }

        void BootstrapWinget(Action<string> log)
        {
            Tls12();
            string tmp = Path.Combine(Path.GetTempPath(), "slt-winget");
            Directory.CreateDirectory(tmp);

            string[][] arquivos = new string[][]
            {
                new string[] { "https://aka.ms/Microsoft.VCLibs.x64.14.00.Desktop.appx", "vclibs.appx" },
                new string[] { "https://github.com/microsoft/microsoft-ui-xaml/releases/download/v2.8.6/Microsoft.UI.Xaml.2.8.x64.appx", "uixaml.appx" },
                new string[] { "https://aka.ms/getwinget", "appinstaller.msixbundle" }
            };
            using (var wc = new WebClient())
            {
                foreach (string[] a in arquivos)
                {
                    log("Baixando " + a[1] + "...");
                    wc.DownloadFile(a[0], Path.Combine(tmp, a[1]));
                }
            }

            log("Registrando os pacotes do App Installer...");
            RodarPowerShell(
                "Add-AppxPackage -Path '" + Path.Combine(tmp, "vclibs.appx") + "' -ErrorAction SilentlyContinue\r\n" +
                "Add-AppxPackage -Path '" + Path.Combine(tmp, "uixaml.appx") + "' -ErrorAction SilentlyContinue\r\n" +
                "Add-AppxPackage -Path '" + Path.Combine(tmp, "appinstaller.msixbundle") + "'\r\n",
                null);
        }

        static void Tls12()
        {
            ServicePointManager.SecurityProtocol =
                ServicePointManager.SecurityProtocol | SecurityProtocolType.Tls12;
        }

        // ------------------------------------------------------------------
        // Etapa 0: por os PROPRIOS instaladores em dia
        // ------------------------------------------------------------------

        // Instalador desatualizado e a maior causa de falha na instalacao dos
        // programas. Sao tres coisas velhas diferentes, e cada uma quebra de um
        // jeito:
        //
        //   1. O winget em si. Versao antiga nao entende manifestos novos e
        //      falha em pacotes que funcionam em qualquer maquina em dia.
        //   2. O cliente da Loja. Desatualizado, derruba a fonte msstore
        //      inteira - e com ela todo app que so existe como pacote da Loja.
        //   3. O CATALOGO local de manifestos. Este e o mais traicoeiro: o
        //      winget guarda um indice em cache e, quando o fabricante
        //      republica o instalador, o hash do manifesto em cache fica
        //      velho e a instalacao morre em 0x8A150011. O app ja sabia se
        //      recuperar disso repetindo com --ignore-security-hash; agora
        //      ataca a causa, baixando o indice novo antes de comecar.
        //
        // Roda antes da instalacao dos programas E antes da atualizacao geral,
        // uma unica vez por execucao.
        public void Preparar(Estado estado, Action<string> log, Action<int, string> progresso,
            ControleExecucao controle)
        {
            Prog(progresso, 5, "Procurando o winget nesta máquina...");
            Garantir(log);
            string antes = VersaoWinget();
            if (antes != null) estado.Preparo.Add("winget encontrado na versão " + antes + ".");

            if (controle != null && !controle.Prosseguir()) return;

            // 1) winget e cliente da Loja, pela API da Loja - ela nao depende
            //    de nenhum dos dois estar funcionando. E o passo mais demorado
            //    da etapa, entao o ponto de checagem vem antes dele.
            Prog(progresso, 12, "Atualizando o App Installer e a Microsoft Store...");
            var loja = new LojaAppInstaller();
            loja.AoLogar = log;
            loja.AoProgredir = delegate(int pct, string detalhe)
            {
                Prog(progresso, 12 + pct * 33 / 100, detalhe);
            };
            bool lojaOk = loja.Atualizar(controle);
            if (lojaOk)
                estado.Preparo.Add(loja.Atualizados == 0
                    ? "App Installer e Microsoft Store já estavam em dia."
                    : string.Format("{0} instalador(es) atualizado(s) pela Loja{1}.",
                        loja.Atualizados, loja.Erros > 0 ? ", " + loja.Erros + " com erro" : ""));
            else
                estado.Preparo.Add("Não consegui atualizar os instaladores pela Loja.");

            if (controle != null && !controle.Prosseguir()) return;

            // 2) Segunda via para o proprio winget, caso a Loja nao tenha dado
            //    conta. 0x8A15002B aqui e boa noticia: ja esta na ultima.
            if (winget != null)
            {
                Prog(progresso, 48, "Conferindo a versão do winget...");
                var r = Executor.RodarComVigilia(winget,
                    "upgrade --id Microsoft.AppInstaller -e --silent" + ARGS_COMUNS,
                    Encoding.UTF8, null, controle,
                    TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(10),
                    delegate(TimeSpan dec, TimeSpan sem)
                    {
                        Prog(progresso, 48, "Conferindo a versão do winget... (" +
                            EstimadorProgresso.FormatarRelogio(dec) + ")");
                    });
                if (r.Codigo == 0) log("winget: pacote do App Installer atualizado.");
                else if (r.Expirou) log("winget: verificação do App Installer atingiu o tempo limite; seguindo.");
            }

            // 3) Reencontra o winget: o pacote acabou de ser trocado por
            //    baixo. Nao ha PATH a recarregar - o alias do App Installer
            //    fica sempre no mesmo lugar
            //    (%LOCALAPPDATA%\Microsoft\WindowsApps\winget.exe) e
            //    Localizar() o acha por caminho absoluto, sem depender do
            //    ambiente do processo.
            Prog(progresso, 58, "Reconferindo o winget...");
            winget = Localizar();
            string depois = VersaoWinget();
            if (depois != null && antes != null && depois != antes)
            {
                log(string.Format("winget atualizado: {0} → {1}.", antes, depois));
                estado.Preparo.Add(string.Format("winget atualizado: {0} → {1}.", antes, depois));
            }
            else if (depois != null && antes == null)
            {
                log("winget instalado nesta máquina: versão " + depois + ".");
                estado.Preparo.Add("winget instalado: versão " + depois + ".");
            }

            if (winget == null)
            {
                log("AVISO: winget continua indisponível — as instalações vão usar só as vias alternativas.");
                estado.Preparo.Add("winget indisponível: só as vias alternativas foram usadas.");
                estado.Salvar();
                Prog(progresso, 100, "");
                return;
            }

            if (controle != null && !controle.Prosseguir()) return;

            // 4) Faxina de disco, nao parte da correcao: aqui ficam os
            //    INSTALADORES ja baixados, nao os manifestos. O indice de
            //    manifestos - a causa do hash velho - mora no LocalState do
            //    pacote do App Installer e quem renova e o passo 5. Esta
            //    pasta so cresce (centenas de MB em maquina usada); o custo
            //    de limpar e rebaixar o que fosse reaproveitado.
            Prog(progresso, 70, "Limpando o cache de instaladores...");
            LimparCache(estado, log);

            // 5) O indice de manifestos - o item 3 da explicacao la em cima.
            Prog(progresso, 82, "Baixando os catálogos de pacotes mais recentes...");
            AtualizarFontes(estado, log, progresso, controle);

            estado.Salvar();
            Prog(progresso, 100, "Instaladores prontos.");
        }

        static void Prog(Action<int, string> progresso, int pct, string detalhe)
        {
            if (progresso != null) progresso(pct, detalhe);
        }

        string VersaoWinget()
        {
            if (winget == null) return null;
            var r = Executor.Rodar(winget, "--version");
            if (!r.Ok || r.Saida == null) return null;
            string v = r.Saida.Trim();
            return v.Length == 0 ? null : v;
        }

        void LimparCache(Estado estado, Action<string> log)
        {
            try
            {
                string pasta = Path.Combine(Path.GetTempPath(), "WinGet");
                if (!Directory.Exists(pasta)) return;
                long bytes = 0;
                try
                {
                    foreach (string f in Directory.GetFiles(pasta, "*", SearchOption.AllDirectories))
                        bytes += new FileInfo(f).Length;
                }
                catch { }
                // Arquivo travado por outro processo e ignorado de proposito:
                // limpar o cache e higiene, nao pre-requisito.
                ApagarOQuePuder(pasta);
                // Abaixo de 1 MB nao vale linha no relatorio - e o caso de
                // uma maquina recem-formatada, onde ainda nao ha cache nenhum.
                if (bytes >= 1048576)
                {
                    string m = string.Format("Cache de instaladores limpo ({0:N0} MB).", bytes / 1048576);
                    log(m);
                    estado.Preparo.Add(m);
                }
            }
            catch (Exception ex)
            {
                log("Aviso: não consegui limpar o cache do winget — " + ex.Message);
            }
        }

        static void ApagarOQuePuder(string pasta)
        {
            foreach (string f in Directory.GetFiles(pasta))
            {
                try { File.Delete(f); }
                catch { }
            }
            foreach (string d in Directory.GetDirectories(pasta))
            {
                ApagarOQuePuder(d);
                try { Directory.Delete(d); }
                catch { }
            }
        }

        void AtualizarFontes(Estado estado, Action<string> log, Action<int, string> progresso,
            ControleExecucao controle)
        {
            log("Atualizando os catálogos de pacotes (winget e Microsoft Store)...");
            var r = Executor.RodarComVigilia(winget, "source update --disable-interactivity",
                Encoding.UTF8, delegate(string l)
                {
                    string t = l.Trim();
                    if (t.Length > 0) log("    " + t);
                }, controle, TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(8),
                delegate(TimeSpan dec, TimeSpan sem)
                {
                    Prog(progresso, 85, "Atualizando catálogos de pacotes... (" +
                        EstimadorProgresso.FormatarRelogio(dec) + ")");
                });
            if (r.Ok)
            {
                log("Catálogos atualizados — os manifestos agora são os mais recentes.");
                estado.Preparo.Add("Catálogos de pacotes atualizados.");
                return;
            }

            // Indice corrompido: reconstroi as fontes padrao do zero. So neste
            // caso, porque o reset apaga tambem qualquer fonte que o tecnico
            // tenha acrescentado a mao na maquina.
            log(string.Format("Falha ao atualizar os catálogos ({0}); reconstruindo as fontes...",
                r.Expirou ? "tempo limite" : string.Format("0x{0:X8}", r.Codigo)));
            Executor.RodarComVigilia(winget, "source reset --force --disable-interactivity",
                Encoding.UTF8, null, controle, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(4), null);
            var r2 = Executor.RodarComVigilia(winget, "source update --disable-interactivity",
                Encoding.UTF8, null, controle, TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(8),
                delegate(TimeSpan dec, TimeSpan sem)
                {
                    Prog(progresso, 92, "Reconstruindo catálogos de pacotes... (" +
                        EstimadorProgresso.FormatarRelogio(dec) + ")");
                });
            if (r2.Ok)
            {
                log("Fontes reconstruídas e catálogos atualizados.");
                estado.Preparo.Add("Fontes do winget reconstruídas e catálogos atualizados.");
            }
            else
            {
                log("Não consegui atualizar os catálogos; sigo com o que está em cache.");
                estado.Preparo.Add("Catálogos não puderam ser atualizados (segui com o cache local).");
            }
        }

        // ------------------------------------------------------------------
        // Disco de destino por aplicativo (padrao C:)
        // ------------------------------------------------------------------

        public static string NormalizarDisco(string disco)
        {
            if (string.IsNullOrEmpty(disco)) return "C";
            string t = disco.Trim();
            if (t.Length == 0) return "C";
            char c = char.ToUpperInvariant(t[0]);
            if (c < 'A' || c > 'Z') return "C";
            return c.ToString();
        }

        // Retorna null para o disco C: (usa o caminho padrao do Windows/instalador)
        // ou "<Disco>:\Program Files\<NomeSanitizado>" quando outro disco for escolhido.
        public static string PastaDestinoNoDisco(AppCatalogo alvo, string disco)
        {
            string d = NormalizarDisco(disco);
            if (d == "C" || alvo == null) return null;
            return d + @":\Program Files\" + NomeSeguro(alvo.Nome, alvo.Chave);
        }

        // Nome do programa como nome de pasta ou arquivo valido no Windows.
        public static string NomeSeguro(string nomeApp, string reserva)
        {
            string nome = nomeApp ?? reserva ?? "App";
            int par = nome.IndexOf('(');
            if (par > 0) nome = nome.Substring(0, par);
            var sb = new StringBuilder();
            char[] invalidos = Path.GetInvalidFileNameChars();
            foreach (char ch in nome.Trim())
            {
                if (Array.IndexOf(invalidos, ch) >= 0) continue;
                sb.Append(ch);
            }
            string limpo = sb.ToString().Trim().TrimEnd('.');
            return limpo.Length == 0 ? (reserva ?? "App") : limpo;
        }

        public static string ArgumentosInstaladorComDisco(string extensao, string argsBase, string pastaDestino)
        {
            string b = argsBase == null ? "" : argsBase.Trim();
            if (string.IsNullOrEmpty(pastaDestino)) return b;
            string ext = (extensao ?? "").ToLowerInvariant();
            if (ext == ".msi")
            {
                string extra = string.Format("INSTALLDIR=\"{0}\" APPLICATIONFOLDER=\"{0}\" INSTALLLOCATION=\"{0}\"", pastaDestino);
                return b.Length == 0 ? extra : b + " " + extra;
            }
            if (b.IndexOf("/VERYSILENT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                b.IndexOf("/SILENT", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return b + " /DIR=\"" + pastaDestino + "\"";
            }
            if (string.Equals(b, "/S", StringComparison.OrdinalIgnoreCase) ||
                b.StartsWith("/S ", StringComparison.OrdinalIgnoreCase))
            {
                // NSIS exige /D= como ultimo argumento e sem aspas ao redor do caminho.
                return b + " /D=" + pastaDestino;
            }
            return b;
        }

        // ------------------------------------------------------------------
        // Instalacao de um app do catalogo
        // ------------------------------------------------------------------

        // "progresso" recebe (percentual, detalhe) e pode ser nulo.
        public AppInstalado Instalar(AppCatalogo alvo, Action<string> log, Action<int, string> progresso)
        {
            return Instalar(alvo, "C", log, progresso);
        }

        public AppInstalado Instalar(AppCatalogo alvo, string disco, Action<string> log, Action<int, string> progresso)
        {
            string discoEfetivo = NormalizarDisco(disco);
            var app = new AppInstalado();
            app.Nome = alvo.Nome;
            app.Id = alvo.Chave;
            app.Disco = discoEfetivo;

            // Ja esta na maquina? Nao mexe.
            string jaTem = Conferir(alvo);
            if (jaTem != null)
            {
                app.Versao = jaTem == "?" ? null : jaTem;
                app.Status = "já estava instalado";
                log(alvo.Nome + ": já estava instalado — mantido.");
                return app;
            }

            ClienteJogos cliente = ClienteJogos.De(alvo);
            if (cliente != null) return PrepararPeloCliente(alvo, cliente, app, log, progresso);

            if (discoEfetivo != "C" && !Directory.Exists(discoEfetivo + @":\"))
            {
                log(string.Format("{0}: disco {1}: indisponível no momento — usando o disco padrão C:.",
                    alvo.Nome, discoEfetivo));
                discoEfetivo = "C";
                app.Disco = "C";
            }

            string pastaDestino = PastaDestinoNoDisco(alvo, discoEfetivo);
            if (pastaDestino != null)
            {
                try { Directory.CreateDirectory(discoEfetivo + @":\Program Files"); }
                catch { }
                log(string.Format("{0}: disco selecionado {1}: ({2}).", alvo.Nome, discoEfetivo, pastaDestino));
            }

            string ultimoMotivo = null;
            for (int i = 0; i < alvo.Metodos.Length; i++)
            {
                MetodoInstalacao m = alvo.Metodos[i];
                if (m.Via == Via.Winget && winget == null)
                {
                    ultimoMotivo = "winget indisponível";
                    continue;
                }
                if (m.Via == Via.MSStore && winget == null)
                {
                    ultimoMotivo = "winget indisponível (a Loja é acionada por ele)";
                    continue;
                }

                if (i > 0)
                    log(string.Format("{0}: tentando pela via alternativa ({1})...", alvo.Nome, m.Rotulo));

                string motivo;
                bool jaEstava;
                bool usouPadrao;
                Executar(alvo, m, discoEfetivo, pastaDestino, log, progresso, out motivo, out jaEstava, out usouPadrao);
                if (motivo != null) ultimoMotivo = motivo;

                string versao = Conferir(alvo);
                if (versao != null)
                {
                    app.Versao = versao == "?" ? null : versao;
                    if (usouPadrao) app.Disco = "C";
                    app.Status = jaEstava
                        ? "já estava instalado/atualizado"
                        : (i == 0 ? "instalado" : "instalado (" + m.Rotulo + ")");
                    if (ClienteJogos.BaixaAoAbrir(alvo)) app.Status += " — o restante do jogo é baixado ao abrir";
                    if (alvo.Chave == "luanti")
                        try
                        {
                            if (ClienteJogos.AtalhoDePortatil(alvo, "luanti.exe") == null)
                                log(alvo.Nome + ": não encontrei o programa para criar o atalho.");
                        }
                        catch (Exception ex) { log(alvo.Nome + ": atalho não criado — " + ex.Message); }
                    log(string.Format("{0} — {1}{2}", app.Nome, app.Status,
                        app.Versao == null ? "" : " (versão " + app.Versao + ")"));
                    return app;
                }
            }

            app.Status = "falhou" + (ultimoMotivo == null ? "" : ": " + ultimoMotivo);
            log(alvo.Nome + " — " + app.Status);
            return app;
        }

        // Garante o cliente em silencio e deixa o atalho que abre a instalacao
        // do jogo. O download depende da conta do usuario (ver ClienteJogos).
        AppInstalado PrepararPeloCliente(AppCatalogo alvo, ClienteJogos cliente, AppInstalado app,
            Action<string> log, Action<int, string> progresso)
        {
            app.Disco = "C";
            try
            {
                AppInstalado c = Instalar(Catalogo.Achar(cliente.Chave), "C", log, progresso);
                if (Conferir(Catalogo.Achar(cliente.Chave)) == null)
                {
                    app.Status = "falhou: " + cliente.Nome + " não pôde ser instalado (" + c.Status + ")";
                    log(alvo.Nome + " — " + app.Status);
                    return app;
                }
                string atalho = cliente.CriarAtalho(ClienteJogos.PastaAtalhos(), alvo.Nome, alvo.Metodos[0].Alvo);
                app.Status = cliente.Status;
                log(alvo.Nome + ": atalho criado em " + atalho + ".");
            }
            catch (Exception ex)
            {
                app.Status = "falhou: não consegui criar o atalho do jogo (" + ex.Message + ")";
                log(alvo.Nome + " — " + app.Status);
            }
            return app;
        }

        // Para instaladores que, no fim, abrem o programa e continuam rodando:
        // espera o registro de desinstalacao aparecer, nao o processo sair, e
        // fecha o que o instalador deixou aberto.
        static ResultadoExec RodarAteRegistrar(string exe, string args, string nome, Action<string> log)
        {
            var r = new ResultadoExec();
            DateTime inicio = DateTime.Now;
            using (Process p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false }))
            {
                while ((DateTime.Now - inicio).TotalMinutes < 15)
                {
                    bool saiu = p.WaitForExit(3000);
                    if (VersaoNoRegistro(nome) != null)
                    {
                        if (!saiu) p.WaitForExit(30000);
                        FecharAbertosDesde(inicio, nome, log);
                        try { if (!p.HasExited) p.Kill(); } catch { }
                        return r;
                    }
                    if (saiu && (DateTime.Now - p.ExitTime).TotalSeconds > 60) { r.Codigo = p.ExitCode == 0 ? -1 : p.ExitCode; return r; }
                }
                try { if (!p.HasExited) p.Kill(); } catch { }
            }
            r.Codigo = -1;
            return r;
        }

        // So fecha processos abertos por esta instalacao cujo nome comeca com a
        // primeira palavra do programa ("Roblox Player" -> RobloxPlayerBeta).
        static void FecharAbertosDesde(DateTime inicio, string nome, Action<string> log)
        {
            string prefixo = nome.Split(' ')[0];
            foreach (Process p in Process.GetProcesses())
                try
                {
                    if (p.ProcessName.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase) && p.StartTime >= inicio)
                    {
                        p.Kill();
                        log("    janela aberta pelo instalador fechada (" + p.ProcessName + ").");
                    }
                }
                catch { }
        }

        // Roda UM metodo. Nao decide nada sobre sucesso: quem confere e o
        // chamador, olhando a maquina.
        void Executar(AppCatalogo alvo, MetodoInstalacao m, string discoEfetivo, string pastaDestino,
            Action<string> log, Action<int, string> progresso, out string motivo, out bool jaEstava, out bool usouPadrao)
        {
            motivo = null;
            jaEstava = false;
            usouPadrao = false;
            try
            {
                switch (m.Via)
                {
                    case Via.Winget:
                        PorWinget(alvo, m, "", pastaDestino, log, progresso, out motivo, out jaEstava, out usouPadrao);
                        return;
                    case Via.MSStore:
                        PorLoja(alvo, m, pastaDestino, log, progresso, out motivo, out jaEstava, out usouPadrao);
                        return;
                    case Via.PowerShell:
                        if (discoEfetivo != "C")
                        {
                            log(alvo.Nome + ": o script oficial do fabricante usa o caminho padrão do sistema (C:).");
                            usouPadrao = true;
                        }
                        PorPowerShell(alvo, m, log, out motivo);
                        return;
                    case Via.Direto:
                        PorInstaladorOficial(alvo, m, pastaDestino, log, progresso, out motivo);
                        return;
                    case Via.ODT:
                        if (discoEfetivo != "C")
                        {
                            log(alvo.Nome + ": o Microsoft 365 Click-to-Run é instalado obrigatoriamente no disco do sistema (C:).");
                            usouPadrao = true;
                        }
                        PorOfficeDeploymentTool(log, progresso, out motivo);
                        return;
                    case Via.GitHub:
                        PorReleaseGitHub(alvo, m, pastaDestino, log, progresso, out motivo);
                        return;
                }
            }
            catch (Exception ex)
            {
                motivo = ex.Message;
                log(alvo.Nome + ": erro na via " + m.Rotulo + " — " + ex.Message);
            }
        }

        void PorWinget(AppCatalogo alvo, MetodoInstalacao m, string extras, string pastaDestino, Action<string> log,
            Action<int, string> progresso, out string motivo, out bool jaEstava, out bool usouPadrao)
        {
            usouPadrao = false;
            string argLocal = string.IsNullOrEmpty(pastaDestino) ? "" : " --location \"" + pastaDestino + "\"";
            string args = "install --id " + m.Alvo + " -e --silent" + argLocal + ARGS_COMUNS + extras;

            ResultadoExec r = null;
            ParseWinget parse = null;
            for (int tentativa = 1; tentativa <= 2; tentativa++)
            {
                parse = new ParseWinget(log, progresso, alvo.Nome);
                r = Executor.RodarComVigilia(winget, args, Encoding.UTF8, parse.Linha, null,
                    TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(20),
                    delegate(TimeSpan dec, TimeSpan sem)
                    {
                        if (progresso != null)
                            progresso(parse.UltimoPercentual, parse.FormatarDetalhe(dec, sem));
                    });
                if (!r.Expirou) break;
                if (tentativa < 2)
                {
                    log(alvo.Nome + ": winget ficou sem avanço; encerrando processo travado e tentando novamente (2/2)...");
                    Thread.Sleep(5000);
                }
            }

            motivo = r.Expirou ? "tempo limite sem avanço no winget" : parse.UltimaMensagem;
            jaEstava = SemAtualizacao(r);
            if (r.Codigo == 0 || jaEstava) return;

            log(string.Format("{0}: winget retornou 0x{1:X8}{2}", alvo.Nome, r.Codigo,
                motivo == null ? "" : " — " + motivo));

            // Repeticao SO quando o problema e o hash. O caso classico e o
            // fabricante republicar o instalador no mesmo endereco e o hash do
            // manifesto do winget ficar velho: o download continua vindo do
            // site oficial por HTTPS, so a conferencia contra o manifesto e que
            // nao fecha. Repetir por qualquer outro motivo so gera ruido.
            if (extras.Length == 0 && FalhaDeHash(r, motivo) && LiberarHash(log))
            {
                log(alvo.Nome + ": hash do manifesto desatualizado — repetindo sem essa conferência...");
                string ignorado;
                bool ignorado2;
                bool ignorado3;
                PorWinget(alvo, m, " --ignore-security-hash --force", pastaDestino, log, progresso,
                    out ignorado, out ignorado2, out ignorado3);
                if (ignorado != null) motivo = ignorado;
                if (ignorado3) usouPadrao = true;
                if (Conferir(alvo) != null) return;
            }

            // Alguns instaladores no winget nao suportam --location e falham
            // quando recebem caminho personalizado. Nesse caso, tenta no padrao.
            if (!string.IsNullOrEmpty(pastaDestino) && extras.Length == 0 && Conferir(alvo) == null)
            {
                log(alvo.Nome + ": este instalador não aceitou caminho personalizado — repetindo no disco padrão (C:)...");
                string motivoPadrao;
                bool jaEstavaPadrao;
                bool padraoFlag;
                PorWinget(alvo, m, "", null, log, progresso, out motivoPadrao, out jaEstavaPadrao, out padraoFlag);
                if (motivoPadrao != null) motivo = motivoPadrao;
                if (jaEstavaPadrao) jaEstava = true;
                usouPadrao = true;
            }
        }

        void PorLoja(AppCatalogo alvo, MetodoInstalacao m, string pastaDestino, Action<string> log,
            Action<int, string> progresso, out string motivo, out bool jaEstava, out bool usouPadrao)
        {
            usouPadrao = false;
            string argLocal = string.IsNullOrEmpty(pastaDestino) ? "" : " --location \"" + pastaDestino + "\"";
            string args = "install --id " + m.Alvo + " -e --source msstore" + argLocal + ARGS_COMUNS;

            ResultadoExec r = null;
            ParseWinget parse = null;
            for (int tentativa = 1; tentativa <= 2; tentativa++)
            {
                parse = new ParseWinget(log, progresso, alvo.Nome);
                r = Executor.RodarComVigilia(winget, args, Encoding.UTF8, parse.Linha, null,
                    TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(20),
                    delegate(TimeSpan dec, TimeSpan sem)
                    {
                        if (progresso != null)
                            progresso(parse.UltimoPercentual, parse.FormatarDetalhe(dec, sem));
                    });
                if (!r.Expirou) break;
                if (tentativa < 2)
                {
                    log(alvo.Nome + ": Microsoft Store sem avanço; tentando novamente (2/2)...");
                    Thread.Sleep(5000);
                }
            }
            motivo = r.Expirou ? "tempo limite sem avanço na Microsoft Store" : parse.UltimaMensagem;
            jaEstava = SemAtualizacao(r);
            if (r.Codigo == 0 || jaEstava) return;

            if (!string.IsNullOrEmpty(pastaDestino) && Conferir(alvo) == null)
            {
                log(alvo.Nome + ": pacote da Microsoft Store segue o volume padrão do Windows — tentando sem caminho personalizado...");
                var parse2 = new ParseWinget(log, progresso, alvo.Nome);
                var r2 = Executor.RodarComVigilia(winget,
                    "install --id " + m.Alvo + " -e --source msstore" + ARGS_COMUNS,
                    Encoding.UTF8, parse2.Linha, null,
                    TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(20),
                    delegate(TimeSpan dec, TimeSpan sem)
                    {
                        if (progresso != null)
                            progresso(parse2.UltimoPercentual, parse2.FormatarDetalhe(dec, sem));
                    });
                motivo = r2.Expirou ? "tempo limite sem avanço na Microsoft Store" : parse2.UltimaMensagem;
                jaEstava = SemAtualizacao(r2);
                usouPadrao = true;
                if (r2.Codigo != 0 && !jaEstava)
                    log(string.Format("{0}: a Microsoft Store retornou 0x{1:X8}{2}", alvo.Nome, r2.Codigo,
                        motivo == null ? "" : " — " + motivo));
                return;
            }

            log(string.Format("{0}: a Microsoft Store retornou 0x{1:X8}{2}", alvo.Nome, r.Codigo,
                motivo == null ? "" : " — " + motivo));
        }

        // O comando vai para um .ps1 temporario em vez da linha de comando:
        // os instaladores oficiais por script ("irm ... | iex") sao cheios de
        // aspas e chaves, que nao sobrevivem inteiros a um -Command.
        void PorPowerShell(AppCatalogo alvo, MetodoInstalacao m, Action<string> log, out string motivo)
        {
            log(alvo.Nome + ": rodando o script oficial de instalação no PowerShell...");
            var r = RodarPowerShell(m.Alvo, log);
            if (r.Expirou)
            {
                motivo = "script oficial sem avanço (tempo limite)";
                log(alvo.Nome + ": " + motivo + ".");
                return;
            }
            motivo = r.Codigo == 0 ? null : "o script terminou com código " + r.Codigo;
            if (r.Codigo != 0)
                log(string.Format("{0}: o script terminou com código {1}.", alvo.Nome, r.Codigo));
        }

        static ResultadoExec RodarPowerShell(string comando, Action<string> log)
        {
            string arquivo = Path.Combine(Path.GetTempPath(),
                "slt-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".ps1");
            try
            {
                File.WriteAllText(arquivo,
                    "$ProgressPreference = 'SilentlyContinue'\r\n" +
                    "[Net.ServicePointManager]::SecurityProtocol = " +
                    "[Net.SecurityProtocolType]::Tls12 -bor [Net.ServicePointManager]::SecurityProtocol\r\n" +
                    comando + "\r\n",
                    new UTF8Encoding(true));
                string ps = Path.Combine(Environment.SystemDirectory,
                    @"WindowsPowerShell\v1.0\powershell.exe");
                return Executor.RodarComVigilia(ps,
                    "-NoProfile -ExecutionPolicy Bypass -File \"" + arquivo + "\"",
                    Encoding.UTF8,
                    log == null ? null : (Action<string>)delegate(string l)
                    {
                        string t = l.Trim();
                        if (t.Length > 0) log("    " + t);
                    },
                    null, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(20), null);
            }
            finally
            {
                try { File.Delete(arquivo); } catch { }
            }
        }

        // Ultimo recurso: baixa o instalador do site do proprio fabricante,
        // sempre de um endereco que aponta para a versao mais recente.
        void PorInstaladorOficial(AppCatalogo alvo, MetodoInstalacao m, string pastaDestino, Action<string> log,
            Action<int, string> progresso, out string motivo)
        {
            motivo = null;
            string arquivo = null;
            try
            {
                log(alvo.Nome + ": baixando o instalador oficial do fabricante...");
                Tls12();
                arquivo = Path.Combine(Path.GetTempPath(),
                    "slt-" + alvo.Chave + Extensao(m.Alvo));

                if (!BaixarComPersistencia(alvo.Nome, "site oficial", m.Alvo, arquivo, false, log, progresso, out motivo))
                {
                    log(alvo.Nome + ": " + motivo);
                    return;
                }
                long tamanho = File.Exists(arquivo) ? new FileInfo(arquivo).Length : 0;
                if (tamanho < 100000)
                {
                    motivo = string.Format("o instalador baixado tem só {0} bytes — descartado", tamanho);
                    log(alvo.Nome + ": " + motivo);
                    return;
                }
                log(string.Format("{0}: baixado ({1}).", alvo.Nome, EstimadorProgresso.FormatarBytes(tamanho)));
                if (progresso != null)
                    progresso(90, alvo.Nome + ": instalando em silêncio...");

                ResultadoExec r;
                string extOficial = Extensao(m.Alvo);
                string argsFinais = ArgumentosInstaladorComDisco(extOficial, m.Args, pastaDestino);
                if (extOficial.Equals(".msi", StringComparison.OrdinalIgnoreCase))
                {
                    log(alvo.Nome + ": instalando pelo MSI oficial, em silêncio...");
                    r = Executor.RodarComVigilia("msiexec.exe", "/i \"" + arquivo + "\" /qn /norestart" +
                        (string.IsNullOrEmpty(argsFinais) ? "" : " " + argsFinais),
                        null, null, null, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(15),
                        delegate(TimeSpan dec, TimeSpan sem)
                        {
                            if (progresso != null)
                                progresso(95, string.Format("{0}: instalando MSI em silêncio ({1})...",
                                    alvo.Nome, EstimadorProgresso.FormatarRelogio(dec)));
                        });
                }
                else
                {
                    log(alvo.Nome + ": executando o instalador oficial em silêncio...");
                    r = m.NomeInstalado == null
                        ? Executor.RodarComVigilia(arquivo, argsFinais, null, null, null,
                            TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(15),
                            delegate(TimeSpan dec, TimeSpan sem)
                            {
                                if (progresso != null)
                                    progresso(95, string.Format("{0}: instalando em silêncio ({1})...",
                                        alvo.Nome, EstimadorProgresso.FormatarRelogio(dec)));
                            })
                        : RodarAteRegistrar(arquivo, argsFinais, m.NomeInstalado, log);
                }
                // 3010 = instalou, pede reinicializacao depois
                if (r.Expirou)
                {
                    motivo = "o instalador oficial atingiu o tempo limite";
                    log(alvo.Nome + ": " + motivo + ".");
                }
                else if (r.Codigo == 0 || r.Codigo == 3010)
                    log(alvo.Nome + ": instalador oficial concluído.");
                else
                {
                    motivo = "o instalador oficial retornou " + r.Codigo;
                    log(alvo.Nome + ": " + motivo + ".");
                }
            }
            catch (Exception ex)
            {
                motivo = "falha no instalador oficial (" + ex.Message + ")";
                log(alvo.Nome + ": " + motivo);
            }
            finally
            {
                try { if (arquivo != null && File.Exists(arquivo)) File.Delete(arquivo); }
                catch { }
            }
        }

        // ------------------------------------------------------------------
        // Release oficial no GitHub (projetos de codigo aberto fora do winget)
        // ------------------------------------------------------------------

        public class AssetRelease
        {
            public string Tag;
            public string Nome;
            public string Url;
            public long Tamanho;
            public string Sha256;   // null quando o GitHub nao publicou o digest
        }

        // Escolhe, na resposta de /releases/latest, o asset cujo nome casa com
        // o padrao. "latest" ja exclui rascunhos e pre-releases.
        public static AssetRelease EscolherAsset(string json, string padrao)
        {
            var dados = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            if (dados == null) return null;
            object pre;
            if (dados.TryGetValue("prerelease", out pre) && pre is bool && (bool)pre) return null;
            object tag;
            dados.TryGetValue("tag_name", out tag);
            object lista;
            if (!dados.TryGetValue("assets", out lista) || !(lista is System.Collections.ArrayList)) return null;
            var re = new Regex(padrao, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (object o in (System.Collections.ArrayList)lista)
            {
                var a = o as Dictionary<string, object>;
                if (a == null) continue;
                string nome = a.ContainsKey("name") ? a["name"] as string : null;
                if (nome == null || !re.IsMatch(nome)) continue;
                var r = new AssetRelease();
                r.Tag = tag as string;
                r.Nome = nome;
                r.Url = a.ContainsKey("browser_download_url") ? a["browser_download_url"] as string : null;
                r.Tamanho = a.ContainsKey("size") ? Convert.ToInt64(a["size"], CultureInfo.InvariantCulture) : 0;
                string digest = a.ContainsKey("digest") ? a["digest"] as string : null;
                if (digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    r.Sha256 = digest.Substring(7).ToLowerInvariant();
                // So aceita download servido pelo proprio GitHub.
                if (r.Url == null || !r.Url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
                    return null;
                return r;
            }
            return null;
        }

        void PorReleaseGitHub(AppCatalogo alvo, MetodoInstalacao m, string pastaDestino, Action<string> log,
            Action<int, string> progresso, out string motivo)
        {
            motivo = null;
            string arquivo = null;
            try
            {
                log(alvo.Nome + ": consultando a última release estável em github.com/" + m.Alvo + "...");
                Tls12();
                string json;
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "AutoInstall-SLT";
                    wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                    wc.Encoding = Encoding.UTF8;
                    json = wc.DownloadString("https://api.github.com/repos/" + m.Alvo + "/releases/latest");
                }
                AssetRelease asset = EscolherAsset(json, m.Padrao);
                if (asset == null)
                {
                    motivo = "a última release estável não tem o instalador Windows esperado";
                    log(alvo.Nome + ": " + motivo);
                    return;
                }
                if (asset.Sha256 == null)
                {
                    motivo = "o GitHub não publicou o SHA-256 de " + asset.Nome + " — instalação recusada";
                    log(alvo.Nome + ": " + motivo);
                    return;
                }
                log(string.Format("{0}: {1} ({2}), {3:N1} MB.", alvo.Nome, asset.Nome, asset.Tag,
                    asset.Tamanho / 1048576.0));

                string ext = Path.GetExtension(asset.Nome).ToLowerInvariant();
                arquivo = Path.Combine(Path.GetTempPath(), "slt-" + alvo.Chave + ext);
                if (!BaixarComPersistencia(alvo.Nome, "GitHub", asset.Url, arquivo, true, log, progresso, out motivo))
                {
                    log(alvo.Nome + ": " + motivo);
                    return;
                }
                string hash = Sha256Arquivo(arquivo);
                if (!string.Equals(hash, asset.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    motivo = "SHA-256 do download não confere com o publicado no GitHub — descartado";
                    log(alvo.Nome + ": " + motivo);
                    return;
                }
                log(alvo.Nome + ": SHA-256 conferido com o publicado no GitHub.");
                if (progresso != null) progresso(90, alvo.Nome + ": instalando em silêncio...");

                ResultadoExec r;
                string argsGh = ArgumentosInstaladorComDisco(ext, m.Args, pastaDestino);
                if (ext == ".msi")
                    r = Executor.RodarComVigilia("msiexec.exe", "/i \"" + arquivo + "\" /qn /norestart" +
                        (string.IsNullOrEmpty(argsGh) ? "" : " " + argsGh),
                        null, null, null, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(15),
                        delegate(TimeSpan dec, TimeSpan sem)
                        {
                            if (progresso != null)
                                progresso(95, string.Format("{0}: instalando MSI ({1})...",
                                    alvo.Nome, EstimadorProgresso.FormatarRelogio(dec)));
                        });
                else
                    r = Executor.RodarComVigilia(arquivo, argsGh, null, null, null,
                        TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(15),
                        delegate(TimeSpan dec, TimeSpan sem)
                        {
                            if (progresso != null)
                                progresso(95, string.Format("{0}: instalando em silêncio ({1})...",
                                    alvo.Nome, EstimadorProgresso.FormatarRelogio(dec)));
                        });
                if (r.Expirou)
                {
                    motivo = "o instalador da release atingiu o tempo limite";
                    log(alvo.Nome + ": " + motivo + ".");
                }
                else if (r.Codigo == 0 || r.Codigo == 3010)
                    log(alvo.Nome + ": instalador da release concluído.");
                else
                {
                    motivo = "o instalador da release retornou " + r.Codigo;
                    log(alvo.Nome + ": " + motivo + ".");
                }
            }
            catch (Exception ex)
            {
                motivo = "falha na release do GitHub (" + ex.Message + ")";
                log(alvo.Nome + ": " + motivo);
            }
            finally
            {
                try { if (arquivo != null && File.Exists(arquivo)) File.Delete(arquivo); }
                catch { }
            }
        }

        // Baixa com velocidade em tempo real, ETA e watchdog de inatividade
        // (90s sem receber bytes -> cancela e tenta novamente, ate 3 tentativas).
        static bool BaixarComPersistencia(string nome, string origem, string url, string arquivo,
            bool headerGitHub, Action<string> log, Action<int, string> progresso, out string motivo)
        {
            motivo = null;
            for (int tentativa = 1; tentativa <= 3; tentativa++)
            {
                Exception falha = null;
                bool travou = false;
                var est = new EstimadorProgresso();
                var sw = Stopwatch.StartNew();
                long ultimoBytes = 0;
                long totalBytes = 0;
                int ultimoPct = 0;
                DateTime ultimoAvanco = DateTime.UtcNow;
                object travaDados = new object();

                using (var wc = new WebClient())
                using (var pronto = new ManualResetEvent(false))
                {
                    if (headerGitHub) wc.Headers[HttpRequestHeader.UserAgent] = "AutoInstall-SLT";
                    wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e)
                    {
                        lock (travaDados)
                        {
                            if (e.BytesReceived > ultimoBytes)
                            {
                                ultimoBytes = e.BytesReceived;
                                ultimoAvanco = DateTime.UtcNow;
                            }
                            if (e.TotalBytesToReceive > 0) totalBytes = e.TotalBytesToReceive;
                            ultimoPct = e.ProgressPercentage;
                            est.RegistrarBytes(ultimoBytes, totalBytes, sw.Elapsed);
                        }
                    };
                    wc.DownloadFileCompleted += delegate(object s, AsyncCompletedEventArgs e)
                    {
                        falha = e.Error;
                        pronto.Set();
                    };
                    wc.DownloadFileAsync(new Uri(url), arquivo);

                    while (!pronto.WaitOne(700))
                    {
                        TimeSpan semAvanco;
                        long bb, bt;
                        int pct;
                        double vel;
                        TimeSpan? eta;
                        lock (travaDados)
                        {
                            semAvanco = DateTime.UtcNow - ultimoAvanco;
                            bb = ultimoBytes;
                            bt = totalBytes;
                            pct = ultimoPct;
                            est.RegistrarBytes(bb, bt, sw.Elapsed);
                            vel = est.VelocidadeBytesPorSeg;
                            eta = est.TempoRestante(sw.Elapsed);
                        }

                        if (progresso != null)
                        {
                            string velTxt = EstimadorProgresso.FormatarVelocidade(vel);
                            string bytesTxt = bt > 0
                                ? EstimadorProgresso.FormatarBytes(bb) + " / " + EstimadorProgresso.FormatarBytes(bt)
                                : EstimadorProgresso.FormatarBytes(bb);
                            string det = string.Format("{0}: baixando ({1}) — {2}% · {3}{4} · {5}",
                                nome, origem, pct, bytesTxt,
                                velTxt.Length > 0 ? " · " + velTxt : "",
                                EstimadorProgresso.FormatarEta(eta, semAvanco));
                            // Reserva 0..85% para download e 85..100% para instalacao
                            progresso(Math.Min(85, pct * 85 / 100), det);
                        }

                        if (semAvanco.TotalSeconds >= 90.0)
                        {
                            travou = true;
                            try { wc.CancelAsync(); } catch { }
                            pronto.WaitOne(5000);
                            break;
                        }
                    }
                }

                if (!travou && falha == null) return true;

                motivo = travou
                    ? "download parou de avançar por 90s"
                    : "falha no download (" + falha.Message + ")";
                if (tentativa < 3)
                {
                    if (log != null)
                        log(string.Format("{0}: {1}; tentando novamente ({2}/3) em 5 segundos...",
                            nome, motivo, tentativa + 1));
                    Thread.Sleep(5000);
                }
            }
            return false;
        }

        public static string Sha256Arquivo(string arquivo)
        {
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(arquivo))
            {
                byte[] h = sha.ComputeHash(f);
                var sb = new StringBuilder(h.Length * 2);
                foreach (byte b in h) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        // Procura o programa nas chaves de desinstalacao (64 e 32 bits, maquina
        // e usuario atual) pelo DisplayName exato. Devolve a versao, "?" ou null.
        public static string VersaoNoRegistro(string nome)
        {
            if (string.IsNullOrEmpty(nome)) return null;
            var raizes = new RegistryHive[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser };
            var vistas = new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 };
            foreach (RegistryHive raiz in raizes)
                foreach (RegistryView vista in vistas)
                {
                    try
                    {
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(raiz, vista))
                        using (RegistryKey un = baseKey.OpenSubKey(
                            @"Software\Microsoft\Windows\CurrentVersion\Uninstall"))
                        {
                            if (un == null) continue;
                            foreach (string sub in un.GetSubKeyNames())
                                using (RegistryKey k = un.OpenSubKey(sub))
                                {
                                    if (k == null) continue;
                                    string dn = k.GetValue("DisplayName") as string;
                                    if (dn == null || !string.Equals(dn.Trim(), nome, StringComparison.OrdinalIgnoreCase))
                                        continue;
                                    string v = k.GetValue("DisplayVersion") as string;
                                    return string.IsNullOrEmpty(v) ? "?" : v;
                                }
                        }
                    }
                    catch { }
                }
            return null;
        }

        void PorOfficeDeploymentTool(Action<string> log, Action<int, string> progresso, out string motivo)
        {
            var office = new InstaladorOffice();
            AppInstalado r = office.Instalar(log, progresso == null
                ? delegate(int p, string d) { }
                : progresso);
            motivo = r.Versao == null ? r.Status : null;
        }

        // Alguns enderecos "latest" nao trazem a extensao no caminho; nesses
        // casos o instalador e .exe.
        static string Extensao(string url)
        {
            try
            {
                string ext = Path.GetExtension(new Uri(url).AbsolutePath);
                if (!string.IsNullOrEmpty(ext) &&
                    (ext.Equals(".msi", StringComparison.OrdinalIgnoreCase) ||
                     ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)))
                    return ext;
            }
            catch { }
            return ".exe";
        }

        static bool FalhaDeHash(ResultadoExec r, string motivo)
        {
            if (r.Codigo == COD_HASH) return true;
            string s = ((r.Saida ?? "") + (r.Erro ?? "") + (motivo ?? "")).ToLowerInvariant();
            return s.Contains("hash");
        }

        // O winget recusa --ignore-security-hash enquanto um administrador nao
        // habilitar o recurso; sem isto a segunda tentativa morre com erro de
        // argumento (e despeja a ajuda inteira no log). O app roda elevado.
        bool LiberarHash(Action<string> log)
        {
            if (hashLiberado) return true;
            var r = Executor.Rodar(winget, "settings --enable InstallerHashOverride");
            hashLiberado = (r.Codigo == 0);
            if (hashLiberado)
                log("winget: liberada a permissão para ignorar hash desatualizado de manifesto.");
            else
                log(string.Format("winget: não consegui liberar essa permissão (0x{0:X8}) — " +
                    "seguindo para a via seguinte.", r.Codigo));
            return hashLiberado;
        }

        static bool SemAtualizacao(ResultadoExec r)
        {
            if (r.Codigo == COD_SEM_ATUALIZACAO) return true;
            string s = ((r.Saida ?? "") + "\n" + (r.Erro ?? "")).ToLowerInvariant();
            return s.Contains("already installed") || s.Contains("já está instalado");
        }

        // ------------------------------------------------------------------
        // Conferencia: a maquina e que diz se o programa esta instalado
        // ------------------------------------------------------------------

        // Devolve a versao encontrada, "?" quando esta instalado mas sem versao
        // legivel, ou null quando nao esta instalado.
        public string Conferir(AppCatalogo alvo)
        {
            foreach (MetodoInstalacao m in alvo.Metodos)
            {
                if (m.Via == Via.ODT)
                {
                    string v = InstaladorOffice.VersaoInstalada();
                    if (v != null) return v;
                    continue;
                }
                // O "winget list" enxerga tanto os pacotes do winget quanto os
                // da Microsoft Store, pelo mesmo id usado na instalacao.
                if (m.Via == Via.Winget || m.Via == Via.MSStore)
                {
                    string v = ObterVersao(m.Alvo);
                    if (v != null) return v;
                }
                if (m.Via == Via.Steam && JogosSteam.Instalado(JogosSteam.PastaCliente(), m.Alvo))
                    return "?";
                if (m.NomeInstalado != null)
                {
                    string v = VersaoNoRegistro(m.NomeInstalado);
                    if (v != null) return v;
                }
            }
            // Vias sem id de pacote (script e instalador oficial) so podem ser
            // conferidas pelo id do winget, se o app tiver um.
            return null;
        }

        // Le a versao na saida de "winget list --id X -e". Quando o nome do
        // pacote e comprido, o winget quebra a linha e a versao cai na linha
        // de baixo — por isso a continuacao.
        public string ObterVersao(string id)
        {
            if (winget == null || string.IsNullOrEmpty(id)) return null;
            var r = Executor.RodarComVigilia(winget,
                "list --id " + id + " -e --accept-source-agreements --disable-interactivity",
                Encoding.UTF8, null, null, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(3), null);
            if (r.Saida == null) return null;

            string[] linhas = r.Saida.Replace("\r", "\n").Split('\n');
            for (int i = 0; i < linhas.Length; i++)
            {
                if (linhas[i].IndexOf(id, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string[] tok = linhas[i].Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                for (int t = 0; t < tok.Length; t++)
                    if (string.Equals(tok[t], id, StringComparison.OrdinalIgnoreCase))
                    {
                        if (t + 1 < tok.Length) return tok[t + 1];
                        // Linha quebrada: a versao abre a proxima linha util.
                        for (int j = i + 1; j < linhas.Length; j++)
                        {
                            string[] seg = linhas[j].Split(
                                new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            if (seg.Length > 0) return seg[0];
                        }
                        return "?";
                    }
            }
            return null;
        }

        // ------------------------------------------------------------------
        // Atualizacao geral dos programas de desktop
        // ------------------------------------------------------------------

        public void AtualizarTudo(Estado estado, Action<string> log, Action<int> progresso,
            ControleExecucao controle)
        {
            AtualizarTudo(estado, log, progresso == null
                ? null
                : (Action<ProgressoPacote>)delegate(ProgressoPacote p) { progresso(p.PercentualGeral); },
                controle);
        }

        public void AtualizarTudo(Estado estado, Action<string> log, Action<ProgressoPacote> progressoDetalhado,
            ControleExecucao controle)
        {
            if (winget == null) return;

            var tratados = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var nomes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool usouLote = false;
            bool informouPins = false;
            ListaPendentes lista = null;
            ping.AtualizarSeNecessario();

            // Rodada 1 atualiza o que estava pendente; a 2 pega o que apareceu
            // depois (dependencias, App Installer); a ultima leitura e a final.
            for (int rodada = 1; rodada <= 3; rodada++)
            {
                if (controle != null && !controle.Prosseguir()) return;
                log(rodada == 1 ? "Levantando as atualizações pendentes (winget)..."
                    : "Conferindo se restou alguma atualização...");
                lista = ListarPendentes(controle, progressoDetalhado);
                if (lista.Fixados > 0 && !informouPins)
                {
                    informouPins = true;
                    string msg = string.Format("{0} pacote(s) com pin (fixados) foram mantidos " +
                        "como estão — o pin é uma escolha de quem usa a máquina.", lista.Fixados);
                    log(msg);
                    estado.Upgrades.Add(msg);
                }
                if (rodada == 3) break;

                if (!lista.Confiavel)
                {
                    if (usouLote) continue;
                    usouLote = true;
                    log(string.Format("Não consegui ler a lista com segurança ({0}); usando o " +
                        "modo em lote do winget uma vez.", AtualizacaoWinget.Hex(lista.Codigo)));
                    AtualizarEmLote(estado, log, progressoDetalhado, controle);
                    continue;
                }

                var fila = new List<PacotePendente>();
                foreach (var p in AtualizacaoWinget.Ordenar(lista.Pacotes))
                {
                    if (tratados.ContainsKey(p.Chave)) continue;
                    // O lote ja tentou os de versao desconhecida.
                    if (usouLote && p.Desconhecida && !p.Explicito) continue;
                    fila.Add(p);
                }
                if (fila.Count == 0) break;
                log(string.Format("{0} pacote(s) para atualizar.", fila.Count));

                var estFila = new EstimadorFila(fila.Count);
                for (int i = 0; i < fila.Count; i++)
                {
                    if (controle != null && !controle.Prosseguir()) return;
                    var p = fila[i];
                    int indice = i;
                    int total = fila.Count;
                    var swPacote = Stopwatch.StartNew();

                    int cod = AtualizarUm(p, indice + 1, total, estFila, log, progressoDetalhado, controle);
                    swPacote.Stop();
                    estFila.RegistrarConcluido(swPacote.Elapsed);

                    tratados[p.Chave] = cod;
                    nomes[p.Chave] = p.Nome;
                    string situacao = cod == COD_TEMPO_ESGOTADO
                        ? "tempo limite sem avanço (pulado após nova tentativa)"
                        : AtualizacaoWinget.Situacao(cod);
                    string linha = string.Format("{0} ({1}): {2}{3}", p.Nome, p.Id,
                        situacao,
                        cod == 0 ? string.Format(" — {0} → {1}", p.Versao, p.Disponivel)
                                 : " [" + AtualizacaoWinget.Hex(cod) + "]");
                    log(linha);
                    estado.Upgrades.Add(linha);
                    estado.Salvar();
                }
                if (progressoDetalhado != null)
                {
                    progressoDetalhado(new ProgressoPacote
                    {
                        PercentualGeral = 100,
                        IndiceItem = fila.Count,
                        TotalItens = fila.Count,
                        NomeItem = "Programas (winget)",
                        FaseItem = "Concluído",
                        PercentualItem = 100,
                        PingMs = ping.UltimoMs
                    });
                }
            }

            ResumirFinal(estado, log, lista, tratados);
        }

        void ResumirFinal(Estado estado, Action<string> log, ListaPendentes final,
            Dictionary<string, int> tratados)
        {
            if (final == null) return;
            int pendentes = 0, desconhecidas = 0, fabricante = 0;
            foreach (var p in final.Pacotes)
            {
                int cod;
                bool tentou = tratados.TryGetValue(p.Chave, out cod);
                if (tentou && cod == AtualizacaoWinget.COD_SEM_SUPORTE_A_UPGRADE) fabricante++;
                else if (p.Desconhecida) desconhecidas++;
                else
                {
                    pendentes++;
                    estado.Upgrades.Add(string.Format("Ainda pendente: {0} ({1}) {2} → {3}.",
                        p.Nome, p.Id, p.Versao, p.Disponivel));
                }
            }

            string resumo;
            if (!final.Confiavel)
                resumo = "Verificação final: não consegui ler a lista do winget com segurança — " +
                    "confira no log se algo ficou para trás.";
            else if (pendentes == 0 && desconhecidas == 0 && fabricante == 0)
                resumo = "Verificação final: nenhum aplicativo pendente.";
            else
            {
                var partes = new List<string>();
                if (pendentes > 0) partes.Add(pendentes + " ainda pendente(s)");
                if (fabricante > 0) partes.Add(fabricante + " atualizado(s) pelo próprio aplicativo");
                if (desconhecidas > 0)
                    partes.Add(desconhecidas + " com versão desconhecida (o winget não consegue confirmar)");
                resumo = "Verificação final: " + string.Join("; ", partes.ToArray()) + ".";
            }
            log(resumo);
            estado.Upgrades.Add(resumo);
            estado.Salvar();
        }

        ListaPendentes ListarPendentes(ControleExecucao controle, Action<ProgressoPacote> progressoDetalhado)
        {
            var r = Executor.RodarComVigilia(winget,
                "list --upgrade-available --include-unknown --accept-source-agreements --disable-interactivity",
                Encoding.UTF8, null, controle,
                TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(8),
                delegate(TimeSpan dec, TimeSpan sem)
                {
                    ping.AtualizarSeNecessario();
                    if (progressoDetalhado != null)
                        progressoDetalhado(new ProgressoPacote
                        {
                            PercentualGeral = 0,
                            IndiceItem = 0,
                            TotalItens = 0,
                            NomeItem = "Catálogo winget",
                            FaseItem = "Consultando atualizações disponíveis",
                            PercentualItem = 0,
                            PingMs = ping.UltimoMs,
                            DecorridoItem = dec,
                            TempoSemMudanca = sem
                        });
                });
            return AtualizacaoWinget.Interpretar(r.Saida, r.Codigo);
        }

        // Uma tentativa por pacote, mais uma repeticao quando o motivo costuma
        // passar sozinho (rede, programa aberto, hash de manifesto velho, travamento
        // sem avanco, ou versao instalada que o winget so aceita com --include-unknown).
        int AtualizarUm(PacotePendente p, int indice1, int total, EstimadorFila estFila,
            Action<string> log, Action<ProgressoPacote> progressoDetalhado, ControleExecucao controle)
        {
            log(string.Format("Atualizando ({0}/{1}) {2} ({3}, origem {4}): {5} → {6}...",
                indice1, total, p.Nome, p.Id, p.Fonte, p.Versao, p.Disponivel));
            bool desconhecida = p.Desconhecida;
            var r = UpgradeId(p, indice1, total, estFila, desconhecida, "", log, progressoDetalhado, controle);
            if (r.Codigo == 0) return 0;

            if (r.Expirou)
            {
                log("    Pacote sem avanço no winget; tentando novamente (2/2) em 10 segundos...");
                if (!Esperar(10, controle)) return COD_TEMPO_ESGOTADO;
                r = UpgradeId(p, indice1, total, estFila, desconhecida, "", log, progressoDetalhado, controle);
                return r.Expirou ? COD_TEMPO_ESGOTADO : r.Codigo;
            }
            if (AtualizacaoWinget.EhRede(r.Codigo))
            {
                log("    Falha de rede ou do serviço; nova tentativa em 15 segundos.");
                if (!Esperar(15, controle)) return r.Codigo;
                r = UpgradeId(p, indice1, total, estFila, desconhecida, "", log, progressoDetalhado, controle);
            }
            else if (AtualizacaoWinget.EhEmUso(r.Codigo))
            {
                log("    O programa ou outra instalação está em uso; nova tentativa em 30 segundos. " +
                    "Se " + p.Nome + " estiver aberto, feche-o agora.");
                if (!Esperar(30, controle)) return r.Codigo;
                r = UpgradeId(p, indice1, total, estFila, desconhecida, "", log, progressoDetalhado, controle);
            }
            else if (r.Codigo == AtualizacaoWinget.COD_HASH && LiberarHash(log))
            {
                log("    Hash do manifesto desatualizado — repetindo sem essa conferência...");
                r = UpgradeId(p, indice1, total, estFila, desconhecida, " --ignore-security-hash", log, progressoDetalhado, controle);
            }
            else if (!desconhecida && r.Codigo == AtualizacaoWinget.COD_VERSAO_NAO_MAIS_NOVA)
            {
                r = UpgradeId(p, indice1, total, estFila, true, "", log, progressoDetalhado, controle);
            }
            return r.Expirou ? COD_TEMPO_ESGOTADO : r.Codigo;
        }

        ResultadoExec UpgradeId(PacotePendente p, int indice1, int total, EstimadorFila estFila,
            bool incluirDesconhecida, string extras,
            Action<string> log, Action<ProgressoPacote> progressoDetalhado, ControleExecucao controle)
        {
            var parse = new ParseWinget(log, null, p.Nome);
            Action<TimeSpan, TimeSpan> emitir = delegate(TimeSpan dec, TimeSpan sem)
            {
                ping.AtualizarSeNecessario();
                if (progressoDetalhado == null) return;
                int pctItem = parse.UltimoPercentual;
                int geral = total > 0 ? Math.Min(100, ((indice1 - 1) * 100 + pctItem) / total) : pctItem;
                TimeSpan? etaItem = parse.TempoRestante(dec);
                TimeSpan? etaGeral = estFila != null ? estFila.TempoRestanteGeral(etaItem, dec) : etaItem;
                progressoDetalhado(new ProgressoPacote
                {
                    PercentualGeral = geral,
                    IndiceItem = indice1,
                    TotalItens = total,
                    NomeItem = p.Nome,
                    Subtitulo = string.Format("{0} → {1}", p.Versao, p.Disponivel),
                    FaseItem = parse.FaseAtual,
                    PercentualItem = pctItem,
                    BytesBaixados = parse.BytesBaixados,
                    BytesTotal = parse.BytesTotal,
                    VelocidadeBytesPorSeg = parse.VelocidadeBytesPorSeg,
                    PingMs = ping.UltimoMs,
                    DecorridoItem = dec,
                    TempoSemMudanca = sem,
                    TempoRestanteItem = etaItem,
                    TempoRestanteGeral = etaGeral
                });
            };
            emitir(TimeSpan.Zero, TimeSpan.Zero);

            return Executor.RodarComVigilia(winget,
                "upgrade --id " + p.Id + " --exact --source " + p.Fonte + " --silent" +
                (incluirDesconhecida ? " --include-unknown" : "") + extras + ARGS_COMUNS,
                Encoding.UTF8, parse.Linha, controle,
                TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(20), emitir);
        }

        // Espera curta que ainda respeita Parar (Pausar so vale entre pacotes).
        static bool Esperar(int segundos, ControleExecucao controle)
        {
            for (int i = 0; i < segundos * 4; i++)
            {
                if (controle != null && controle.Parando) return false;
                Thread.Sleep(250);
            }
            return true;
        }

        void AtualizarEmLote(Estado estado, Action<string> log, Action<ProgressoPacote> progressoDetalhado,
            ControleExecucao controle)
        {
            log("winget upgrade --all...");
            var parse = new ParseWinget(log, null, "Atualização em lote");
            var r = Executor.RodarComVigilia(winget,
                "upgrade --all --include-unknown --silent" + ARGS_COMUNS,
                Encoding.UTF8, parse.Linha, controle,
                TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(35),
                delegate(TimeSpan dec, TimeSpan sem)
                {
                    ping.AtualizarSeNecessario();
                    if (progressoDetalhado != null)
                        progressoDetalhado(new ProgressoPacote
                        {
                            PercentualGeral = parse.UltimoPercentual,
                            IndiceItem = 1,
                            TotalItens = 1,
                            NomeItem = "Pacotes em lote (winget)",
                            FaseItem = parse.FaseAtual,
                            PercentualItem = parse.UltimoPercentual,
                            BytesBaixados = parse.BytesBaixados,
                            BytesTotal = parse.BytesTotal,
                            VelocidadeBytesPorSeg = parse.VelocidadeBytesPorSeg,
                            PingMs = ping.UltimoMs,
                            DecorridoItem = dec,
                            TempoSemMudanca = sem,
                            TempoRestanteItem = parse.TempoRestante(dec)
                        });
                });
            estado.Upgrades.Add(string.Format("Lista ilegível: modo em lote (upgrade --all) " +
                "executado uma vez [{0}].", AtualizacaoWinget.Hex(r.Codigo)));
            estado.Salvar();
        }

        // Interpreta a saida do winget: extrai fase, percentuais e bytes
        // ("X MB / Y MB"), calcula velocidade e ETA, e repassa linhas uteis.
        class ParseWinget
        {
            static readonly Regex RxPct = new Regex(@"(\d{1,3})(?:[.,]\d+)?\s*%");
            static readonly Regex RxBytes = new Regex(
                @"([\d.,]+)\s*(KB|MB|GB)\s*/\s*([\d.,]+)\s*(KB|MB|GB)", RegexOptions.IgnoreCase);

            readonly Action<string> log;
            readonly Action<int, string> progresso;
            readonly string nome;
            readonly EstimadorProgresso estimador = new EstimadorProgresso();
            readonly Stopwatch relogio = Stopwatch.StartNew();
            readonly object trava = new object();

            int ultimoPct;
            string faseAtual = "Preparando";
            string ultimaLinha;

            public string UltimaMensagem;

            public int UltimoPercentual { get { lock (trava) { return ultimoPct; } } }
            public string FaseAtual { get { lock (trava) { return faseAtual; } } }
            public long BytesBaixados { get { lock (trava) { return estimador.BytesBaixados; } } }
            public long BytesTotal { get { lock (trava) { return estimador.BytesTotal; } } }
            public double VelocidadeBytesPorSeg { get { lock (trava) { return estimador.VelocidadeBytesPorSeg; } } }

            public TimeSpan? TempoRestante(TimeSpan agora)
            {
                lock (trava) { return estimador.TempoRestante(agora); }
            }

            public ParseWinget(Action<string> log, Action<int, string> progresso, string nome)
            {
                this.log = log;
                this.progresso = progresso;
                this.nome = nome;
            }

            public void Linha(string bruta)
            {
                if (bruta == null) return;
                string l = bruta.Trim();
                if (l.Length == 0) return;

                string lower = l.ToLowerInvariant();
                bool mudou = false;
                int pctAtual = 0;

                lock (trava)
                {
                    TimeSpan agora = relogio.Elapsed;
                    if (lower.Contains("downloading") || lower.Contains("baixando"))
                        faseAtual = "Baixando";
                    else if (lower.Contains("verifying") || lower.Contains("hash") || lower.Contains("verificando"))
                        faseAtual = "Verificando integridade";
                    else if (lower.Contains("starting package install") || lower.Contains("iniciando a instalação") ||
                             lower.Contains("installing") || lower.Contains("instalando"))
                    {
                        faseAtual = "Instalando";
                        if (ultimoPct < 85) ultimoPct = 85;
                    }
                    else if (lower.Contains("successfully installed") || lower.Contains("instalado com êxito"))
                    {
                        faseAtual = "Concluído";
                        ultimoPct = 100;
                    }

                    int pct = -1;
                    Match mb = RxBytes.Match(l);
                    if (mb.Success)
                    {
                        long feito = (long)ParseTamanho(mb.Groups[1].Value, mb.Groups[2].Value);
                        long total = (long)ParseTamanho(mb.Groups[3].Value, mb.Groups[4].Value);
                        if (total > 0)
                        {
                            faseAtual = "Baixando";
                            estimador.RegistrarBytes(feito, total, agora);
                            // Download ocupa 0..85% do item; instalacao fecha 85..100%
                            pct = Math.Min(85, (int)(feito * 85L / total));
                        }
                    }
                    else
                    {
                        MatchCollection ms = RxPct.Matches(l);
                        if (ms.Count > 0)
                        {
                            int v;
                            if (int.TryParse(ms[ms.Count - 1].Groups[1].Value, out v))
                            {
                                pct = v;
                                estimador.RegistrarPercentual(v, agora);
                            }
                        }
                    }

                    if (pct >= 0 && pct <= 100 && pct != ultimoPct)
                    {
                        ultimoPct = pct;
                        mudou = true;
                    }
                    pctAtual = ultimoPct;
                }

                if (mudou && progresso != null)
                    progresso(pctAtual, FormatarDetalhe(relogio.Elapsed, TimeSpan.Zero));

                if (SoBarraDeProgresso(l)) return;
                if (l == ultimaLinha) return;
                ultimaLinha = l;
                if (l.Length >= 15) UltimaMensagem = Encurtar(l);
                if (log != null) log("    " + l);
            }

            public string FormatarDetalhe(TimeSpan decorrido, TimeSpan semAtividade)
            {
                lock (trava)
                {
                    var partes = new List<string>();
                    string prefixo = string.IsNullOrEmpty(nome) ? faseAtual : (nome + ": " + faseAtual);
                    partes.Add(string.Format("{0} ({1}%)", prefixo, ultimoPct));
                    if (estimador.BytesTotal > 0 && faseAtual == "Baixando")
                    {
                        string vel = EstimadorProgresso.FormatarVelocidade(estimador.VelocidadeBytesPorSeg);
                        partes.Add(string.Format("{0} / {1}{2}",
                            EstimadorProgresso.FormatarBytes(estimador.BytesBaixados),
                            EstimadorProgresso.FormatarBytes(estimador.BytesTotal),
                            vel.Length > 0 ? " · " + vel : ""));
                    }
                    TimeSpan? eta = estimador.TempoRestante(decorrido);
                    partes.Add(EstimadorProgresso.FormatarEta(eta, semAtividade));
                    partes.Add(EstimadorProgresso.FormatarRelogio(decorrido));
                    return string.Join(" · ", partes.ToArray());
                }
            }

            static string Encurtar(string l)
            {
                return l.Length <= 140 ? l : l.Substring(0, 139) + "…";
            }

            static bool SoBarraDeProgresso(string l)
            {
                foreach (char c in l)
                    if ("█▓▒░ -\\|/.,%0123456789KMGBibs".IndexOf(c) < 0) return false;
                return true;
            }

            static double ParseTamanho(string num, string unidade)
            {
                double v;
                double.TryParse(num.Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out v);
                string u = unidade.ToUpperInvariant();
                if (u == "KB") return v * 1024;
                if (u == "MB") return v * 1024 * 1024;
                if (u == "GB") return v * 1024 * 1024 * 1024;
                return v;
            }
        }
    }
}
