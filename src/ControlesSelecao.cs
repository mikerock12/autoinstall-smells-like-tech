using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace AutoInstall
{
    // Base dos itens marcaveis da primeira tela. O CheckBox do WinForms nao
    // aceita tema: o quadradinho vem do sistema, branco, e destoa do fundo
    // escuro. Aqui a caixa e desenhada junto com o resto do item, e o clique
    // vale na linha inteira — bem mais facil de acertar.
    public abstract class ItemMarcavel : Control
    {
        bool marcado;
        protected bool SobreOMouse;

        public event Action AoMudar;

        protected ItemMarcavel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            // Mesmo fundo do cartao que os contem: com a cor da janela, cada
            // item vira um retangulo escuro visivel dentro do painel claro.
            BackColor = Tema.Cartao;
        }

        public bool Marcado
        {
            get { return marcado; }
            set
            {
                if (marcado == value) return;
                marcado = value;
                Invalidate();
                var h = AoMudar;
                if (h != null) h();
            }
        }

        // Troca sem disparar o evento — usado pelos botoes "Recomendados",
        // "Todos" e "Limpar", que avisam o total uma vez so no fim.
        public void DefinirSemAvisar(bool v)
        {
            marcado = v;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            SobreOMouse = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SobreOMouse = false;
            Invalidate();
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (Enabled) Marcado = !Marcado;
        }

        // Caixa de marcacao: contorno cinza quando vazia, preenchida de laranja
        // com o "certo" branco quando marcada.
        protected void DesenharCaixa(Graphics g, int x, int y, int lado)
        {
            var r = new Rectangle(x, y, lado, lado);
            if (Marcado)
            {
                using (var b = new SolidBrush(Enabled ? Tema.Laranja : Tema.Borda))
                    g.FillRectangle(b, r);
                using (var caneta = new Pen(Enabled ? Color.FromArgb(24, 16, 6) : Tema.TextoSuave, 2f))
                {
                    caneta.StartCap = LineCap.Round;
                    caneta.EndCap = LineCap.Round;
                    var suave = g.SmoothingMode;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawLines(caneta, new Point[]
                    {
                        new Point(x + lado * 22 / 100, y + lado / 2),
                        new Point(x + lado * 42 / 100, y + lado * 70 / 100),
                        new Point(x + lado * 78 / 100, y + lado * 28 / 100)
                    });
                    g.SmoothingMode = suave;
                }
            }
            else
            {
                using (var b = new SolidBrush(Color.FromArgb(18, 20, 26)))
                    g.FillRectangle(b, r);
                using (var caneta = new Pen(SobreOMouse && Enabled ? Tema.Laranja : Tema.Borda))
                    g.DrawRectangle(caneta, r);
            }
        }

        protected static void Texto(Graphics g, string s, Font f, Color c, Rectangle r)
        {
            TextRenderer.DrawText(g, s, f, r, c,
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis |
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }

        protected static void TextoDireita(Graphics g, string s, Font f, Color c, Rectangle r)
        {
            TextRenderer.DrawText(g, s, f, r, c,
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis |
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }
    }

    // Uma das tres etapas da primeira tela: caixa grande, titulo e explicacao.
    public class CartaoEtapa : ItemMarcavel
    {
        public static readonly Font FonteTitulo = new Font("Segoe UI Semibold", 12.5f);
        public static readonly Font FonteTexto = new Font("Segoe UI", 9.25f);

        readonly string numero;
        readonly string titulo;
        readonly string explicacao;

        // Quando true, o cartao nao pinta a propria borda: ele e o cabecalho
        // de um painel maior, que ja tem a dele (o caso dos programas).
        public bool SemBorda;

        public CartaoEtapa(string numero, string titulo, string explicacao)
        {
            this.numero = numero;
            this.titulo = titulo;
            this.explicacao = explicacao;
            Height = 84;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            var area = new Rectangle(0, 0, Width - 1, Height - 1);

            using (var b = new SolidBrush(SobreOMouse ? Tema.CartaoHover : Tema.Cartao))
                g.FillRectangle(b, ClientRectangle);
            if (!SemBorda)
                using (var caneta = new Pen(Marcado ? Tema.LaranjaBorda : Tema.Borda))
                    g.DrawRectangle(caneta, area);

            // Faixa laranja na lateral esquerda marca a etapa escolhida.
            if (Marcado)
                using (var b = new SolidBrush(Tema.Laranja))
                    g.FillRectangle(b, 0, 0, 4, Height);

            DesenharCaixa(g, 24, 21, 22);

            Texto(g, string.IsNullOrEmpty(numero) ? titulo : numero + ". " + titulo, FonteTitulo,
                Marcado ? Tema.Texto : Tema.TextoSuave, new Rectangle(62, 16, Width - 86, 26));

            // Altura do texto acompanha a do cartao: os cartoes de etapa tem
            // 84 px e duas linhas; um cartao mais alto ganha mais linhas sem
            // precisar de outra classe.
            TextRenderer.DrawText(g, explicacao, FonteTexto,
                new Rectangle(62, 42, Width - 86, Height - 48), Tema.TextoSuave,
                TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.Top);
        }
    }

    // Um programa do catalogo: caixa, icone proprio, nome, via, resumo de uma
    // linha, selo do disco de destino (padrao C:) e botao de tres pontinhos.
    public class ItemPrograma : ItemMarcavel
    {
        public static readonly Font FonteNome = new Font("Segoe UI Semibold", 9.5f);
        public static readonly Font FonteVia = new Font("Segoe UI", 7.75f);
        public static readonly Font FonteDesc = new Font("Segoe UI", 8.25f);
        public static readonly Font FonteDisco = new Font("Segoe UI Semibold", 8f);

        public readonly AppCatalogo App;
        public event Action<ItemPrograma, Point> AoAbrirOpcoes;
        public event Action<ItemPrograma> AoMudarDisco;

        string disco = "C";
        bool sobreOpcoes;

        public ItemPrograma(AppCatalogo app)
        {
            App = app;
            Height = 48;
        }

        public string Disco
        {
            get { return disco; }
            set
            {
                string normalizado = App.PorCliente ? "C" : InstaladorApps.NormalizarDisco(value);
                if (disco == normalizado) return;
                disco = normalizado;
                Invalidate();
                var h = AoMudarDisco;
                if (h != null) h(this);
            }
        }

        public void DefinirDiscoSemAvisar(string valor)
        {
            disco = App.PorCliente ? "C" : InstaladorApps.NormalizarDisco(valor);
            Invalidate();
        }

        public Rectangle AreaPontinhos
        {
            get { return new Rectangle(Math.Max(0, Width - 30), 12, 26, 24); }
        }

        public Rectangle AreaDisco
        {
            get { return new Rectangle(Math.Max(0, Width - 62), 14, 28, 20); }
        }

        public bool EstaNasOpcoes(Point pt)
        {
            return AreaPontinhos.Contains(pt) || AreaDisco.Contains(pt);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool agora = Enabled && EstaNasOpcoes(e.Location);
            if (agora != sobreOpcoes)
            {
                sobreOpcoes = agora;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (sobreOpcoes)
            {
                sobreOpcoes = false;
                Invalidate();
            }
        }

        protected override void OnClick(EventArgs e)
        {
            if (!Enabled) return;
            Point local = PointToClient(Cursor.Position);
            if (EstaNasOpcoes(local))
            {
                AbrirMenuOpcoes();
                return;
            }
            base.OnClick(e);
        }

        public void AbrirMenuOpcoes()
        {
            if (!Enabled) return;
            var h = AoAbrirOpcoes;
            if (h != null) h(this, new Point(AreaPontinhos.Left, AreaPontinhos.Bottom + 2));
        }

        // Selo com a classificacao indicativa brasileira, so nos jogos.
        bool DesenharClassificacao(Graphics g, int x, int y)
        {
            string c = ClassificacaoIndicativa.De(App);
            if (c == null) return false;
            Color fundo, texto = Color.White;
            switch (c)
            {
                case "L": fundo = Color.FromArgb(0, 150, 70); break;
                case "6": fundo = Color.FromArgb(0, 128, 140); break;
                case "10": fundo = Color.FromArgb(0, 122, 200); break;
                case "12": fundo = Color.FromArgb(250, 200, 20); texto = Color.Black; break;
                case "14": fundo = Color.FromArgb(240, 125, 20); texto = Color.Black; break;
                case "16": fundo = Color.FromArgb(215, 30, 40); break;
                case "18": fundo = Color.Black; break;
                default: fundo = Color.FromArgb(84, 90, 102); break;
            }
            var r = new Rectangle(x + 1, y, 22, 16);
            if (!Enabled) { fundo = Color.FromArgb(40, 43, 50); texto = Tema.TextoSuave; }
            using (var b = new SolidBrush(fundo)) g.FillRectangle(b, r);
            using (var caneta = new Pen(c == "18" ? Color.FromArgb(200, 200, 200) : fundo))
                g.DrawRectangle(caneta, r.X, r.Y, r.Width - 1, r.Height - 1);
            TextRenderer.DrawText(g, c, FonteDisco, r, texto, TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            return true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (SobreOMouse && Enabled)
                using (var b = new SolidBrush(Tema.CartaoHover))
                    g.FillRectangle(b, ClientRectangle);

            DesenharCaixa(g, 6, 16, 16);

            // Icone personalizado do aplicativo (28x28)
            Bitmap icone = IconesApps.Obter(App.Chave);
            if (icone != null)
            {
                var dest = new Rectangle(28, 10, 28, 28);
                if (Enabled)
                {
                    g.DrawImage(icone, dest);
                }
                else
                {
                    var cm = new ColorMatrix();
                    cm.Matrix33 = 0.42f;
                    using (var atr = new ImageAttributes())
                    {
                        atr.SetColorMatrix(cm);
                        g.DrawImage(icone, dest, 0, 0, icone.Width, icone.Height, GraphicsUnit.Pixel, atr);
                    }
                }
            }

            Color corNome = !Enabled ? Tema.Borda : (Marcado ? Tema.Texto : Tema.TextoSuave);
            Color corDesc = !Enabled ? Tema.Borda : Tema.TextoSuave;
            Color corVia = !Enabled ? Tema.Borda : Color.FromArgb(120, 126, 136);

            Rectangle rDisco = AreaDisco;
            Rectangle rPontinhos = AreaPontinhos;
            int xTexto = 62;
            int limiteTexto = Math.Max(xTexto + 40, rDisco.Left - 8);
            int larguraTexto = limiteTexto - xTexto;

            int larguraVia = TextRenderer.MeasureText(App.Vias, FonteVia).Width + 4;
            bool mostrarVia = larguraTexto >= 190 && larguraTexto - larguraVia >= 95;
            int larguraNome = mostrarVia ? larguraTexto - larguraVia - 4 : larguraTexto;

            int recuo = DesenharClassificacao(g, xTexto, 7) ? 26 : 0;
            Texto(g, App.Nome, FonteNome, corNome, new Rectangle(xTexto + recuo, 5, larguraNome - recuo, 20));
            if (mostrarVia)
                TextoDireita(g, App.Vias, FonteVia, corVia,
                    new Rectangle(limiteTexto - larguraVia, 6, larguraVia, 18));
            Texto(g, App.Descricao, FonteDesc, corDesc, new Rectangle(xTexto, 25, larguraTexto, 18));

            // Selo de disco (C: discreto por padrao; laranja quando outro disco)
            bool discoCustom = !string.Equals(disco, "C", StringComparison.OrdinalIgnoreCase);
            Color fundoDisco = !Enabled
                ? Color.FromArgb(20, 22, 28)
                : (discoCustom ? Color.FromArgb(54, 34, 14) : Color.FromArgb(26, 29, 37));
            Color bordaDisco = !Enabled
                ? Tema.Borda
                : (discoCustom || sobreOpcoes ? Tema.Laranja : Tema.Borda);
            Color corTxtDisco = !Enabled
                ? Tema.Borda
                : (discoCustom ? Tema.LaranjaClaro : Tema.TextoSuave);

            using (var b = new SolidBrush(fundoDisco))
                g.FillRectangle(b, rDisco);
            using (var caneta = new Pen(bordaDisco))
                g.DrawRectangle(caneta, rDisco.X, rDisco.Y, rDisco.Width - 1, rDisco.Height - 1);
            TextRenderer.DrawText(g, App.PorCliente ? "–" : disco + ":", FonteDisco, rDisco, corTxtDisco,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            // Botao de tres pontinhos (...)
            Color fundoBtn = !Enabled
                ? Color.Transparent
                : (sobreOpcoes ? Color.FromArgb(44, 49, 60) : (SobreOMouse ? Color.FromArgb(34, 38, 48) : Color.FromArgb(26, 29, 37)));
            Color bordaBtn = !Enabled
                ? Tema.Borda
                : (sobreOpcoes ? Tema.Laranja : Tema.Borda);
            Color corPontos = !Enabled
                ? Tema.Borda
                : (sobreOpcoes ? Tema.LaranjaClaro : Tema.TextoSuave);

            using (var b = new SolidBrush(fundoBtn))
                g.FillRectangle(b, rPontinhos);
            using (var caneta = new Pen(bordaBtn))
                g.DrawRectangle(caneta, rPontinhos.X, rPontinhos.Y, rPontinhos.Width - 1, rPontinhos.Height - 1);

            int cy = rPontinhos.Y + rPontinhos.Height / 2 - 1;
            int cx = rPontinhos.X + rPontinhos.Width / 2;
            using (var ponto = new SolidBrush(corPontos))
            {
                g.FillRectangle(ponto, cx - 7, cy, 3, 3);
                g.FillRectangle(ponto, cx - 1, cy, 3, 3);
                g.FillRectangle(ponto, cx + 5, cy, 3, 3);
            }
        }
    }
}
