using System;
using System.Diagnostics;
using System.Text;

namespace AutoInstall
{
    public class ResultadoExec
    {
        public int Codigo;
        public string Saida;
        public string Erro;
        public bool Expirou;
        public bool Cancelado;
        public bool Ok { get { return Codigo == 0 && !Expirou && !Cancelado; } }
    }

    // Executa programas direto (powercfg, winget, schtasks...), sem passar por
    // cmd.exe e sem abrir janela, capturando toda a saida. Suporta vigilia de
    // inatividade e limite total para que nenhum processo travado prenda a fila.
    public static class Executor
    {
        public static ResultadoExec Rodar(string exe, string args)
        {
            return Rodar(exe, args, null, null);
        }

        public static ResultadoExec Rodar(string exe, string args, Encoding enc, Action<string> aoReceberLinha)
        {
            return Rodar(exe, args, enc, aoReceberLinha, null);
        }

        // "controle" so deve ser passado para processos que podem ser
        // encerrados a qualquer momento sem estragar nada (consultas, vigias).
        // Instaladores rodam sem ele: sao sempre concluidos.
        public static ResultadoExec Rodar(string exe, string args, Encoding enc,
            Action<string> aoReceberLinha, ControleExecucao controle)
        {
            return RodarComVigilia(exe, args, enc, aoReceberLinha, controle,
                TimeSpan.Zero, TimeSpan.Zero, null);
        }

        public static ResultadoExec RodarComVigilia(string exe, string args, Encoding enc,
            Action<string> aoReceberLinha, ControleExecucao controle,
            TimeSpan limiteInatividade, TimeSpan limiteTotal,
            Action<TimeSpan, TimeSpan> aoTick)
        {
            var r = new ResultadoExec();
            var sbSaida = new StringBuilder();
            var sbErro = new StringBuilder();
            object travaTempo = new object();
            var relogio = Stopwatch.StartNew();
            TimeSpan ultimaAtividade = TimeSpan.Zero;

            try
            {
                var psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                if (enc != null)
                {
                    psi.StandardOutputEncoding = enc;
                    psi.StandardErrorEncoding = enc;
                }
                using (var p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data == null) return;
                        lock (travaTempo) { ultimaAtividade = relogio.Elapsed; }
                        lock (sbSaida) { sbSaida.AppendLine(e.Data); }
                        if (aoReceberLinha != null)
                        {
                            try { aoReceberLinha(e.Data); }
                            catch { }
                        }
                    };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data == null) return;
                        lock (travaTempo) { ultimaAtividade = relogio.Elapsed; }
                        lock (sbErro) { sbErro.AppendLine(e.Data); }
                    };
                    p.Start();
                    if (controle != null) controle.Registrar(p);
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();

                    bool temVigilia = limiteInatividade > TimeSpan.Zero || limiteTotal > TimeSpan.Zero || aoTick != null;
                    if (!temVigilia)
                    {
                        p.WaitForExit();
                    }
                    else
                    {
                        while (!p.WaitForExit(1000))
                        {
                            TimeSpan agora = relogio.Elapsed;
                            TimeSpan ult;
                            lock (travaTempo) { ult = ultimaAtividade; }
                            TimeSpan semAtividade = agora - ult;
                            if (semAtividade < TimeSpan.Zero) semAtividade = TimeSpan.Zero;

                            if (aoTick != null)
                            {
                                try { aoTick(agora, semAtividade); }
                                catch { }
                            }

                            if (controle != null && controle.Parando)
                            {
                                r.Cancelado = true;
                                EncerrarArvore(p);
                                break;
                            }

                            bool inativo = limiteInatividade > TimeSpan.Zero && semAtividade >= limiteInatividade;
                            bool estourou = limiteTotal > TimeSpan.Zero && agora >= limiteTotal;
                            if (inativo || estourou)
                            {
                                r.Expirou = true;
                                r.Codigo = -2;
                                EncerrarArvore(p);
                                break;
                            }
                        }
                    }

                    if (controle != null) controle.Remover(p);
                    if (!r.Expirou && !r.Cancelado)
                    {
                        // Garante que as ultimas linhas assincronas de stdout sejam drenadas.
                        try { p.WaitForExit(2000); } catch { }
                        r.Codigo = p.ExitCode;
                    }
                    else if (r.Cancelado)
                    {
                        r.Codigo = -3;
                    }
                }
            }
            catch (Exception ex)
            {
                r.Codigo = -1;
                lock (sbErro) { sbErro.AppendLine(ex.Message); }
            }
            lock (sbSaida) { r.Saida = sbSaida.ToString(); }
            lock (sbErro) { r.Erro = sbErro.ToString(); }
            return r;
        }

        static void EncerrarArvore(Process p)
        {
            int pid = -1;
            try { pid = p.Id; } catch { }
            if (pid > 0)
            {
                try
                {
                    var tk = new ProcessStartInfo("taskkill.exe", "/PID " + pid + " /T /F");
                    tk.UseShellExecute = false;
                    tk.CreateNoWindow = true;
                    using (var kp = Process.Start(tk))
                        if (kp != null) kp.WaitForExit(4000);
                }
                catch { }
            }
            try { if (!p.HasExited) p.Kill(); } catch { }
            try { p.WaitForExit(2000); } catch { }
        }
    }
}
