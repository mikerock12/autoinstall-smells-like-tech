using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;

namespace AutoInstall
{
    // Mede a latencia real (ms) ate os servidores da Microsoft sem bloquear a UI
    // nem os lacos de acompanhamento. Usa handshake TCP na porta 443 (funciona
    // mesmo quando ICMP/ping e bloqueado pela CDN ou firewall) com fallback ICMP.
    public class MedidorPing
    {
        static readonly string[] SERVIDORES = new string[]
        {
            "download.windowsupdate.com",
            "fe2.update.microsoft.com",
            "www.microsoft.com"
        };

        readonly object trava = new object();
        int ultimoMs = -2; // -2 = ainda nao medido, -1 = sem resposta, >= 0 = ms
        string servidorAtual = "";
        DateTime ultimaMedicao = DateTime.MinValue;
        bool medindo;

        public int UltimoMs
        {
            get { lock (trava) { return ultimoMs; } }
        }

        public string ServidorAtual
        {
            get { lock (trava) { return servidorAtual; } }
        }

        public void AtualizarSeNecessario()
        {
            lock (trava)
            {
                if (medindo) return;
                if (ultimaMedicao != DateTime.MinValue &&
                    (DateTime.UtcNow - ultimaMedicao).TotalSeconds < 12.0) return;
                medindo = true;
            }
            ThreadPool.QueueUserWorkItem(delegate { MedirAgora(); });
        }

        public int MedirAgora()
        {
            int melhor = -1;
            string hostOk = "";
            foreach (string host in SERVIDORES)
            {
                int ms = MedirTcp(host, 443, 2500);
                if (ms >= 0)
                {
                    melhor = ms;
                    hostOk = host;
                    break;
                }
            }
            if (melhor < 0)
            {
                foreach (string host in SERVIDORES)
                {
                    int ms = MedirIcmp(host, 2000);
                    if (ms >= 0)
                    {
                        melhor = ms;
                        hostOk = host;
                        break;
                    }
                }
            }
            lock (trava)
            {
                ultimoMs = melhor;
                servidorAtual = hostOk;
                ultimaMedicao = DateTime.UtcNow;
                medindo = false;
            }
            return melhor;
        }

        static int MedirTcp(string host, int porta, int timeoutMs)
        {
            try
            {
                using (var cliente = new TcpClient())
                {
                    var sw = Stopwatch.StartNew();
                    IAsyncResult ar = cliente.BeginConnect(host, porta, null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(timeoutMs, false);
                    if (!ok) return -1;
                    cliente.EndConnect(ar);
                    sw.Stop();
                    return (int)Math.Max(1, sw.ElapsedMilliseconds);
                }
            }
            catch { return -1; }
        }

        static int MedirIcmp(string host, int timeoutMs)
        {
            try
            {
                using (var ping = new Ping())
                {
                    PingReply r = ping.Send(host, timeoutMs);
                    if (r != null && r.Status == IPStatus.Success)
                        return (int)Math.Max(1, r.RoundtripTime);
                }
            }
            catch { }
            return -1;
        }

        public string Texto()
        {
            return FormatarPing(UltimoMs);
        }

        public static string FormatarPing(int ms)
        {
            if (ms == -2) return "Ping Microsoft: medindo...";
            if (ms < 0) return "Ping Microsoft: sem resposta";
            return string.Format("Ping Microsoft: {0} ms", ms);
        }
    }

    // Calcula velocidade suavizada de download (janela movel) e estimativa
    // realista de tempo restante (ETA) para um item individual.
    public class EstimadorProgresso
    {
        struct AmostraBytes
        {
            public TimeSpan Tempo;
            public long Bytes;
        }

        readonly List<AmostraBytes> amostras = new List<AmostraBytes>();
        long bytesBaixados;
        long bytesTotal;
        double ultimoPct = -1;
        double pctInicial = -1;
        TimeSpan inicioPct = TimeSpan.Zero;
        TimeSpan ultimaMudanca = TimeSpan.Zero;
        bool temMudanca;
        double velocidadeSuave;

        public long BytesBaixados { get { return bytesBaixados; } }
        public long BytesTotal { get { return bytesTotal; } }
        public double VelocidadeBytesPorSeg { get { return velocidadeSuave; } }

        public void Reiniciar()
        {
            amostras.Clear();
            bytesBaixados = 0;
            bytesTotal = 0;
            ultimoPct = -1;
            pctInicial = -1;
            inicioPct = TimeSpan.Zero;
            ultimaMudanca = TimeSpan.Zero;
            temMudanca = false;
            velocidadeSuave = 0;
        }

        public TimeSpan TempoSemMudanca(TimeSpan agora)
        {
            if (!temMudanca) return agora;
            TimeSpan d = agora - ultimaMudanca;
            return d < TimeSpan.Zero ? TimeSpan.Zero : d;
        }

        public void RegistrarBytes(long baixados, long total, TimeSpan agora)
        {
            if (baixados < 0) baixados = 0;
            if (total < 0) total = 0;
            if (total > 0) bytesTotal = total;

            if (baixados < bytesBaixados)
            {
                // Reiniciou o download de um novo arquivo/tentativa
                amostras.Clear();
                velocidadeSuave = 0;
            }

            if (baixados != bytesBaixados || !temMudanca)
            {
                if (baixados > bytesBaixados || !temMudanca)
                {
                    ultimaMudanca = agora;
                    temMudanca = true;
                }
                bytesBaixados = baixados;
                amostras.Add(new AmostraBytes { Tempo = agora, Bytes = baixados });
            }

            // Mantem janela de 10 segundos para refletir velocidade real atual
            while (amostras.Count > 2 && (agora - amostras[0].Tempo).TotalSeconds > 10.0)
                amostras.RemoveAt(0);

            if (amostras.Count >= 2)
            {
                AmostraBytes primeiro = amostras[0];
                AmostraBytes ultimo = amostras[amostras.Count - 1];
                double dt = (ultimo.Tempo - primeiro.Tempo).TotalSeconds;
                long db = ultimo.Bytes - primeiro.Bytes;
                if (dt >= 0.4 && db > 0)
                {
                    double inst = db / dt;
                    velocidadeSuave = velocidadeSuave <= 0 ? inst : (velocidadeSuave * 0.45 + inst * 0.55);
                }
            }
            else if (baixados > 0 && agora.TotalSeconds >= 0.8 && velocidadeSuave <= 0)
            {
                velocidadeSuave = baixados / agora.TotalSeconds;
            }

            // Se ficou parado sem novos bytes por mais de 12s, reduz a velocidade para 0
            if (temMudanca && (agora - ultimaMudanca).TotalSeconds > 12.0)
                velocidadeSuave = 0;
        }

        public void RegistrarPercentual(double pct, TimeSpan agora)
        {
            if (pct < 0) pct = 0;
            if (pct > 100) pct = 100;

            if (ultimoPct < 0 || pct < ultimoPct)
            {
                ultimoPct = pct;
                pctInicial = pct;
                inicioPct = agora;
                ultimaMudanca = agora;
                temMudanca = true;
                return;
            }

            if (pct > ultimoPct)
            {
                if (pctInicial <= 0 && ultimoPct == 0)
                {
                    pctInicial = 0;
                    inicioPct = TimeSpan.Zero;
                }
                ultimoPct = pct;
                ultimaMudanca = agora;
                temMudanca = true;
            }
        }

        public TimeSpan? TempoRestante(TimeSpan agora)
        {
            // 1) Quando temos bytes reais + velocidade ativa, usa calculo direto por bytes
            if (bytesTotal > 0 && bytesBaixados > 0 && bytesBaixados < bytesTotal && velocidadeSuave >= 1024.0)
            {
                if (TempoSemMudanca(agora).TotalSeconds > 20.0) return null;
                double seg = (bytesTotal - bytesBaixados) / velocidadeSuave;
                if (seg >= 1.0 && seg <= 21600.0)
                    return TimeSpan.FromSeconds(Math.Ceiling(seg));
            }

            // 2) Fallback por percentual (instalacao ou fonte sem bytes)
            if (ultimoPct > 1.0 && ultimoPct < 100.0)
            {
                if (TempoSemMudanca(agora).TotalSeconds > 30.0) return null;
                double decorrido = (agora - inicioPct).TotalSeconds;
                double ganho = ultimoPct - Math.Max(0.0, pctInicial);
                if (decorrido >= 2.0 && ganho >= 1.0)
                {
                    double taxa = ganho / decorrido;
                    double seg = (100.0 - ultimoPct) / taxa;
                    if (seg >= 1.0 && seg <= 21600.0)
                        return TimeSpan.FromSeconds(Math.Ceiling(seg));
                }
            }

            return null;
        }

        public static string FormatarBytes(long bytes)
        {
            var pt = CultureInfo.GetCultureInfo("pt-BR");
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1048576) return string.Format(pt, "{0:0.#} KB", bytes / 1024.0);
            if (bytes < 1073741824) return string.Format(pt, "{0:0.#} MB", bytes / 1048576.0);
            return string.Format(pt, "{0:0.##} GB", bytes / 1073741824.0);
        }

        public static string FormatarVelocidade(double bytesPorSeg)
        {
            if (bytesPorSeg < 512.0) return "";
            var pt = CultureInfo.GetCultureInfo("pt-BR");
            if (bytesPorSeg < 1048576.0)
                return string.Format(pt, "{0:0.#} KB/s", bytesPorSeg / 1024.0);
            return string.Format(pt, "{0:0.#} MB/s", bytesPorSeg / 1048576.0);
        }

        public static string FormatarDuracao(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            int totalSeg = (int)Math.Round(t.TotalSeconds);
            if (totalSeg < 60) return totalSeg + "s";
            int min = totalSeg / 60;
            int seg = totalSeg % 60;
            if (min < 60) return string.Format("{0}m {1:00}s", min, seg);
            int h = min / 60;
            min = min % 60;
            return string.Format("{0}h {1:00}m", h, min);
        }

        public static string FormatarRelogio(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            return string.Format("{0:00}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds);
        }

        public static string FormatarEta(TimeSpan? eta, TimeSpan semMudanca)
        {
            if (eta.HasValue)
                return "restante ~" + FormatarDuracao(eta.Value);
            if (semMudanca.TotalSeconds >= 25.0)
                return "processando (" + FormatarDuracao(semMudanca) + " nesta etapa)";
            return "calculando tempo...";
        }
    }

    // Estima o tempo restante geral de uma fila de N itens usando a media dos
    // itens ja concluidos somada ao restante do item atual.
    public class EstimadorFila
    {
        int total;
        int concluidos;
        double somaSegundos;

        public EstimadorFila(int total)
        {
            this.total = Math.Max(0, total);
        }

        public void AtualizarTotal(int novoTotal)
        {
            if (novoTotal > total) total = novoTotal;
        }

        public void RegistrarConcluido(TimeSpan duracao)
        {
            concluidos++;
            if (duracao.TotalSeconds > 0.2)
                somaSegundos += duracao.TotalSeconds;
        }

        public TimeSpan? TempoRestanteGeral(TimeSpan? restanteItemAtual, TimeSpan decorridoItemAtual)
        {
            int faltamDepois = Math.Max(0, total - concluidos - 1);
            double seg = 0;
            bool temBase = false;

            if (restanteItemAtual.HasValue)
            {
                seg += restanteItemAtual.Value.TotalSeconds;
                temBase = true;
            }
            if (faltamDepois > 0 && concluidos > 0 && somaSegundos > 0.5)
            {
                double media = somaSegundos / concluidos;
                seg += media * faltamDepois;
                if (!restanteItemAtual.HasValue)
                    seg += Math.Max(1.0, media - decorridoItemAtual.TotalSeconds);
                temBase = true;
            }
            if (!temBase || seg < 1.0 || seg > 43200.0) return null;
            return TimeSpan.FromSeconds(Math.Ceiling(seg));
        }
    }
}
