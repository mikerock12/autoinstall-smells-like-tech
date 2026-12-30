using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AutoInstall
{
    // Janela do programa. Cabecalho padronizado + rodape fixo do inicio ao fim;
    // suporta maximizar/restaurar, ajuste pelos cantos e persistencia de posicao.
    public class MainForm : Form, IMessageFilter
    {
        // Ordem fixa das etapas. Quais delas entram na fila depende do que foi
        // marcado na primeira tela — ver Habilitada().
        static readonly string[] ORDEM = new string[]
            { "energia", "updates", "instaladores", "apps", "upgrade", "fim" };

        readonly bool retomada;
        readonly bool preview;

        Estado estado;
        ControleExecucao controle;
        // Uma instancia so para as tres fases que mexem com pacotes: ela
        // guarda onde o winget esta e o que ja foi preparado.
        InstaladorApps instalador;
        bool jaInterrompeu;
        BarraTitulo barraTitulo;
        Panel rodape;
        Panel conteudo;
        TelaSelecao telaSelecao;
        TelaProgresso telaProg;
        TelaReiniciar telaReiniciar;
        TelaFinal telaFinal;

        Rectangle ultimosLimitesNormais;
        bool estavaMaximizado;
        bool filtroRegistrado;
        bool iniciandoJanela;
        DirecaoRedimensionar redimensionando;
        Point inicioMouseResize;
        Rectangle inicioBoundsResize;

        public MainForm(bool retomada, bool preview)
        {
            this.retomada = retomada;
            this.preview = preview;

            Text = "AutoInstall · Smells Like Tech";
            FormBorderStyle = FormBorderStyle.None;
            MinimizeBox = true;
            MaximizeBox = true;
            MinimumSize = new Size(760, 520);
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            BackColor = Tema.Fundo;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Image guaxinim = Recursos.CarregarGuaxinim();

            barraTitulo = new BarraTitulo(guaxinim);
            barraTitulo.Dock = DockStyle.Top;
            barraTitulo.AoMinimizar += delegate { WindowState = FormWindowState.Minimized; };
            barraTitulo.AoAlternarMaximizar += delegate { AlternarMaximizar(); };
            barraTitulo.AoFechar += delegate { Close(); };
            barraTitulo.AoIniciarArrasto += delegate { IniciarArrasto(); };
            barraTitulo.AoArrastarDoMaximizado += RestaurarParaArrasto;

            // Rodape permanente: credito + site clicavel + indicacao de canto ajustavel
            rodape = new Panel();
            rodape.Dock = DockStyle.Bottom;
            rodape.Height = 56;
            rodape.BackColor = Tema.FundoEscuro;
            rodape.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Color.FromArgb(70, 52, 26)))
                    e.Graphics.DrawLine(pen, 0, 0, rodape.Width, 0);
                if (WindowState == FormWindowState.Normal)
                {
                    using (var grip = new Pen(Tema.Borda, 1.2f))
                    {
                        int r = rodape.Width - 4;
                        int b = rodape.Height - 4;
                        e.Graphics.DrawLine(grip, r - 10, b, r, b - 10);
                        e.Graphics.DrawLine(grip, r - 6, b, r, b - 6);
                        e.Graphics.DrawLine(grip, r - 2, b, r, b - 2);
                    }
                }
            };

            var lblCredito = new Label();
            lblCredito.Text = "Criado por Maicon Nunes, da Smells Like Tech Informática";
            lblCredito.Font = new Font("Segoe UI", 9.5f);
            lblCredito.ForeColor = Tema.Texto;
            lblCredito.TextAlign = ContentAlignment.MiddleCenter;
            rodape.Controls.Add(lblCredito);

            var linkSite = new LinkLabel();
            linkSite.Text = Tema.SITE_TEXTO;
            linkSite.Font = new Font("Segoe UI", 9.5f);
            linkSite.LinkColor = Tema.Laranja;
            linkSite.ActiveLinkColor = Tema.LaranjaClaro;
            linkSite.VisitedLinkColor = Tema.Laranja;
            linkSite.TextAlign = ContentAlignment.MiddleCenter;
            linkSite.LinkClicked += delegate { Tema.AbrirSite(); };
            rodape.Controls.Add(linkSite);

            Action ajustarRodape = delegate
            {
                int largura = rodape.ClientSize.Width;
                lblCredito.SetBounds(0, 6, largura, 22);
                linkSite.SetBounds(0, 28, largura, 22);
            };
            rodape.Resize += delegate { ajustarRodape(); };

            conteudo = new Panel();
            conteudo.Dock = DockStyle.Fill;
            conteudo.BackColor = Tema.Fundo;

            Controls.Add(conteudo);
            Controls.Add(barraTitulo);
            Controls.Add(rodape);
            conteudo.BringToFront();

            controle = new ControleExecucao();

            telaSelecao = new TelaSelecao();
            telaSelecao.AoIniciar += delegate { Comecar(); };
            telaProg = new TelaProgresso();
            telaProg.Ligar(controle);
            telaReiniciar = new TelaReiniciar();
            telaReiniciar.AoReiniciar += delegate { ReiniciarAgora(); };
            telaFinal = new TelaFinal(guaxinim);
            telaFinal.AoFechar += delegate { Close(); };
            telaFinal.AoRefazer += delegate { Refazer(); };

            iniciandoJanela = true;
            AplicarEstadoJanelaInicial();
            iniciandoJanela = false;
            ajustarRodape();

            Shown += delegate { Fluxo(); };
        }

        public BarraTitulo Cabecalho { get { return barraTitulo; } }

        public Rectangle LimitesRestaurados { get { return ultimosLimitesNormais; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style |= Win32Janela.WS_MINIMIZEBOX | Win32Janela.WS_MAXIMIZEBOX | Win32Janela.WS_SYSMENU;
                return cp;
            }
        }

        void AplicarEstadoJanelaInicial()
        {
            JanelaEstado salvo = preview ? null : JanelaConfig.Carregar();
            Rectangle limites = JanelaConfig.AjustarParaTelas(salvo, MinimumSize);
            Bounds = limites;
            ultimosLimitesNormais = limites;
            if (salvo != null && salvo.Maximizado)
            {
                estavaMaximizado = true;
                WindowState = FormWindowState.Maximized;
            }
            else
            {
                estavaMaximizado = false;
                WindowState = FormWindowState.Normal;
            }
            AtualizarMolduraEstado();
        }

        void AtualizarMolduraEstado()
        {
            bool max = WindowState == FormWindowState.Maximized;
            Padding = max ? Padding.Empty : new Padding(1);
            if (barraTitulo != null) barraTitulo.Maximizado = max;
            if (rodape != null) rodape.Invalidate();
            Invalidate();
        }

        public void AlternarMaximizar()
        {
            if (WindowState == FormWindowState.Maximized)
            {
                WindowState = FormWindowState.Normal;
                if (ultimosLimitesNormais.Width >= MinimumSize.Width &&
                    ultimosLimitesNormais.Height >= MinimumSize.Height)
                    Bounds = ultimosLimitesNormais;
            }
            else
            {
                if (WindowState == FormWindowState.Normal)
                    ultimosLimitesNormais = Bounds;
                WindowState = FormWindowState.Maximized;
            }
            AtualizarMolduraEstado();
        }

        void IniciarArrasto()
        {
            if (WindowState != FormWindowState.Normal) return;
            Win32Janela.ReleaseCapture();
            Win32Janela.SendMessage(Handle, Win32Janela.WM_NCLBUTTONDOWN,
                (IntPtr)Win32Janela.HTCAPTION, IntPtr.Zero);
            // Encaixe ao soltar no topo da tela
            Rectangle work = Screen.FromPoint(Cursor.Position).WorkingArea;
            if (WindowState == FormWindowState.Normal && Cursor.Position.Y <= work.Top + 2)
                AlternarMaximizar();
        }

        void RestaurarParaArrasto(double proporcaoX, int offsetY)
        {
            if (WindowState != FormWindowState.Maximized) return;
            Rectangle work = Screen.FromPoint(Cursor.Position).WorkingArea;
            int w = ultimosLimitesNormais.Width >= MinimumSize.Width ? ultimosLimitesNormais.Width : Math.Min(1000, work.Width);
            int h = ultimosLimitesNormais.Height >= MinimumSize.Height ? ultimosLimitesNormais.Height : Math.Min(700, work.Height);
            int novoX = Cursor.Position.X - (int)Math.Round(w * proporcaoX);
            int novoY = Math.Max(work.Top, Cursor.Position.Y - offsetY);

            WindowState = FormWindowState.Normal;
            SetBounds(novoX, novoY, w, h);
            ultimosLimitesNormais = Bounds;
            AtualizarMolduraEstado();

            Win32Janela.ReleaseCapture();
            Win32Janela.SendMessage(Handle, Win32Janela.WM_NCLBUTTONDOWN,
                (IntPtr)Win32Janela.HTCAPTION, IntPtr.Zero);
        }

        void SalvarEstadoJanela()
        {
            if (preview) return;
            if (WindowState == FormWindowState.Normal && Width >= MinimumSize.Width && Height >= MinimumSize.Height)
                ultimosLimitesNormais = Bounds;
            else if (WindowState == FormWindowState.Maximized &&
                     RestoreBounds.Width >= MinimumSize.Width && RestoreBounds.Height >= MinimumSize.Height)
                ultimosLimitesNormais = RestoreBounds;

            var st = new JanelaEstado();
            st.X = ultimosLimitesNormais.X;
            st.Y = ultimosLimitesNormais.Y;
            st.Largura = ultimosLimitesNormais.Width;
            st.Altura = ultimosLimitesNormais.Height;
            st.Maximizado = estavaMaximizado;
            JanelaConfig.Salvar(st);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!filtroRegistrado)
            {
                Application.AddMessageFilter(this);
                filtroRegistrado = true;
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (filtroRegistrado)
            {
                Application.RemoveMessageFilter(this);
                filtroRegistrado = false;
            }
            base.OnHandleDestroyed(e);
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (!iniciandoJanela && WindowState == FormWindowState.Normal &&
                Width >= MinimumSize.Width && Height >= MinimumSize.Height)
                ultimosLimitesNormais = Bounds;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (iniciandoJanela) return;
            if (WindowState == FormWindowState.Normal)
            {
                estavaMaximizado = false;
                if (Width >= MinimumSize.Width && Height >= MinimumSize.Height)
                    ultimosLimitesNormais = Bounds;
            }
            else if (WindowState == FormWindowState.Maximized)
            {
                estavaMaximizado = true;
            }
            AtualizarMolduraEstado();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            SalvarEstadoJanela();
            base.OnFormClosing(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (WindowState == FormWindowState.Normal && Width > 1 && Height > 1)
            {
                using (var caneta = new Pen(Color.FromArgb(62, 50, 34)))
                    e.Graphics.DrawRectangle(caneta, 0, 0, Width - 1, Height - 1);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Win32Janela.WM_GETMINMAXINFO)
            {
                base.WndProc(ref m);
                Win32Janela.AplicarMinMaxInfo(Handle, m.LParam, MinimumSize);
                return;
            }
            base.WndProc(ref m);
        }

        public bool PreFilterMessage(ref Message m)
        {
            if (!IsHandleCreated || !Visible) return false;

            if (redimensionando != DirecaoRedimensionar.Nenhuma)
            {
                if (m.Msg == Win32Janela.WM_MOUSEMOVE)
                {
                    Point atual = Cursor.Position;
                    var delta = new Point(atual.X - inicioMouseResize.X, atual.Y - inicioMouseResize.Y);
                    Rectangle novo = RedimensionamentoJanela.CalcularNovosLimites(
                        inicioBoundsResize, delta, redimensionando, MinimumSize);
                    if (novo != Bounds)
                    {
                        Bounds = novo;
                        ultimosLimitesNormais = novo;
                    }
                    Cursor.Current = RedimensionamentoJanela.CursorPara(redimensionando);
                    return true;
                }
                if (m.Msg == Win32Janela.WM_LBUTTONUP)
                {
                    redimensionando = DirecaoRedimensionar.Nenhuma;
                    Capture = false;
                    Cursor.Current = Cursors.Default;
                    return true;
                }
                return false;
            }

            if (WindowState != FormWindowState.Normal) return false;
            if (m.Msg != Win32Janela.WM_MOUSEMOVE && m.Msg != Win32Janela.WM_LBUTTONDOWN) return false;
            if (m.HWnd != Handle && !Win32Janela.IsChild(Handle, m.HWnd)) return false;

            Point ptCliente = PointToClient(Cursor.Position);
            DirecaoRedimensionar dir = RedimensionamentoJanela.DetectarBorda(ClientSize, ptCliente, false);
            if (dir == DirecaoRedimensionar.Nenhuma) return false;

            if (m.Msg == Win32Janela.WM_MOUSEMOVE)
            {
                Cursor.Current = RedimensionamentoJanela.CursorPara(dir);
                return false;
            }

            if (m.Msg == Win32Janela.WM_LBUTTONDOWN)
            {
                redimensionando = dir;
                inicioMouseResize = Cursor.Position;
                inicioBoundsResize = Bounds;
                Capture = true;
                Cursor.Current = RedimensionamentoJanela.CursorPara(dir);
                return true;
            }

            return false;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) redimensionando = DirecaoRedimensionar.Nenhuma;
        }

        void Mostrar(Control tela)
        {
            conteudo.Controls.Clear();
            tela.Dock = DockStyle.Fill;
            conteudo.Controls.Add(tela);
        }

        void MostrarFinal()
        {
            Mostrar(telaFinal);
            telaFinal.Preencher(estado);
        }

        // Ponto de entrada: decide entre a tela de escolha, a continuacao de um
        // processo em andamento e o relatorio de um processo ja concluido.
        async void Fluxo()
        {
            estado = Estado.Carregar();

            if (estado.Fase == "concluido")
            {
                MostrarFinal();
                return;
            }

            // Ainda nao escolheu nada: a primeira tela e a de escolha, e nada
            // acontece no computador ate o botao INICIAR.
            if (!estado.Configurado)
            {
                telaSelecao.Carregar(estado);
                Mostrar(telaSelecao);
                return;
            }

            Mostrar(telaProg);
            await Rodar();
        }

        // Clique em INICIAR na tela de escolha.
        async void Comecar()
        {
            telaSelecao.Aplicar(estado);
            estado.InicioEm = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
            estado.Fase = "energia";
            estado.Salvar();   // inofensivo em --preview (Estado.ModoPrevia)

            Estado.LogArquivo(string.Format(
                "Escolhas: Windows Update={0}, programas={1} ({2} marcados), " +
                "atualização geral={3}, modo ousado={4}",
                estado.FazerWindowsUpdate, estado.FazerInstalacao,
                estado.Escolhidos.Count, estado.FazerAtualizacaoGeral, estado.ModoOusado));

            Mostrar(telaProg);
            await Rodar();
        }

        async Task Rodar()
        {
            if (preview)
            {
                await FluxoPreview();
                return;
            }
            try
            {
                await FluxoReal();
            }
            catch (WindowsUpdateEmAndamentoException ex)
            {
                AvisarUpdate(ex.Message, telaProg.Log);
                telaProg.Suspender("Windows Update ainda em andamento",
                    "Estado salvo. Confira o Windows Update e retome após a operação terminar.");
            }
            catch (Exception ex)
            {
                telaProg.Log("ERRO INESPERADO: " + ex.Message);
                telaProg.Log("Feche e abra o programa novamente para retomar do ponto salvo.");
            }
        }

        // Refazer tudo na mesma maquina: descarta o estado salvo e volta para a
        // tela de escolha, ja com as opcoes da rodada anterior marcadas.
        void Refazer()
        {
            if (preview)
            {
                MessageBox.Show(this,
                    "Modo prévia: nada é executado de verdade. Abra o programa sem --preview " +
                    "para refazer o processo nesta máquina.",
                    "AutoInstall — prévia", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            jaInterrompeu = false;
            Estado.Apagar();
            TarefaInicio.Remover();
            controle.Reiniciar();

            var anterior = estado;
            estado = Estado.Carregar();
            estado.FazerWindowsUpdate = anterior.FazerWindowsUpdate;
            estado.FazerInstalacao = anterior.FazerInstalacao;
            estado.FazerAtualizacaoGeral = anterior.FazerAtualizacaoGeral;
            estado.Escolhidos = new List<string>(anterior.Escolhidos);
            estado.DiscosApps = new Dictionary<string, string>(anterior.DiscosApps, StringComparer.OrdinalIgnoreCase);
            estado.ModoOusado = anterior.ModoOusado;
            estado.Configurado = anterior.Configurado;

            telaProg.Limpar();
            telaSelecao.Carregar(estado);
            estado.Configurado = false;
            Mostrar(telaSelecao);
        }

        // ------------------------------------------------------------------
        // Sequencia de etapas
        // ------------------------------------------------------------------

        bool Habilitada(string fase)
        {
            if (fase == "updates") return estado.FazerWindowsUpdate;
            if (fase == "apps") return estado.FazerInstalacao && estado.Escolhidos.Count > 0;
            if (fase == "upgrade") return estado.FazerAtualizacaoGeral;
            // O preparo dos instaladores so faz sentido se alguma etapa depois
            // dele for usar winget, Loja ou script de fabricante.
            if (fase == "instaladores") return Habilitada("apps") || Habilitada("upgrade");
            return true;   // energia e fim sempre acontecem
        }

        InstaladorApps Instalador()
        {
            if (instalador == null) instalador = new InstaladorApps();
            return instalador;
        }

        // Proxima etapa marcada depois desta — as desmarcadas sao puladas.
        string Depois(string fase)
        {
            int i = Array.IndexOf(ORDEM, fase);
            for (int j = i + 1; j < ORDEM.Length; j++)
                if (Habilitada(ORDEM[j])) return ORDEM[j];
            return "fim";
        }

        // Ponto de checagem: segura enquanto pausado e encerra se o tecnico
        // mandou parar. Roda fora da thread da interface (Prosseguir bloqueia).
        async Task<bool> Ponto()
        {
            bool seguir = await Task.Run(delegate { return controle.Prosseguir(); });
            if (seguir) return true;
            await Interromper();
            return false;
        }

        async Task FluxoReal()
        {
            Action<string> log = telaProg.Log;

            if (!await Ponto()) return;

            // 1) Energia no maximo (uma unica vez, valha o que valer o resto)
            if (estado.Fase == "energia")
            {
                if (!estado.EnergiaConfigurada)
                {
                    telaProg.Fase("Preparando o computador");
                    telaProg.Etapa("Ativando plano de energia de desempenho máximo (temporário)...");
                    telaProg.Progresso(15, "");
                    await Task.Run(delegate { Energia.AtivarMaximo(estado, log); });
                    estado.EnergiaConfigurada = true;
                    telaProg.Progresso(100, "");
                }
                estado.Fase = Depois("energia");
                estado.Salvar();
            }

            while (estado.Fase != "fim" && estado.Fase != "concluido")
            {
                if (!await Ponto()) return;

                if (estado.Fase == "updates")
                {
                    // Volta false quando o computador vai reiniciar: a sequencia
                    // continua sozinha depois do logon.
                    if (!await FaseUpdates(log)) return;
                }
                else if (estado.Fase == "instaladores")
                {
                    await FasePreparar(log);
                    if (controle.Parando) return;
                    estado.Fase = Depois("instaladores");
                    estado.Salvar();
                }
                else if (estado.Fase == "apps")
                {
                    await FaseApps(log);
                    if (controle.Parando) return;
                    estado.Fase = Depois("apps");
                    estado.Salvar();
                }
                else if (estado.Fase == "upgrade")
                {
                    await FaseUpgrade(log);
                    if (controle.Parando) return;
                    estado.Fase = Depois("upgrade");
                    estado.Salvar();
                }
                else
                {
                    // Fase desconhecida (estado de uma versao anterior): segue
                    // para o fim em vez de travar.
                    estado.Fase = "fim";
                    estado.Salvar();
                }
            }

            if (!await Ponto()) return;
            await Finalizar(log);
        }

        // Retorna true para seguir para a proxima etapa; false quando o
        // computador vai reiniciar ou o processo foi interrompido.
        async Task<bool> FaseUpdates(Action<string> log)
        {
            var atualizador = new AtualizadorWindows();
            atualizador.AoLogar = log;
            atualizador.AoAguardar = telaProg.Contagens;
            int rodada = estado.Rodadas.Count + 1;
            telaProg.Fase(string.Format("Windows Update — verificação {0}", rodada));

            if (estado.Reinicios >= 8 || estado.Rodadas.Count >= 8)
            {
                AvisarUpdate("Limite de 8 rodadas/reinicializações atingido; podem restar atualizações pendentes.", log);
                estado.Fase = Depois("updates");
                estado.Salvar();
                return true;
            }

            telaProg.Contagens("Consultando o Windows Update, isso pode levar alguns minutos...");
            telaProg.Etapa("Procurando atualizações (incluindo opcionais e drivers)...");
            telaProg.Progresso(0, "");

            ResultadoBusca busca = null;
            if (!await TentarUpdate(delegate
                { return Task.Run(delegate { busca = atualizador.Buscar(controle); }); }, "Busca", log))
            {
                if (controle.Parando) return false;
                estado.Fase = Depois("updates");
                estado.Salvar();
                return true;
            }

            telaProg.Contagens(string.Format(
                "Atualizações encontradas: {0}   ·   Opcionais/drivers: {1}",
                busca.Total, busca.Opcionais));
            if (busca.Interativas > 0)
                log(string.Format(
                    "{0} atualização(ões) declaram que podem pedir interação (normal em drivers) — " +
                    "todas entram na fila e instalam em modo silencioso forçado.", busca.Interativas));

            if (busca.Total == 0)
            {
                log("Nenhuma atualização pendente — Windows 100% atualizado!");
                estado.Fase = Depois("updates");
                estado.Salvar();
                return true;
            }

            foreach (var item in busca.Itens)
                log((item.Driver ? "[driver] " : item.Opcional ? "[opcional] " : "") + item.Titulo);

            if (!await Ponto()) return false;

            // Download item a item com ping, velocidade e ETA reais
            telaProg.Etapa(string.Format("Baixando {0} atualização(ões), uma por vez...", busca.Total));
            atualizador.AoProgressoDetalhado = delegate(ProgressoUpdate p)
            {
                AtualizarUiWindowsUpdate(p);
            };
            atualizador.AoProgredirDownload = delegate(int geral, int idx, int pctItem, string titulo)
            {
                if (atualizador.AoProgressoDetalhado == null)
                    telaProg.Progresso(geral, string.Format("Baixando {0} de {1} ({2}% desta) — {3}",
                        idx, busca.Total, pctItem, Curto(titulo)));
            };
            if (!await TentarUpdate(delegate
                { return Task.Run(delegate { atualizador.Baixar(busca, controle); }); }, "Download", log))
            {
                telaProg.LimparItem();
                if (controle.Parando) return false;
                estado.Fase = Depois("updates");
                estado.Salvar();
                return true;
            }
            telaProg.LimparItem();
            if (controle.Parando) { await Interromper(); return false; }
            string resumoDownload = string.Format("Download: {0} de {1} atualização(ões) prontas para instalar.",
                busca.Baixados, busca.Total);
            telaProg.Progresso(busca.Baixados * 100 / busca.Total, resumoDownload);
            log(resumoDownload);
            if (busca.Baixados < busca.Total) AvisarUpdate(resumoDownload + " Consulte as falhas por item no relatório.", log);

            if (!await Ponto()) return false;

            // Instalacao item a item com status e tempo estimado reais (nunca abortada no meio)
            telaProg.Etapa(string.Format("Instalando {0} atualização(ões) baixadas, uma por vez...", busca.Baixados));
            telaProg.Progresso(0, "");
            atualizador.AoProgredirInstalacao = delegate(int geral, int idx, int pctItem, string titulo)
            {
                if (atualizador.AoProgressoDetalhado == null)
                    telaProg.Progresso(geral, string.Format("Instalando {0} de {1} ({2}% desta) — {3}",
                        idx, busca.Baixados, pctItem, Curto(titulo)));
            };
            if (busca.Baixados > 0)
                await Task.Run(delegate { atualizador.Instalar(busca, controle); });
            telaProg.LimparItem();
            telaProg.Progresso(busca.Baixados > 0 ? busca.Instalados * 100 / busca.Baixados : 0,
                string.Format("Instaladas: {0} de {1} atualização(ões) baixadas.", busca.Instalados, busca.Baixados));
            log("Instalação desta rodada concluída.");

            var registro = new RodadaUpdates();
            registro.Numero = rodada;
            foreach (var item in busca.Itens)
                registro.Atualizacoes.Add(item.Titulo +
                    (item.Resultado == "ok" ? "" : " [" + item.Resultado + "]"));
            estado.Rodadas.Add(registro);
            estado.Salvar();

            if (controle.Parando) { await Interromper(); return false; }

            if (atualizador.RebootNecessario)
            {
                estado.Reinicios++;
                estado.Salvar();
                TarefaInicio.Criar(log);
                Mostrar(telaReiniciar);
                telaReiniciar.Iniciar();
                return false;
            }
            if (busca.Instalados == 0)
            {
                AvisarUpdate("Nenhuma atualização foi instalada nesta rodada; seguindo com pendências registradas.", log);
                estado.Fase = Depois("updates");
                estado.Salvar();
            }
            // Sem reboot necessario, verifica novamente sem reiniciar a maquina.
            return true;
        }

        void AvisarUpdate(string mensagem, Action<string> log)
        {
            log(mensagem);
            estado.AvisosWindowsUpdate.Add(mensagem);
            estado.Salvar();
        }

        async Task<bool> TentarUpdate(Func<Task> operacao, string nome, Action<string> log)
        {
            for (int tentativa = 1; tentativa <= 3; tentativa++)
            {
                if (!await Ponto()) return false;
                bool cancelado = false;
                try { await operacao(); return true; }
                catch (OperationCanceledException) { cancelado = true; }
                // Nunca sobrepoe uma tentativa cujo cancelamento nao foi confirmado.
                catch (WindowsUpdateEmAndamentoException) { throw; }
                catch (Exception ex)
                {
                    log(string.Format("{0} do Windows Update, tentativa {1}/3: {2}",
                        nome, tentativa, AtualizadorWindows.Erro(ex)));
                }
                if (cancelado) { controle.Parar(); await Interromper(); return false; }
                if (tentativa < 3)
                {
                    telaProg.Contagens(nome + ": nova tentativa em 20 segundos...");
                    for (int i = 0; i < 40 && !controle.Parando; i++) await Task.Delay(500);
                }
            }
            if (!await Ponto()) return false;
            AvisarUpdate(nome + " do Windows Update falhou após 3 tentativas. Há atualizações não verificadas ou pendentes.", log);
            return false;
        }

        // Etapa 0 das instalacoes: por o winget, o cliente da Loja e os
        // catalogos de manifestos em dia. Instalador velho e catalogo velho
        // sao a maior causa de falha na hora de instalar os programas.
        async Task FasePreparar(Action<string> log)
        {
            telaProg.Fase("Preparando os instaladores");
            telaProg.Contagens("winget · Microsoft Store · catálogos de pacotes");
            telaProg.Etapa("Deixando os próprios instaladores atualizados antes de instalar qualquer coisa...");
            telaProg.Progresso(0, "");

            InstaladorApps inst = Instalador();
            await Task.Run(delegate
            {
                inst.Preparar(estado, log, delegate(int pct, string detalhe)
                {
                    telaProg.Progresso(pct, detalhe);
                }, controle);
            });
            telaProg.Progresso(100, "Instaladores prontos.");
        }

        async Task FaseApps(Action<string> log)
        {
            List<AppCatalogo> lista = Catalogo.Resolver(estado.Escolhidos);
            telaProg.Fase("Instalação de programas");
            telaProg.Contagens(string.Format("{0} programa(s) escolhido(s) na primeira tela",
                lista.Count));
            telaProg.Progresso(0, "");

            InstaladorApps instalador = Instalador();
            if (!instalador.TemWinget)
            {
                telaProg.Etapa("Verificando o winget (Windows Package Manager)...");
                await Task.Run(delegate { return instalador.Garantir(log); });
            }

            // Um app ja registrado numa passagem anterior (antes de um reinicio,
            // por exemplo) nao e reinstalado.
            var feitos = new List<string>();
            foreach (AppInstalado a in estado.Apps) feitos.Add(a.Id);
            var estFila = new EstimadorFila(lista.Count);
            var pingApps = new MedidorPing();
            pingApps.AtualizarSeNecessario();

            for (int i = 0; i < lista.Count; i++)
            {
                if (!await Ponto()) return;
                AppCatalogo alvo = lista[i];
                if (feitos.Contains(alvo.Chave))
                {
                    estFila.RegistrarConcluido(TimeSpan.Zero);
                    continue;
                }

                string discoAlvo = estado.ObterDisco(alvo.Chave);
                int indice = i;
                var swApp = Stopwatch.StartNew();
                pingApps.AtualizarSeNecessario();

                telaProg.Contagens(string.Format("{0} de {1} programas   ·   {2}",
                    i + 1, lista.Count, pingApps.Texto()));
                telaProg.Etapa(string.Format("Instalando {0} de {1}: {2}{3}",
                    i + 1, lista.Count, alvo.Nome, discoAlvo == "C" ? "" : " (disco " + discoAlvo + ":)"));
                telaProg.Progresso((int)(i * 100.0 / lista.Count), alvo.Nome + " — " + alvo.Vias);
                telaProg.ProgressoItem(0, Curto(alvo.Nome) + ": iniciando (0%)");

                AppInstalado app = await Task.Run(delegate
                {
                    return instalador.Instalar(alvo, discoAlvo, log, delegate(int pctApp, string detalhe)
                    {
                        pingApps.AtualizarSeNecessario();
                        int geral = (int)((indice + pctApp / 100.0) * 100.0 / lista.Count);
                        TimeSpan? etaGeral = estFila.TempoRestanteGeral(null, swApp.Elapsed);
                        string cont = string.Format("{0} de {1} programas   ·   {2}",
                            indice + 1, lista.Count, pingApps.Texto());
                        if (etaGeral.HasValue)
                            cont += "   ·   Fila ~" + EstimadorProgresso.FormatarDuracao(etaGeral.Value);
                        telaProg.Contagens(cont);
                        telaProg.Progresso(geral, detalhe == null
                            ? string.Format("{0}: {1}%", alvo.Nome, pctApp) : detalhe);
                        telaProg.ProgressoItem(pctApp, string.Format("{0}: {1}%", Curto(alvo.Nome), pctApp));
                    });
                });
                swApp.Stop();
                estFila.RegistrarConcluido(swApp.Elapsed);
                estado.Apps.Add(app);
                estado.Salvar();
            }

            telaProg.LimparItem();
            telaProg.Progresso(100, "Programas concluídos.");
        }

        async Task FaseUpgrade(Action<string> log)
        {
            telaProg.Fase("Atualizando tudo o que já está instalado");
            telaProg.Contagens("Apps da Microsoft Store + programas comuns (winget)");

            // 1) Apps da Microsoft Store — acompanhamento item a item com
            //    velocidade, ETA, retomada de pausados e anti-travamento.
            telaProg.Etapa("Atualizando os apps da Microsoft Store...");
            telaProg.Progresso(0, "Consultando catálogo da Microsoft Store...");
            var loja = new LojaMicrosoft();
            loja.AoLogar = log;
            loja.AoProgressoDetalhado = delegate(ProgressoLoja p)
            {
                string cont = string.Format("Microsoft Store: {0} de {1} concluído(s)   ·   {2}",
                    p.Concluidos, Math.Max(p.Total, p.Concluidos), MedidorPing.FormatarPing(p.PingMs));
                if (p.TempoRestanteGeral.HasValue)
                    cont += "   ·   Restante geral ~" + EstimadorProgresso.FormatarDuracao(p.TempoRestanteGeral.Value);
                telaProg.Contagens(cont);

                int atual = Math.Min(p.Concluidos + 1, Math.Max(1, p.Total));
                string tent = p.Tentativa > 1 ? string.Format(" (tentativa {0}/2)", p.Tentativa) : "";
                telaProg.Etapa(string.Format("Microsoft Store ({0} de {1}): {2}{3}",
                    atual, Math.Max(1, p.Total), Curto(p.NomeItem), tent));
                telaProg.ProgressoItem(p.PercentualItem,
                    string.Format("{0}: {1}%", p.EstadoItem, p.PercentualItem));
                telaProg.Progresso(p.PercentualGeral,
                    LojaMicrosoft.FormatarDetalhe(p) + " · " + EstimadorProgresso.FormatarRelogio(p.DecorridoItem));
            };
            loja.AoProgredir = delegate(int pct, string detalhe)
            {
                if (loja.AoProgressoDetalhado == null || pct == 100)
                    telaProg.Progresso(pct, detalhe);
            };
            bool lojaOk = await Task.Run(delegate { return loja.Atualizar(estado, controle); });
            telaProg.LimparItem();
            if (!lojaOk)
            {
                log("Não consegui acionar a atualização automática da Loja; abrindo a página " +
                    "de atualizações da Microsoft Store para acompanhar manualmente.");
                try { Process.Start("ms-windows-store://downloadsandupdates"); }
                catch { }
            }

            if (!await Ponto()) return;

            // 2) Programas comuns via winget, pacote a pacote, com status detalhado e anti-travamento
            telaProg.Etapa("Atualizando os programas pelo winget, um pacote por vez...");
            telaProg.Progresso(0, "Consultando atualizações pendentes no winget...");

            InstaladorApps instalador = Instalador();
            bool temWinget = instalador.TemWinget;
            if (!temWinget)
                temWinget = await Task.Run(delegate { return instalador.Garantir(log); });
            if (temWinget)
            {
                await Task.Run(delegate
                {
                    instalador.AtualizarTudo(estado, log, delegate(ProgressoPacote p)
                    {
                        AtualizarUiPacoteWinget(p);
                    }, controle);
                });
            }
            else
            {
                log("winget indisponível — atualização geral de aplicativos pulada.");
            }

            telaProg.LimparItem();
            telaProg.Progresso(100, "Atualização geral concluída.");
        }

        void AtualizarUiWindowsUpdate(ProgressoUpdate p)
        {
            string cont = string.Format("Item {0} de {1}   ·   {2}",
                p.IndiceItem, Math.Max(1, p.TotalItens), MedidorPing.FormatarPing(p.PingMs));
            if (p.TempoRestanteGeral.HasValue)
                cont += "   ·   Restante geral ~" + EstimadorProgresso.FormatarDuracao(p.TempoRestanteGeral.Value);
            telaProg.Contagens(cont);

            string acao = p.EhDownload ? "Baixando" : "Instalando";
            string tent = p.TotalTentativas > 1 && p.Tentativa > 1
                ? string.Format(" (tentativa {0}/{1})", p.Tentativa, p.TotalTentativas)
                : "";
            telaProg.Etapa(string.Format("{0} {1} de {2}{3} — {4}",
                acao, p.IndiceItem, Math.Max(1, p.TotalItens), tent, Curto(p.Titulo)));
            telaProg.ProgressoItem(p.PercentualItem,
                string.Format("{0}: {1}%", p.FaseItem, p.PercentualItem));

            var detalhes = new List<string>();
            if (p.EhDownload && p.BytesTotal > 0)
            {
                string vel = EstimadorProgresso.FormatarVelocidade(p.VelocidadeBytesPorSeg);
                detalhes.Add(string.Format("{0} / {1}{2}",
                    EstimadorProgresso.FormatarBytes(p.BytesBaixados),
                    EstimadorProgresso.FormatarBytes(p.BytesTotal),
                    vel.Length > 0 ? " · " + vel : ""));
            }
            else
            {
                detalhes.Add(string.Format("{0} ({1}%)", p.FaseItem, p.PercentualItem));
            }
            detalhes.Add(EstimadorProgresso.FormatarEta(p.TempoRestanteItem, p.TempoSemMudanca));
            detalhes.Add(EstimadorProgresso.FormatarRelogio(p.DecorridoItem));
            telaProg.Progresso(p.PercentualGeral, string.Join(" · ", detalhes.ToArray()));
        }

        void AtualizarUiPacoteWinget(ProgressoPacote p)
        {
            if (p.TotalItens <= 0)
            {
                telaProg.Contagens("Programas comuns (winget)   ·   " + MedidorPing.FormatarPing(p.PingMs));
                telaProg.Progresso(0, string.Format("{0}... ({1})",
                    p.FaseItem, EstimadorProgresso.FormatarRelogio(p.DecorridoItem)));
                return;
            }

            string cont = string.Format("Programas (winget): {0} de {1}   ·   {2}",
                p.IndiceItem, p.TotalItens, MedidorPing.FormatarPing(p.PingMs));
            if (p.TempoRestanteGeral.HasValue)
                cont += "   ·   Restante geral ~" + EstimadorProgresso.FormatarDuracao(p.TempoRestanteGeral.Value);
            telaProg.Contagens(cont);

            string sub = string.IsNullOrEmpty(p.Subtitulo) ? "" : " (" + p.Subtitulo + ")";
            telaProg.Etapa(string.Format("Atualizando {0} de {1}: {2}{3}",
                p.IndiceItem, p.TotalItens, Curto(p.NomeItem), sub));
            telaProg.ProgressoItem(p.PercentualItem,
                string.Format("{0}: {1}%", p.FaseItem, p.PercentualItem));

            var detalhes = new List<string>();
            if (p.BytesTotal > 0 && p.FaseItem == "Baixando")
            {
                string vel = EstimadorProgresso.FormatarVelocidade(p.VelocidadeBytesPorSeg);
                detalhes.Add(string.Format("{0} / {1}{2}",
                    EstimadorProgresso.FormatarBytes(p.BytesBaixados),
                    EstimadorProgresso.FormatarBytes(p.BytesTotal),
                    vel.Length > 0 ? " · " + vel : ""));
            }
            else
            {
                detalhes.Add(string.Format("{0} ({1}%)", p.FaseItem, p.PercentualItem));
            }
            detalhes.Add(EstimadorProgresso.FormatarEta(p.TempoRestanteItem, p.TempoSemMudanca));
            detalhes.Add(EstimadorProgresso.FormatarRelogio(p.DecorridoItem));
            telaProg.Progresso(p.PercentualGeral, string.Join(" · ", detalhes.ToArray()));
        }

        async Task Finalizar(Action<string> log)
        {
            telaProg.Fase("Finalizando");
            telaProg.LimparItem();
            telaProg.Etapa(estado.ModoOusado
                ? "Mantendo o desempenho máximo e configurando o monitor para desligar em " +
                  Energia.MINUTOS_MONITOR_OUSADO + " min..."
                : "Restaurando o plano de energia recomendado...");
            await Task.Run(delegate { AplicarEnergiaFinal(log); });
            TarefaInicio.Remover();
            estado.Fase = "concluido";
            estado.Salvar();
            MostrarFinal();
        }

        // Parada pedida pelo tecnico: devolve a maquina a um estado saudavel
        // (energia recomendada, sem tarefa de retomada) e mostra o que deu
        // tempo de fazer.
        async Task Interromper()
        {
            if (jaInterrompeu) return;
            jaInterrompeu = true;
            telaProg.Fase("Interrompendo");
            telaProg.LimparItem();
            telaProg.Etapa("Restaurando o plano de energia e encerrando com segurança...");
            estado.Interrompido = true;
            estado.Salvar();
            // Vale a escolha do tecnico tambem aqui: parar no meio nao e
            // motivo para devolver a maquina a um modo que ele nao pediu.
            await Task.Run(delegate { AplicarEnergiaFinal(telaProg.Log); });
            TarefaInicio.Remover();
            estado.Fase = "concluido";
            estado.Salvar();
            MostrarFinal();
        }

        // O que fica na maquina depois que tudo termina - inclusive quando o
        // tecnico manda parar no meio.
        void AplicarEnergiaFinal(Action<string> log)
        {
            if (estado.ModoOusado)
            {
                estado.ProtetorConfigurado = Energia.ManterMaximo(estado, log);
            }
            else
            {
                Energia.Restaurar(estado, log);
            }
        }

        void ReiniciarAgora()
        {
            SalvarEstadoJanela();
            Estado.LogArquivo("Reiniciando o computador...");
            Executor.Rodar("shutdown.exe", "/r /t 3");
            Application.Exit();
        }

        static string Curto(string titulo)
        {
            if (string.IsNullOrEmpty(titulo)) return "";
            if (titulo.Length <= 58) return titulo;
            return titulo.Substring(0, 57) + "…";
        }

        // Modo --preview: so demonstra as telas com dados ficticios.
        async Task FluxoPreview()
        {
            telaProg.Fase("Preparando os instaladores (PRÉVIA)");
            telaProg.Contagens("winget · Microsoft Store · catálogos de pacotes");
            telaProg.Etapa("Deixando os próprios instaladores atualizados... (simulação)");
            string[] passos = new string[]
            {
                "Procurando o winget nesta máquina...",
                "Atualizando o App Installer e a Microsoft Store...",
                "Reconferindo o winget...",
                "Limpando o cache de instaladores...",
                "Baixando os catálogos de pacotes mais recentes..."
            };
            for (int p = 0; p <= 100; p += 4)
            {
                telaProg.Progresso(p, passos[Math.Min(passos.Length - 1, p / 21)]);
                await Task.Delay(20);
            }
            telaProg.Log("Catálogos atualizados — os manifestos agora são os mais recentes. (simulação)");

            telaProg.Fase("Windows Update — verificação 1 (PRÉVIA)");
            telaProg.Contagens("Item 1 de 7   ·   Ping Microsoft: 18 ms   ·   Restante geral ~2m 10s");
            telaProg.Etapa("Baixando 1 de 7 — Atualização Cumulativa para Windows 11 (simulação)");
            for (int p = 0; p <= 100; p += 4)
            {
                int idx = 1 + p * 6 / 100;
                int pctItem = (p * 7) % 100;
                telaProg.ProgressoItem(pctItem, string.Format("Baixando: {0}%", pctItem));
                telaProg.Progresso(p, string.Format("{0:0.0} MB / 240,0 MB · 14,2 MB/s · restante ~{1}s · 00:00:{2:00}",
                    pctItem * 2.4, Math.Max(1, (100 - pctItem) / 4), p / 2));
                await Task.Delay(20);
            }
            telaProg.Log("Download de todas as atualizações concluído. (simulação)");
            telaProg.Etapa("Instalando 1 de 7 — Atualização Cumulativa para Windows 11 (simulação)");
            for (int p = 0; p <= 100; p += 4)
            {
                int pctItem = (p * 7) % 100;
                telaProg.ProgressoItem(pctItem, string.Format("Instalando: {0}%", pctItem));
                telaProg.Progresso(p, string.Format("Instalando ({0}%) · restante ~{1}s · 00:00:{2:00}",
                    pctItem, Math.Max(1, (100 - pctItem) / 3), p / 2));
                await Task.Delay(20);
            }
            telaProg.LimparItem();

            var fake = new Estado();
            fake.InicioEm = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
            fake.Reinicios = 2;
            fake.FazerWindowsUpdate = estado.FazerWindowsUpdate;
            fake.FazerInstalacao = estado.FazerInstalacao;
            fake.FazerAtualizacaoGeral = estado.FazerAtualizacaoGeral;
            fake.Escolhidos = new List<string>(estado.Escolhidos);
            fake.ModoOusado = estado.ModoOusado;
            fake.ProtetorConfigurado = estado.ModoOusado;

            var rodada = new RodadaUpdates();
            rodada.Numero = 1;
            rodada.Atualizacoes.Add("Atualização Cumulativa para Windows 11 (KB5044033)");
            rodada.Atualizacoes.Add("Intel Corporation - Display - 31.0.101.4502");
            rodada.Atualizacoes.Add("Atualização de Definições do Microsoft Defender (KB2267602)");
            fake.Rodadas.Add(rodada);

            string[] versoes = new string[] { "1.4.2", "26.1.0", "7.12", "3.2.1", "18.9.5", "2026.3" };
            int n = 0;
            foreach (AppCatalogo a in Catalogo.Resolver(estado.Escolhidos))
            {
                var app = new AppInstalado();
                app.Nome = a.Nome;
                app.Id = a.Chave;
                app.Disco = estado.ObterDisco(a.Chave);
                app.Versao = versoes[n % versoes.Length];
                app.Status = n % 7 == 3 ? "já estava instalado" : "instalado";
                if (ClienteJogos.BaixaAoAbrir(a)) app.Status += " — o restante do jogo é baixado ao abrir";
                if (a.PorCliente) { app.Versao = null; app.Status = ClienteJogos.De(a).Status; }
                fake.Apps.Add(app);
                n++;
            }
            fake.Preparo.Add("winget encontrado na versão v1.29.290.");
            fake.Preparo.Add("1 instalador(es) atualizado(s) pela Loja.");
            fake.Preparo.Add("Cache de instaladores limpo (718 MB).");
            fake.Preparo.Add("Catálogos de pacotes atualizados.");
            fake.Upgrades.Add("Microsoft Store: 10 de 10 app(s) atualizado(s).");
            fake.Upgrades.Add("Mozilla Firefox (Mozilla.Firefox): atualizado — 132.0 → 133.0");
            fake.Upgrades.Add("WinRAR 7.23 (64-bit) (RARLab.WinRAR): atualizado — 7.23.0 → 7.30.0");
            fake.Upgrades.Add("Android Studio (Google.AndroidStudio): o próprio aplicativo cuida da " +
                "atualização (o winget não atualiza este pacote) [0x8A150114]");
            fake.Upgrades.Add("Verificação final: 1 atualizado(s) pelo próprio aplicativo.");

            estado = fake;
            MostrarFinal();
        }
    }
}
