using System;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace AutoInstall
{
    // Tela de progresso: fase, contagens, etapa atual, barra com percentual
    // claro, detalhe do item atual e log corrido.
    public class TelaProgresso : Panel
    {
        readonly Label lblFase;
        readonly Label lblContagens;
        readonly Label lblEtapa;
        readonly Label lblDetalhe;
        readonly BarraProgresso barra;
        readonly BarraProgresso barraItem;
        readonly TextBox caixaLog;
        readonly Button btnPausar;
        readonly Button btnParar;
        readonly Label lblAviso;
        ControleExecucao controle;

        public TelaProgresso()
        {
            DoubleBuffered = true;
            BackColor = Tema.Fundo;

            btnPausar = BotaoControle("Pausar", 596);
            btnPausar.Click += delegate { AlternarPausa(); };
            Controls.Add(btnPausar);

            btnParar = BotaoControle("Parar", 736);
            btnParar.Click += delegate { PedirParada(); };
            Controls.Add(btnParar);

            lblAviso = new Label();
            lblAviso.Font = new Font("Segoe UI", 8.5f);
            lblAviso.ForeColor = Tema.TextoSuave;
            lblAviso.TextAlign = ContentAlignment.MiddleLeft;
            lblAviso.Text = "A pausa e a parada valem ao fim do item atual: uma instalação\n" +
                            "em andamento nunca é cortada no meio.";
            Controls.Add(lblAviso);

            lblFase = new Label();
            lblFase.Font = new Font("Segoe UI Semibold", 17f);
            lblFase.ForeColor = Tema.Laranja;
            lblFase.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(lblFase);

            lblContagens = new Label();
            lblContagens.Font = new Font("Segoe UI", 11f);
            lblContagens.ForeColor = Tema.TextoSuave;
            lblContagens.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(lblContagens);

            lblEtapa = new Label();
            lblEtapa.Font = new Font("Segoe UI", 10.5f);
            lblEtapa.ForeColor = Tema.Texto;
            Controls.Add(lblEtapa);

            barra = new BarraProgresso();
            Controls.Add(barra);

            barraItem = new BarraProgresso();
            barraItem.Height = 20;
            barraItem.CorFrente = Color.FromArgb(204, 108, 22);
            barraItem.Visible = false;
            Controls.Add(barraItem);

            lblDetalhe = new Label();
            lblDetalhe.Font = new Font("Segoe UI", 9.5f);
            lblDetalhe.ForeColor = Tema.TextoSuave;
            Controls.Add(lblDetalhe);

            caixaLog = new TextBox();
            caixaLog.Multiline = true;
            caixaLog.ReadOnly = true;
            caixaLog.ScrollBars = ScrollBars.Vertical;
            caixaLog.BorderStyle = BorderStyle.FixedSingle;
            caixaLog.BackColor = Tema.FundoEscuro;
            caixaLog.ForeColor = Color.FromArgb(185, 190, 196);
            caixaLog.Font = new Font("Consolas", 9f);
            Controls.Add(caixaLog);

            Size = new Size(920, 602);
            ReorganizarLayout();
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            if (caixaLog != null) ReorganizarLayout();
        }

        void ReorganizarLayout()
        {
            int w = Math.Max(560, ClientSize.Width);
            int h = Math.Max(360, ClientSize.Height);
            int m = Math.Max(28, Math.Min(60, w / 16));
            int larguraUtil = w - m * 2;

            lblFase.SetBounds(m, 14, larguraUtil, 36);
            lblContagens.SetBounds(m, 52, larguraUtil, 24);
            lblEtapa.SetBounds(m, 84, larguraUtil, 24);
            barra.SetBounds(m, 112, larguraUtil, 26);

            int topoLog;
            if (barraItem != null && barraItem.Visible)
            {
                barraItem.SetBounds(m, 144, larguraUtil, 20);
                lblDetalhe.SetBounds(m, 170, larguraUtil, 24);
                topoLog = 202;
            }
            else
            {
                lblDetalhe.SetBounds(m, 144, larguraUtil, 24);
                topoLog = 176;
            }

            int yBase = h - 48;
            btnParar.SetBounds(w - m - 124, yBase, 124, 34);
            btnPausar.SetBounds(btnParar.Left - 14 - 124, yBase, 124, 34);
            lblAviso.SetBounds(m, yBase - 2, Math.Max(180, btnPausar.Left - m - 14), 38);

            caixaLog.SetBounds(m, topoLog, larguraUtil, Math.Max(100, yBase - topoLog - 14));
        }

        static Button BotaoControle(string texto, int x)
        {
            var b = new Button();
            b.Text = texto;
            b.Font = new Font("Segoe UI Semibold", 10f);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Tema.Borda;
            b.BackColor = Color.FromArgb(28, 31, 38);
            b.ForeColor = Tema.Texto;
            b.SetBounds(x, 552, 124, 32);
            b.Cursor = Cursors.Hand;
            return b;
        }

        public void Ligar(ControleExecucao c)
        {
            controle = c;
            controle.AoMudar += delegate { NoUi(AtualizarBotoes); };
        }

        void AlternarPausa()
        {
            if (controle == null) return;
            if (controle.Pausado) { controle.Continuar(); Log("Processo retomado."); }
            else { controle.Pausar(); Log("Pausa solicitada — vou parar ao fim do item atual."); }
            AtualizarBotoes();
        }

        void PedirParada()
        {
            if (controle == null || controle.Parando) return;
            var r = MessageBox.Show(
                "Parar o processo agora?\n\n" +
                "O item que estiver instalando será concluído com segurança e o " +
                "programa vai para a tela final, restaurando o plano de energia.\n\n" +
                "Você pode refazer tudo depois pelo botão da tela final.",
                "AutoInstall — parar", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;
            controle.Parar();
            Log("Parada solicitada — encerrando assim que o item atual terminar.");
            AtualizarBotoes();
        }

        void AtualizarBotoes()
        {
            if (controle == null) return;
            if (controle.Parando)
            {
                btnPausar.Enabled = false;
                btnParar.Enabled = false;
                btnParar.Text = "Parando...";
                lblAviso.ForeColor = Tema.LaranjaClaro;
                lblAviso.Text = "PARANDO — encerro assim que o item atual terminar\ncom segurança.";
                return;
            }
            btnPausar.Text = controle.Pausado ? "Continuar" : "Pausar";
            btnPausar.BackColor = controle.Pausado ? Tema.Laranja : Color.FromArgb(28, 31, 38);
            btnPausar.ForeColor = controle.Pausado ? Color.FromArgb(24, 16, 6) : Tema.Texto;
            lblAviso.ForeColor = controle.Pausado ? Tema.LaranjaClaro : Tema.TextoSuave;
            lblAviso.Text = controle.Pausado
                ? "PAUSADO no fim do item atual. Clique em Continuar para\nretomar de onde parou."
                : "A pausa e a parada valem ao fim do item atual: uma instalação\nem andamento nunca é cortada no meio.";
        }

        void NoUi(Action acao)
        {
            if (IsHandleCreated && InvokeRequired) BeginInvoke(acao);
            else acao();
        }

        public void Fase(string texto)
        {
            NoUi(delegate { lblFase.Text = texto; });
        }

        public void Contagens(string texto)
        {
            NoUi(delegate { lblContagens.Text = texto; });
        }

        public void Suspender(string fase, string aviso)
        {
            NoUi(delegate
            {
                lblFase.Text = fase;
                lblContagens.Text = "As próximas etapas estão suspensas; nenhuma reinicialização foi solicitada.";
                lblAviso.Text = aviso;
                lblAviso.ForeColor = Tema.LaranjaClaro;
                btnPausar.Enabled = false;
                btnParar.Enabled = false;
            });
        }

        public void Etapa(string texto)
        {
            Estado.LogArquivo("[etapa] " + texto);
            NoUi(delegate { lblEtapa.Text = texto; });
        }

        public void Progresso(int pct, string detalhe)
        {
            NoUi(delegate
            {
                barra.Valor = pct;
                if (detalhe != null) lblDetalhe.Text = detalhe;
            });
        }

        public void ProgressoItem(int pctItem, string textoItem)
        {
            NoUi(delegate
            {
                bool mudouVis = !barraItem.Visible;
                barraItem.Visible = true;
                barraItem.Valor = pctItem;
                barraItem.TextoCentro = textoItem;
                if (mudouVis) ReorganizarLayout();
            });
        }

        public void LimparItem()
        {
            NoUi(delegate
            {
                bool mudouVis = barraItem.Visible;
                barraItem.Visible = false;
                barraItem.Valor = 0;
                barraItem.TextoCentro = null;
                if (mudouVis) ReorganizarLayout();
            });
        }

        public void Limpar()
        {
            NoUi(delegate
            {
                caixaLog.Clear();
                barra.Valor = 0;
                barra.TextoCentro = null;
                barraItem.Visible = false;
                barraItem.Valor = 0;
                barraItem.TextoCentro = null;
                lblDetalhe.Text = "";
                lblContagens.Text = "";
                ReorganizarLayout();
                AtualizarBotoes();
            });
        }

        public void Log(string linha)
        {
            Estado.LogArquivo(linha);
            NoUi(delegate
            {
                if (caixaLog.TextLength > 400000) caixaLog.Clear();
                caixaLog.AppendText(linha + Environment.NewLine);
            });
        }
    }

    // Pede a reinicializacao (com contagem regressiva) e avisa que o programa
    // reabre sozinho e continua de onde parou.
    public class TelaReiniciar : Panel
    {
        public event Action AoReiniciar;

        readonly Label lblTitulo;
        readonly Label lblMsg;
        readonly Button btnReiniciar;
        readonly Label lblContagem;
        readonly Timer timer;
        int restantes = 60;
        bool disparado;

        public TelaReiniciar()
        {
            DoubleBuffered = true;
            BackColor = Tema.Fundo;

            lblTitulo = new Label();
            lblTitulo.Text = "Atualizações instaladas!";
            lblTitulo.Font = new Font("Segoe UI Semibold", 17f);
            lblTitulo.ForeColor = Tema.Laranja;
            lblTitulo.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(lblTitulo);

            lblMsg = new Label();
            lblMsg.Text = "O computador precisa reiniciar para concluir esta rodada.\n" +
                          "Depois de reiniciar, o programa abre sozinho e procura mais atualizações,\n" +
                          "repetindo até o Windows ficar 100% em dia. Deixe o computador ligado.";
            lblMsg.Font = new Font("Segoe UI", 11f);
            lblMsg.ForeColor = Tema.Texto;
            lblMsg.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(lblMsg);

            btnReiniciar = new Button();
            btnReiniciar.Text = "Reiniciar agora";
            btnReiniciar.Font = new Font("Segoe UI Semibold", 13f);
            btnReiniciar.FlatStyle = FlatStyle.Flat;
            btnReiniciar.FlatAppearance.BorderSize = 0;
            btnReiniciar.BackColor = Tema.Laranja;
            btnReiniciar.ForeColor = Color.FromArgb(24, 16, 6);
            btnReiniciar.Cursor = Cursors.Hand;
            btnReiniciar.Click += delegate { Disparar(); };
            Controls.Add(btnReiniciar);

            lblContagem = new Label();
            lblContagem.Font = new Font("Segoe UI", 10f);
            lblContagem.ForeColor = Tema.TextoSuave;
            lblContagem.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(lblContagem);

            Size = new Size(920, 602);
            ReorganizarLayout();

            timer = new Timer();
            timer.Interval = 1000;
            timer.Tick += delegate
            {
                restantes--;
                if (restantes <= 0) { Disparar(); return; }
                AtualizarContagem();
            };
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            if (btnReiniciar != null) ReorganizarLayout();
        }

        void ReorganizarLayout()
        {
            int w = Math.Max(560, ClientSize.Width);
            int h = Math.Max(360, ClientSize.Height);
            int m = Math.Max(28, Math.Min(60, w / 16));
            int blocoH = 264;
            int y = Math.Max(30, (h - blocoH) / 2);

            lblTitulo.SetBounds(m, y, w - m * 2, 42);
            lblMsg.SetBounds(m, y + 56, w - m * 2, 82);
            btnReiniciar.SetBounds((w - 260) / 2, y + 166, 260, 52);
            lblContagem.SetBounds(m, y + 236, w - m * 2, 26);
        }

        public void Iniciar()
        {
            restantes = 60;
            disparado = false;
            AtualizarContagem();
            timer.Start();
        }

        void AtualizarContagem()
        {
            lblContagem.Text = string.Format("Reiniciando automaticamente em {0} segundo{1}...",
                restantes, restantes == 1 ? "" : "s");
        }

        void Disparar()
        {
            if (disparado) return;
            disparado = true;
            timer.Stop();
            var h = AoReiniciar;
            if (h != null) h();
        }
    }

    // Tela final: Guaxinim de novo, o agradecimento, o relatorio completo do
    // que foi feito e o convite para o site e o Instagram.
    public class TelaFinal : Panel
    {
        public event Action AoFechar;
        public event Action AoRefazer;

        readonly FadeImagem imagem;
        readonly TextBox caixaRelatorio;
        readonly Label lblTitulo;
        readonly Label lblSub;
        readonly Label lblConvite;
        readonly LinkLabel linkSite;
        readonly LinkLabel linkInsta;
        readonly Button btnFechar;
        readonly LinkLabel btnRefazer;

        public TelaFinal(Image guaxinim)
        {
            DoubleBuffered = true;
            BackColor = Tema.Fundo;

            imagem = new FadeImagem();
            imagem.Imagem = guaxinim;
            Controls.Add(imagem);

            lblTitulo = new Label();
            lblTitulo.Text = "Obrigado por usar o AutoInstall Smells Like Tech!";
            lblTitulo.Font = new Font("Segoe UI Semibold", 16f);
            lblTitulo.ForeColor = Tema.Laranja;
            lblTitulo.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(lblTitulo);

            lblSub = new Label();
            lblSub.Font = new Font("Segoe UI", 10f);
            lblSub.ForeColor = Tema.TextoSuave;
            lblSub.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(lblSub);

            caixaRelatorio = new TextBox();
            caixaRelatorio.Multiline = true;
            caixaRelatorio.ReadOnly = true;
            caixaRelatorio.ScrollBars = ScrollBars.Both;
            caixaRelatorio.WordWrap = false;
            caixaRelatorio.BorderStyle = BorderStyle.FixedSingle;
            caixaRelatorio.BackColor = Tema.FundoEscuro;
            caixaRelatorio.ForeColor = Color.FromArgb(200, 204, 210);
            caixaRelatorio.Font = new Font("Consolas", 9f);
            Controls.Add(caixaRelatorio);

            lblConvite = new Label();
            lblConvite.Text = "Precisa de ajuda com o seu computador? Fale com a gente:";
            lblConvite.Font = new Font("Segoe UI", 10.5f);
            lblConvite.ForeColor = Tema.Texto;
            lblConvite.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(lblConvite);

            linkSite = new LinkLabel();
            linkSite.Text = Tema.SITE_TEXTO;
            linkSite.Font = new Font("Segoe UI Semibold", 10.5f);
            linkSite.LinkColor = Tema.Laranja;
            linkSite.ActiveLinkColor = Tema.LaranjaClaro;
            linkSite.VisitedLinkColor = Tema.Laranja;
            linkSite.TextAlign = ContentAlignment.MiddleCenter;
            linkSite.LinkClicked += delegate { Tema.AbrirSite(); };
            Controls.Add(linkSite);

            linkInsta = new LinkLabel();
            linkInsta.Text = Tema.INSTA_TEXTO;
            linkInsta.Font = new Font("Segoe UI Semibold", 10.5f);
            linkInsta.LinkColor = Tema.Laranja;
            linkInsta.ActiveLinkColor = Tema.LaranjaClaro;
            linkInsta.VisitedLinkColor = Tema.Laranja;
            linkInsta.TextAlign = ContentAlignment.MiddleCenter;
            linkInsta.LinkClicked += delegate { Tema.AbrirInstagram(); };
            Controls.Add(linkInsta);

            btnFechar = new Button();
            btnFechar.Text = "Fechar";
            btnFechar.Font = new Font("Segoe UI Semibold", 11f);
            btnFechar.FlatStyle = FlatStyle.Flat;
            btnFechar.FlatAppearance.BorderSize = 0;
            btnFechar.BackColor = Tema.Laranja;
            btnFechar.ForeColor = Color.FromArgb(24, 16, 6);
            btnFechar.Cursor = Cursors.Hand;
            btnFechar.Click += delegate
            {
                var h = AoFechar;
                if (h != null) h();
            };
            Controls.Add(btnFechar);

            // Discreto de proposito: serve para o tecnico voltar a tela de
            // escolha e rodar outra combinacao na mesma maquina, sem competir
            // com o botao Fechar.
            btnRefazer = new LinkLabel();
            btnRefazer.Text = "Escolher etapas e rodar de novo";
            btnRefazer.Font = new Font("Segoe UI", 8.75f);
            btnRefazer.LinkColor = Tema.TextoSuave;
            btnRefazer.ActiveLinkColor = Tema.LaranjaClaro;
            btnRefazer.VisitedLinkColor = Tema.TextoSuave;
            btnRefazer.TextAlign = ContentAlignment.MiddleLeft;
            btnRefazer.LinkClicked += delegate { ConfirmarRefazer(); };
            Controls.Add(btnRefazer);

            Size = new Size(920, 602);
            ReorganizarLayout();
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            if (caixaRelatorio != null) ReorganizarLayout();
        }

        void ReorganizarLayout()
        {
            int w = Math.Max(560, ClientSize.Width);
            int h = Math.Max(360, ClientSize.Height);
            int m = Math.Max(28, Math.Min(60, w / 16));
            int larguraUtil = w - m * 2;

            int alturaImg = Math.Min(166, Math.Max(82, h / 4));
            imagem.SetBounds(0, 6, w, alturaImg);
            lblTitulo.SetBounds(m, imagem.Bottom + 2, larguraUtil, 34);
            lblSub.SetBounds(m, lblTitulo.Bottom, larguraUtil, 22);

            int yFechar = h - 46;
            btnFechar.SetBounds((w - 160) / 2, yFechar, 160, 38);
            btnRefazer.SetBounds(m, yFechar + 10, Math.Max(180, btnFechar.Left - m - 12), 20);

            int yLinks = yFechar - 28;
            int larguraLink = Math.Min(300, Math.Max(180, larguraUtil / 2 - 8));
            linkSite.SetBounds(w / 2 - larguraLink - 6, yLinks, larguraLink, 24);
            linkInsta.SetBounds(w / 2 + 6, yLinks, larguraLink, 24);
            lblConvite.SetBounds(m, yLinks - 24, larguraUtil, 22);

            int topoCaixa = lblSub.Bottom + 8;
            caixaRelatorio.SetBounds(m, topoCaixa, larguraUtil, Math.Max(80, lblConvite.Top - topoCaixa - 8));
        }

        void ConfirmarRefazer()
        {
            var r = MessageBox.Show(
                "Voltar para a tela de escolha?\n\n" +
                "O relatório atual é descartado e você escolhe de novo o que fazer " +
                "nesta máquina — útil para reconferir uma etapa ou instalar mais programas.",
                "AutoInstall — rodar de novo", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;
            var h = AoRefazer;
            if (h != null) h();
        }

        public void Preencher(Estado e)
        {
            if (e.Interrompido)
            {
                lblTitulo.Text = "Processo interrompido";
                lblSub.Text = "Abaixo está tudo o que deu tempo de concluir nesta máquina.";
            }
            else
            {
                lblTitulo.Text = "Obrigado por usar o AutoInstall Smells Like Tech!";
                lblSub.Text = "Tudo pronto. Abaixo, o relatório completo do que foi feito nesta máquina.";
            }
            caixaRelatorio.Text = MontarRelatorio(e);
            caixaRelatorio.Select(0, 0);

            // Fade in rapido do Guaxinim na tela final
            var cronometro = Stopwatch.StartNew();
            var fade = new Timer();
            fade.Interval = 30;
            fade.Tick += delegate
            {
                float a = cronometro.ElapsedMilliseconds / 1500f;
                if (a >= 1f) { a = 1f; fade.Stop(); }
                imagem.Alfa = a;
            };
            fade.Start();
        }

        // So entram no relatorio as etapas que foram escolhidas: um relatorio
        // com secoes vazias so faz o tecnico procurar erro onde nao houve.
        static string MontarRelatorio(Estado e)
        {
            var sb = new StringBuilder();
            sb.AppendLine("RELATÓRIO DO AUTOINSTALL — SMELLS LIKE TECH INFORMÁTICA");
            if (!string.IsNullOrEmpty(e.InicioEm))
                sb.AppendLine(string.Format("Início: {0}   ·   Reinicializações: {1}", e.InicioEm, e.Reinicios));
            if (e.Interrompido)
                sb.AppendLine("ATENÇÃO: o processo foi PARADO pelo técnico antes do fim — " +
                              "o que está abaixo é só o que deu tempo de concluir.");
            sb.AppendLine();

            if (e.FazerWindowsUpdate)
            {
                sb.AppendLine("== ATUALIZAÇÕES DO WINDOWS ==");
                int total = 0;
                foreach (string aviso in e.AvisosWindowsUpdate)
                    sb.AppendLine("  ATENÇÃO: " + aviso);
                if (e.Rodadas.Count == 0)
                    sb.AppendLine("  (nenhuma rodada de instalação registrada)");
                foreach (var r in e.Rodadas)
                {
                    sb.AppendLine(string.Format("  Verificação {0} — {1} atualização(ões):",
                        r.Numero, r.Atualizacoes.Count));
                    foreach (string a in r.Atualizacoes)
                    {
                        sb.AppendLine("    • " + a);
                        total++;
                    }
                }
                sb.AppendLine(string.Format("  Total: {0} atualização(ões) em {1} verificação(ões).",
                    total, e.Rodadas.Count));
                sb.AppendLine();
            }

            if (e.Preparo.Count > 0)
            {
                sb.AppendLine("== PREPARO DOS INSTALADORES ==");
                foreach (string x in e.Preparo)
                    sb.AppendLine("  • " + x);
                sb.AppendLine();
            }

            if (e.FazerInstalacao && e.Escolhidos.Count > 0)
            {
                sb.AppendLine("== PROGRAMAS ==");
                if (e.Apps.Count == 0)
                    sb.AppendLine("  (nenhum programa registrado)");
                foreach (var app in e.Apps)
                {
                    string versao = string.IsNullOrEmpty(app.Versao) ? "" : " — versão " + app.Versao;
                    string disco = (!string.IsNullOrEmpty(app.Disco) &&
                        !string.Equals(app.Disco, "C", StringComparison.OrdinalIgnoreCase))
                        ? " [disco " + app.Disco + ":]"
                        : "";
                    string idade = ClassificacaoIndicativa.Texto(Catalogo.Achar(app.Id));
                    if (idade.Length > 0) idade = " (" + idade + ")";
                    sb.AppendLine(string.Format("  • {0}{1}{2}{3} — {4}", app.Nome, idade, versao, disco, app.Status));
                }
                if (e.Apps.Exists(delegate(AppInstalado a) { return ClienteJogos.FaltaConfirmar(a.Status); }))
                {
                    sb.AppendLine("  Para terminar os jogos com atalho: abra a pasta \"" + ClienteJogos.PASTA + "\" na área de trabalho,");
                    sb.AppendLine("  entre na conta de cada cliente e confirme o download.");
                }
                int faltando = e.Escolhidos.Count - e.Apps.Count;
                if (faltando > 0)
                    sb.AppendLine(string.Format(
                        "  ({0} programa(s) escolhido(s) não chegaram a ser processados)", faltando));
                sb.AppendLine();
            }

            if (e.FazerAtualizacaoGeral)
            {
                sb.AppendLine("== ATUALIZAÇÃO GERAL (winget + Microsoft Store) ==");
                if (e.Upgrades.Count == 0)
                    sb.AppendLine("  (nada registrado)");
                foreach (string u in e.Upgrades)
                    sb.AppendLine("  • " + u);
                sb.AppendLine();
            }

            sb.AppendLine("== ENERGIA E TELA ==");
            sb.AppendLine("  • Durante o processo: desempenho máximo, tela/discos sempre ligados,");
            sb.AppendLine("    sem suspender e sem hibernar.");
            if (e.ModoOusado)
            {
                sb.AppendLine("  • Ao final (modo \"Sou ousado\"): o plano de desempenho máximo FICA na");
                sb.AppendLine("    máquina — discos, suspensão e hibernação nunca desligam.");
                sb.AppendLine(e.ProtetorConfigurado
                    ? string.Format("  • Apenas o monitor desliga automaticamente após {0} minutos de",
                          Energia.MINUTOS_MONITOR_OUSADO)
                    : "  • ATENÇÃO: não consegui configurar o desligamento automático do monitor.");
                sb.AppendLine(e.ProtetorConfigurado
                    ? "    inatividade, preservando a vida útil da tela e economizando energia."
                    : "    Ajuste o tempo de desligamento do monitor em Opções de Energia.");
                sb.AppendLine("  • Para voltar ao normal: Configurações > Sistema > Energia.");
            }
            else
            {
                sb.AppendLine("  • Ao final: plano Equilibrado (recomendado) restaurado e o plano");
                sb.AppendLine("    temporário removido.");
            }
            sb.AppendLine();
            sb.AppendLine("Obrigado por usar o AutoInstall Smells Like Tech!");
            sb.AppendLine("www.smellsliketech.com.br  ·  instagram.com/smellsliketechinfo");
            return sb.ToString();
        }
    }
}
