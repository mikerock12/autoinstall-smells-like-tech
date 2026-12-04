using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace AutoInstall
{
    public enum DirecaoRedimensionar
    {
        Nenhuma,
        Esquerda,
        Direita,
        Topo,
        Base,
        TopoEsquerda,
        TopoDireita,
        BaseEsquerda,
        BaseDireita
    }

    public class JanelaEstado
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Largura { get; set; }
        public int Altura { get; set; }
        public bool Maximizado { get; set; }
    }

    // Persiste a posicao, o tamanho restaurado e o estado (maximizado ou
    // normal) em um arquivo proprio, independente do estado.json (para que
    // "Refazer" ou o fim de uma execucao nao apague a preferencia de janela).
    public static class JanelaConfig
    {
        public static string ArquivoPadrao
        {
            get { return Path.Combine(Estado.Pasta, "janela.json"); }
        }

        static string ArquivoReserva
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SmellsLikeTech", "AutoInstall", "janela.json");
            }
        }

        public static JanelaEstado Carregar()
        {
            if (Estado.ModoPrevia) return null;
            JanelaEstado e = CarregarDe(ArquivoPadrao);
            if (e != null) return e;
            return CarregarDe(ArquivoReserva);
        }

        public static JanelaEstado CarregarDe(string caminho)
        {
            try
            {
                if (string.IsNullOrEmpty(caminho) || !File.Exists(caminho)) return null;
                var js = new JavaScriptSerializer();
                var e = js.Deserialize<JanelaEstado>(File.ReadAllText(caminho, Encoding.UTF8));
                if (e != null && e.Largura > 0 && e.Altura > 0) return e;
            }
            catch { }
            return null;
        }

        public static void Salvar(JanelaEstado estado)
        {
            if (Estado.ModoPrevia || estado == null) return;
            if (SalvarEm(ArquivoPadrao, estado)) return;
            SalvarEm(ArquivoReserva, estado);
        }

        public static bool SalvarEm(string caminho, JanelaEstado estado)
        {
            if (string.IsNullOrEmpty(caminho) || estado == null) return false;
            try
            {
                string pasta = Path.GetDirectoryName(caminho);
                if (!string.IsNullOrEmpty(pasta)) Directory.CreateDirectory(pasta);
                var js = new JavaScriptSerializer();
                File.WriteAllText(caminho, js.Serialize(estado), new UTF8Encoding(false));
                return true;
            }
            catch { return false; }
        }

        public static Rectangle AjustarParaTelas(JanelaEstado salvo, Size minimo)
        {
            Screen[] telas = Screen.AllScreens;
            var areas = new Rectangle[telas.Length];
            for (int i = 0; i < telas.Length; i++) areas[i] = telas[i].WorkingArea;
            return AjustarParaTelas(salvo, minimo, areas, Cursor.Position);
        }

        public static Rectangle AjustarParaTelas(JanelaEstado salvo, Size minimo,
            Rectangle[] areasTrabalho, Point pontoCursor)
        {
            if (areasTrabalho == null || areasTrabalho.Length == 0)
                areasTrabalho = new Rectangle[] { Screen.PrimaryScreen.WorkingArea };

            const int LARGURA_PADRAO = 1000;
            const int ALTURA_PADRAO = 700;

            if (salvo == null || salvo.Largura <= 0 || salvo.Altura <= 0)
            {
                Rectangle area = areasTrabalho[0];
                for (int i = 0; i < areasTrabalho.Length; i++)
                {
                    if (areasTrabalho[i].Contains(pontoCursor))
                    {
                        area = areasTrabalho[i];
                        break;
                    }
                }
                int margemL = area.Width > minimo.Width + 40 ? 40 : 0;
                int margemA = area.Height > minimo.Height + 40 ? 40 : 0;
                int w = Math.Min(LARGURA_PADRAO, area.Width - margemL);
                int h = Math.Min(ALTURA_PADRAO, area.Height - margemA);
                int minW = Math.Min(minimo.Width, area.Width);
                int minH = Math.Min(minimo.Height, area.Height);
                if (w < minW) w = minW;
                if (h < minH) h = minH;
                if (w > area.Width) w = area.Width;
                if (h > area.Height) h = area.Height;
                return new Rectangle(
                    area.Left + (area.Width - w) / 2,
                    area.Top + (area.Height - h) / 2,
                    w, h);
            }

            var desejado = new Rectangle(salvo.X, salvo.Y, salvo.Largura, salvo.Altura);
            Rectangle melhorArea = areasTrabalho[0];
            long maiorIntersecao = 0;
            for (int i = 0; i < areasTrabalho.Length; i++)
            {
                Rectangle inter = Rectangle.Intersect(desejado, areasTrabalho[i]);
                long px = (long)Math.Max(0, inter.Width) * Math.Max(0, inter.Height);
                if (px > maiorIntersecao)
                {
                    maiorIntersecao = px;
                    melhorArea = areasTrabalho[i];
                }
            }

            int limMinW = Math.Min(minimo.Width, melhorArea.Width);
            int limMinH = Math.Min(minimo.Height, melhorArea.Height);
            int largura = Math.Max(limMinW, Math.Min(salvo.Largura, melhorArea.Width));
            int altura = Math.Max(limMinH, Math.Min(salvo.Altura, melhorArea.Height));

            if (maiorIntersecao == 0)
            {
                return new Rectangle(
                    melhorArea.Left + (melhorArea.Width - largura) / 2,
                    melhorArea.Top + (melhorArea.Height - altura) / 2,
                    largura, altura);
            }

            int x = salvo.X;
            int y = salvo.Y;
            if (x < melhorArea.Left) x = melhorArea.Left;
            if (y < melhorArea.Top) y = melhorArea.Top;
            if (x + largura > melhorArea.Right) x = melhorArea.Right - largura;
            if (y + altura > melhorArea.Bottom) y = melhorArea.Bottom - altura;
            return new Rectangle(x, y, largura, altura);
        }
    }

    public static class RedimensionamentoJanela
    {
        const int BORDA = 7;
        const int CANTO = 14;
        const int BORDA_BOTOES = 4;

        public static DirecaoRedimensionar DetectarBorda(Size tamanhoJanela, Point pt, bool maximizado)
        {
            if (maximizado) return DirecaoRedimensionar.Nenhuma;
            int w = tamanhoJanela.Width;
            int h = tamanhoJanela.Height;
            if (w <= 0 || h <= 0) return DirecaoRedimensionar.Nenhuma;
            if (pt.X < 0 || pt.Y < 0 || pt.X >= w || pt.Y >= h) return DirecaoRedimensionar.Nenhuma;

            // Sobre os tres botoes da barra superior, so os 4 px mais externos
            // contam como redimensionamento para nunca roubar o clique.
            bool sobreBotoesTopo = pt.X >= w - BarraTitulo.LARGURA_BOTOES_TOTAL && pt.Y < BarraTitulo.ALTURA;
            if (sobreBotoesTopo)
            {
                bool topoExt = pt.Y < BORDA_BOTOES;
                bool dirExt = pt.X >= w - BORDA_BOTOES;
                if (topoExt && dirExt) return DirecaoRedimensionar.TopoDireita;
                if (topoExt) return DirecaoRedimensionar.Topo;
                if (dirExt) return DirecaoRedimensionar.Direita;
                return DirecaoRedimensionar.Nenhuma;
            }

            bool esqC = pt.X < CANTO;
            bool dirC = pt.X >= w - CANTO;
            bool topoC = pt.Y < CANTO;
            bool baseC = pt.Y >= h - CANTO;

            if (esqC && topoC) return DirecaoRedimensionar.TopoEsquerda;
            if (dirC && topoC) return DirecaoRedimensionar.TopoDireita;
            if (esqC && baseC) return DirecaoRedimensionar.BaseEsquerda;
            if (dirC && baseC) return DirecaoRedimensionar.BaseDireita;

            if (pt.X < BORDA) return DirecaoRedimensionar.Esquerda;
            if (pt.X >= w - BORDA) return DirecaoRedimensionar.Direita;
            if (pt.Y < BORDA) return DirecaoRedimensionar.Topo;
            if (pt.Y >= h - BORDA) return DirecaoRedimensionar.Base;

            return DirecaoRedimensionar.Nenhuma;
        }

        public static Cursor CursorPara(DirecaoRedimensionar d)
        {
            switch (d)
            {
                case DirecaoRedimensionar.TopoEsquerda:
                case DirecaoRedimensionar.BaseDireita:
                    return Cursors.SizeNWSE;
                case DirecaoRedimensionar.TopoDireita:
                case DirecaoRedimensionar.BaseEsquerda:
                    return Cursors.SizeNESW;
                case DirecaoRedimensionar.Esquerda:
                case DirecaoRedimensionar.Direita:
                    return Cursors.SizeWE;
                case DirecaoRedimensionar.Topo:
                case DirecaoRedimensionar.Base:
                    return Cursors.SizeNS;
                default:
                    return Cursors.Default;
            }
        }

        public static Rectangle CalcularNovosLimites(Rectangle inicio, Point delta,
            DirecaoRedimensionar dir, Size minimo)
        {
            int esq = inicio.Left;
            int topo = inicio.Top;
            int dirX = inicio.Right;
            int baseY = inicio.Bottom;

            bool mexeEsq = dir == DirecaoRedimensionar.Esquerda ||
                           dir == DirecaoRedimensionar.TopoEsquerda ||
                           dir == DirecaoRedimensionar.BaseEsquerda;
            bool mexeDir = dir == DirecaoRedimensionar.Direita ||
                           dir == DirecaoRedimensionar.TopoDireita ||
                           dir == DirecaoRedimensionar.BaseDireita;
            bool mexeTopo = dir == DirecaoRedimensionar.Topo ||
                            dir == DirecaoRedimensionar.TopoEsquerda ||
                            dir == DirecaoRedimensionar.TopoDireita;
            bool mexeBase = dir == DirecaoRedimensionar.Base ||
                            dir == DirecaoRedimensionar.BaseEsquerda ||
                            dir == DirecaoRedimensionar.BaseDireita;

            if (mexeEsq)
            {
                esq = inicio.Left + delta.X;
                if (dirX - esq < minimo.Width) esq = dirX - minimo.Width;
            }
            if (mexeDir)
            {
                dirX = inicio.Right + delta.X;
                if (dirX - esq < minimo.Width) dirX = esq + minimo.Width;
            }
            if (mexeTopo)
            {
                topo = inicio.Top + delta.Y;
                if (baseY - topo < minimo.Height) topo = baseY - minimo.Height;
            }
            if (mexeBase)
            {
                baseY = inicio.Bottom + delta.Y;
                if (baseY - topo < minimo.Height) baseY = topo + minimo.Height;
            }

            return Rectangle.FromLTRB(esq, topo, dirX, baseY);
        }
    }

    public static class Win32Janela
    {
        public const int WS_MINIMIZEBOX = 0x00020000;
        public const int WS_MAXIMIZEBOX = 0x00010000;
        public const int WS_SYSMENU = 0x00080000;
        public const int WM_GETMINMAXINFO = 0x0024;
        public const int WM_NCLBUTTONDOWN = 0x00A1;
        public const int WM_MOUSEMOVE = 0x0200;
        public const int WM_LBUTTONDOWN = 0x0201;
        public const int WM_LBUTTONUP = 0x0202;
        public const int HTCAPTION = 2;
        const uint MONITOR_DEFAULTTONEAREST = 2;

        [StructLayout(LayoutKind.Sequential)]
        struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsChild(IntPtr hWndParent, IntPtr hWnd);

        public static void AplicarMinMaxInfo(IntPtr handle, IntPtr lParam, Size minimo)
        {
            IntPtr monitor = MonitorFromWindow(handle, MONITOR_DEFAULTTONEAREST);
            if (monitor == IntPtr.Zero) return;
            var mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (!GetMonitorInfo(monitor, ref mi)) return;

            var mmi = (MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(MINMAXINFO));
            mmi.ptMaxPosition.X = mi.rcWork.Left - mi.rcMonitor.Left;
            mmi.ptMaxPosition.Y = mi.rcWork.Top - mi.rcMonitor.Top;
            mmi.ptMaxSize.X = mi.rcWork.Right - mi.rcWork.Left;
            mmi.ptMaxSize.Y = mi.rcWork.Bottom - mi.rcWork.Top;
            if (minimo.Width > 0) mmi.ptMinTrackSize.X = minimo.Width;
            if (minimo.Height > 0) mmi.ptMinTrackSize.Y = minimo.Height;
            Marshal.StructureToPtr(mmi, lParam, true);
        }
    }

    // Cabecalho padronizado no mesmo estilo escuro/laranja do AutoInstall,
    // com icone, titulo, arraste, duplo clique e botoes minimizar/maximizar/fechar.
    public class BarraTitulo : Control
    {
        public const int ALTURA = 38;
        const int LARGURA_BOTAO = 46;
        public const int LARGURA_BOTOES_TOTAL = LARGURA_BOTAO * 3;

        static readonly Font FonteApp = new Font("Segoe UI Semibold", 10f);
        static readonly Font FonteMarca = new Font("Segoe UI", 9.25f);

        public event Action AoMinimizar;
        public event Action AoAlternarMaximizar;
        public event Action AoFechar;
        public event Action AoIniciarArrasto;
        public event Action<double, int> AoArrastarDoMaximizado;

        readonly Image icone;
        readonly ToolTip dica = new ToolTip();
        bool maximizado;
        int botaoHover = -1; // 0 = min, 1 = max/rest, 2 = fechar
        int ultimoTip = -1;
        bool preparandoArrastoMax;
        Point inicioCliqueMax;

        public BarraTitulo(Image iconeGuaxinim)
        {
            icone = iconeGuaxinim;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = ALTURA;
            BackColor = Tema.FundoEscuro;
            TabStop = false;

            dica.InitialDelay = 400;
            dica.ReshowDelay = 150;
            dica.ShowAlways = true;
        }

        public bool Maximizado
        {
            get { return maximizado; }
            set
            {
                if (maximizado == value) return;
                maximizado = value;
                ultimoTip = -1;
                Invalidate();
            }
        }

        public Rectangle AreaMinimizar { get { return new Rectangle(Width - LARGURA_BOTAO * 3, 0, LARGURA_BOTAO, Height - 1); } }
        public Rectangle AreaMaximizar { get { return new Rectangle(Width - LARGURA_BOTAO * 2, 0, LARGURA_BOTAO, Height - 1); } }
        public Rectangle AreaFechar { get { return new Rectangle(Width - LARGURA_BOTAO, 0, LARGURA_BOTAO, Height - 1); } }

        int BotaoEm(Point pt)
        {
            if (AreaFechar.Contains(pt)) return 2;
            if (AreaMaximizar.Contains(pt)) return 1;
            if (AreaMinimizar.Contains(pt)) return 0;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (preparandoArrastoMax && (e.Button & MouseButtons.Left) == MouseButtons.Left)
            {
                if (Math.Abs(e.X - inicioCliqueMax.X) > 6 || Math.Abs(e.Y - inicioCliqueMax.Y) > 6)
                {
                    preparandoArrastoMax = false;
                    double proporcao = Width > 0 ? Math.Max(0.1, Math.Min(0.9, (double)e.X / Width)) : 0.5;
                    var h = AoArrastarDoMaximizado;
                    if (h != null) h(proporcao, e.Y);
                    return;
                }
            }

            int b = BotaoEm(e.Location);
            if (b != botaoHover)
            {
                botaoHover = b;
                Cursor = b >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            if (b != ultimoTip)
            {
                ultimoTip = b;
                if (b == 0) dica.SetToolTip(this, "Minimizar");
                else if (b == 1) dica.SetToolTip(this, maximizado ? "Restaurar" : "Maximizar");
                else if (b == 2) dica.SetToolTip(this, "Fechar");
                else dica.SetToolTip(this, "");
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            preparandoArrastoMax = false;
            if (botaoHover != -1)
            {
                botaoHover = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;

            int b = BotaoEm(e.Location);
            if (b >= 0) return;

            if (e.Clicks == 2)
            {
                preparandoArrastoMax = false;
                var hm = AoAlternarMaximizar;
                if (hm != null) hm();
                return;
            }

            if (maximizado)
            {
                preparandoArrastoMax = true;
                inicioCliqueMax = e.Location;
                return;
            }

            var ha = AoIniciarArrasto;
            if (ha != null) ha();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            preparandoArrastoMax = false;
            if (e.Button != MouseButtons.Left) return;

            int b = BotaoEm(e.Location);
            if (b == 0)
            {
                var h = AoMinimizar;
                if (h != null) h();
            }
            else if (b == 1)
            {
                var h = AoAlternarMaximizar;
                if (h != null) h();
            }
            else if (b == 2)
            {
                var h = AoFechar;
                if (h != null) h();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (var fundo = new SolidBrush(Tema.FundoEscuro))
                g.FillRectangle(fundo, ClientRectangle);

            // Mesma linha quente do rodape para dar unidade visual a janela.
            using (var linha = new Pen(Color.FromArgb(70, 52, 26)))
                g.DrawLine(linha, 0, Height - 1, Width, Height - 1);

            int xTexto = 14;
            if (icone != null)
            {
                var modo = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(icone, new Rectangle(12, (Height - 22) / 2, 22, 22));
                g.InterpolationMode = modo;
                xTexto = 42;
            }

            int larguraDisponivel = Math.Max(0, Width - LARGURA_BOTOES_TOTAL - xTexto - 10);
            if (larguraDisponivel > 20)
            {
                Size medApp = TextRenderer.MeasureText(g, "AutoInstall", FonteApp,
                    new Size(larguraDisponivel, Height), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                int wApp = Math.Min(larguraDisponivel, medApp.Width + 4);
                TextRenderer.DrawText(g, "AutoInstall", FonteApp,
                    new Rectangle(xTexto, 0, wApp, Height - 1),
                    Tema.Texto, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

                int xMarca = xTexto + wApp + 4;
                int restMarca = Width - LARGURA_BOTOES_TOTAL - xMarca - 8;
                if (restMarca > 40)
                {
                    TextRenderer.DrawText(g, "·  Smells Like Tech", FonteMarca,
                        new Rectangle(xMarca, 0, restMarca, Height - 1),
                        Tema.Laranja, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                }
            }

            DesenharBotao(g, AreaMinimizar, 0);
            DesenharBotao(g, AreaMaximizar, 1);
            DesenharBotao(g, AreaFechar, 2);
        }

        void DesenharBotao(Graphics g, Rectangle area, int indice)
        {
            bool hover = botaoHover == indice;
            if (hover)
            {
                Color corFundo = indice == 2 ? Color.FromArgb(204, 42, 42) : Tema.CartaoHover;
                using (var b = new SolidBrush(corFundo))
                    g.FillRectangle(b, area);
            }

            Color corIcone = hover
                ? (indice == 2 ? Color.White : Tema.LaranjaClaro)
                : Tema.TextoSuave;
            int cx = area.Left + area.Width / 2;
            int cy = area.Top + area.Height / 2;

            using (var caneta = new Pen(corIcone, 1.35f))
            {
                if (indice == 0)
                {
                    // Minimizar
                    g.DrawLine(caneta, cx - 5, cy + 1, cx + 5, cy + 1);
                }
                else if (indice == 1)
                {
                    // Maximizar ou Restaurar
                    if (maximizado)
                    {
                        g.DrawRectangle(caneta, cx - 5, cy - 3, 8, 8);
                        g.DrawLine(caneta, cx - 3, cy - 5, cx + 5, cy - 5);
                        g.DrawLine(caneta, cx + 5, cy - 5, cx + 5, cy + 3);
                        g.DrawLine(caneta, cx + 3, cy + 3, cx + 5, cy + 3);
                        g.DrawLine(caneta, cx - 3, cy - 5, cx - 3, cy - 3);
                    }
                    else
                    {
                        g.DrawRectangle(caneta, cx - 5, cy - 5, 10, 10);
                    }
                }
                else
                {
                    // Fechar
                    var suave = g.SmoothingMode;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawLine(caneta, cx - 5, cy - 5, cx + 5, cy + 5);
                    g.DrawLine(caneta, cx + 5, cy - 5, cx - 5, cy + 5);
                    g.SmoothingMode = suave;
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) dica.Dispose();
            base.Dispose(disposing);
        }
    }
}
