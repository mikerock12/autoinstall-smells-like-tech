using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace AutoInstall
{
    // Painel com rolagem e sem tremidas ao rolar (o Panel comum nao tem
    // buffer duplo e a lista de programas pisca inteira a cada roda do mouse).
    public class PainelRolagem : Panel
    {
        public PainelRolagem()
        {
            DoubleBuffered = true;
            AutoScroll = true;
            BackColor = Tema.Fundo;
        }
    }

    class TabelaCoresMenuEscuro : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Tema.FundoEscuro; } }
        public override Color ImageMarginGradientBegin { get { return Tema.FundoEscuro; } }
        public override Color ImageMarginGradientMiddle { get { return Tema.FundoEscuro; } }
        public override Color ImageMarginGradientEnd { get { return Tema.FundoEscuro; } }
        public override Color MenuBorder { get { return Tema.LaranjaBorda; } }
        public override Color MenuItemBorder { get { return Tema.Laranja; } }
        public override Color MenuItemSelected { get { return Tema.CartaoHover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Tema.CartaoHover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Tema.CartaoHover; } }
        public override Color SeparatorDark { get { return Tema.Borda; } }
        public override Color SeparatorLight { get { return Tema.Borda; } }
        public override Color CheckBackground { get { return Color.FromArgb(60, 38, 16); } }
        public override Color CheckSelectedBackground { get { return Color.FromArgb(84, 52, 20); } }
        public override Color CheckPressedBackground { get { return Color.FromArgb(84, 52, 20); } }
    }

    class RendererMenuEscuro : ToolStripProfessionalRenderer
    {
        public RendererMenuEscuro() : base(new TabelaCoresMenuEscuro()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (!e.Item.Enabled)
                e.TextColor = Tema.TextoSuave;
            else if (e.Item.Selected)
                e.TextColor = Tema.LaranjaClaro;
            else
                e.TextColor = Tema.Texto;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            using (var b = new SolidBrush(Tema.Laranja))
                e.Graphics.FillEllipse(b, r.X + 4, r.Y + 4, 8, 8);
        }
    }

    // A primeira tela: o tecnico escolhe as etapas e, dentro da etapa de
    // instalacao, exatamente quais programas quer e em qual disco cada um vai.
    public class TelaSelecao : Panel
    {
        public event Action AoIniciar;

        const int MARGEM = 28;
        const int ALTURA_ITEM = 48;

        static readonly Font FonteDicaTitulo = new Font("Segoe UI Semibold", 9.5f);
        static readonly Font FonteDicaTexto = new Font("Segoe UI", 8.75f);
        static readonly Font FonteDicaMeta = new Font("Segoe UI", 8f);

        readonly Dictionary<string, Label> titulos = new Dictionary<string, Label>();
        readonly ToolTip dicas = new ToolTip();
        readonly ContextMenuStrip menuOpcoes = new ContextMenuStrip();

        readonly Label lblTitulo;
        readonly Label lblSub;
        readonly Label lblBusca;
        readonly Label lblCategoria;
        TextBox buscaApps;
        ComboBox filtroCategoria;
        Label resultadoBusca;
        int inicioGrade;
        int colunasAtuais = 2;

        readonly CartaoEtapa cartaoUpdate;
        readonly CartaoEtapa cartaoApps;
        readonly CartaoEtapa cartaoUpgrade;
        readonly CartaoEtapa cartaoOusado;
        readonly Panel painelApps;
        readonly PainelRolagem rolagem;
        readonly Label lblResumo;
        readonly Button btnIniciar;
        readonly List<ItemPrograma> itens = new List<ItemPrograma>();

        public TelaSelecao()
        {
            DoubleBuffered = true;
            BackColor = Tema.Fundo;

            ConfigurarDicas();
            ConfigurarMenuOpcoes();

            lblTitulo = new Label();
            lblTitulo.Text = "O que fazer nesta máquina?";
            lblTitulo.Font = new Font("Segoe UI Semibold", 17f);
            lblTitulo.ForeColor = Tema.Laranja;
            lblTitulo.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(lblTitulo);

            lblSub = new Label();
            lblSub.Text = "Marque as etapas e os programas. Use ⋯ em cada app para escolher o disco (padrão C:) " +
                          "e pare o mouse sobre o item para ler a descrição.";
            lblSub.Font = new Font("Segoe UI", 9.5f);
            lblSub.ForeColor = Tema.TextoSuave;
            lblSub.TextAlign = ContentAlignment.TopCenter;
            Controls.Add(lblSub);

            rolagem = new PainelRolagem();
            Controls.Add(rolagem);

            // ---- Etapa 1: Windows Update ----
            cartaoUpdate = new CartaoEtapa("1", "Atualizar o Windows por completo",
                "Busca tudo o que está pendente, inclusive atualizações opcionais e drivers. " +
                "Reinicia e procura de novo, quantas vezes for preciso, até não sobrar nenhuma.");
            cartaoUpdate.Marcado = true;
            cartaoUpdate.Height = 84;
            cartaoUpdate.AoMudar += delegate { AtualizarResumo(); };
            rolagem.Controls.Add(cartaoUpdate);

            // ---- Etapa 2: programas escolhidos ----
            painelApps = new Panel();
            painelApps.BackColor = Tema.Cartao;
            painelApps.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var caneta = new Pen(cartaoApps.Marcado ? Tema.LaranjaBorda : Tema.Borda))
                    e.Graphics.DrawRectangle(caneta, 0, 0, painelApps.Width - 1, painelApps.Height - 1);
            };

            cartaoApps = new CartaoEtapa("2", "Instalar programas",
                "Escolha abaixo o que esta máquina precisa. Antes de instalar, o winget, a Loja e os " +
                "catálogos de pacotes são atualizados — instalador velho é a maior causa de falha.");
            cartaoApps.SemBorda = true;
            cartaoApps.Marcado = true;
            cartaoApps.Height = 84;
            cartaoApps.AoMudar += delegate { AlternarLista(); };
            painelApps.Controls.Add(cartaoApps);

            int y = MontarAtalhos(painelApps, 90, out lblBusca, out lblCategoria);
            inicioGrade = y + 6;
            MontarItens(painelApps);
            rolagem.Controls.Add(painelApps);

            // ---- Etapa 3: atualizar o que ja existe ----
            cartaoUpgrade = new CartaoEtapa("3", "Atualizar tudo o que já está instalado",
                "Programas de desktop pelo winget, um pacote por vez (inclusive os que o modo em lote pula), " +
                "e apps da Microsoft Store pela mesma via do botão \"Atualizar todos\" da Loja.");
            cartaoUpgrade.Marcado = true;
            cartaoUpgrade.Height = 84;
            cartaoUpgrade.AoMudar += delegate { AtualizarResumo(); };
            rolagem.Controls.Add(cartaoUpgrade);

            // ---- Como a maquina fica no fim ----
            cartaoOusado = new CartaoEtapa("", "Sou ousado",
                "Ao terminar, mantém o plano de energia no desempenho máximo (discos, suspensão e " +
                "hibernação nunca desligam) e desliga apenas o monitor após " + Energia.MINUTOS_MONITOR_OUSADO +
                " min, preservando a vida útil da tela e economizando energia. Desmarcado, aplica Equilibrado.");
            cartaoOusado.Marcado = true;
            cartaoOusado.Height = 90;
            cartaoOusado.AoMudar += delegate { AtualizarResumo(); };
            rolagem.Controls.Add(cartaoOusado);

            // ---- Barra de baixo: resumo e o botao que comeca tudo ----
            lblResumo = new Label();
            lblResumo.Font = new Font("Segoe UI", 9.5f);
            lblResumo.ForeColor = Tema.TextoSuave;
            lblResumo.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(lblResumo);

            btnIniciar = new Button();
            btnIniciar.Text = "INICIAR";
            btnIniciar.Font = new Font("Segoe UI Semibold", 13f);
            btnIniciar.FlatStyle = FlatStyle.Flat;
            btnIniciar.FlatAppearance.BorderSize = 0;
            btnIniciar.BackColor = Tema.Laranja;
            btnIniciar.ForeColor = Color.FromArgb(24, 16, 6);
            btnIniciar.Cursor = Cursors.Hand;
            btnIniciar.Click += delegate
            {
                var h = AoIniciar;
                if (h != null) h();
            };
            Controls.Add(btnIniciar);

            buscaApps.TextChanged += delegate { ReorganizarLayout(true); };
            filtroCategoria.SelectedIndexChanged += delegate { ReorganizarLayout(true); };
            Size = new Size(920, 602);
            MarcarRecomendados();
            ReorganizarLayout(true);
        }

        public int ColunasAtuais { get { return colunasAtuais; } }

        void ConfigurarDicas()
        {
            dicas.OwnerDraw = true;
            dicas.InitialDelay = 260;
            dicas.ReshowDelay = 120;
            dicas.AutoPopDelay = 15000;
            dicas.ShowAlways = true;
            dicas.BackColor = Color.FromArgb(18, 21, 27);
            dicas.ForeColor = Tema.Texto;

            dicas.Popup += delegate(object sender, PopupEventArgs e)
            {
                string texto = dicas.GetToolTip(e.AssociatedControl);
                if (string.IsNullOrEmpty(texto)) return;
                string[] linhas = texto.Split('\n');
                string titulo = linhas.Length > 0 ? linhas[0] : "";
                string desc = linhas.Length > 1 ? linhas[1] : "";
                string meta = linhas.Length > 2 ? linhas[2] : "";

                const int MAX_L = 340;
                Size mTit = TextRenderer.MeasureText(titulo, FonteDicaTitulo, new Size(MAX_L, 40),
                    TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
                Size mDesc = TextRenderer.MeasureText(desc, FonteDicaTexto, new Size(MAX_L, 120),
                    TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
                Size mMeta = TextRenderer.MeasureText(meta, FonteDicaMeta, new Size(MAX_L, 60),
                    TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);

                int largura = Math.Max(180, Math.Min(MAX_L, Math.Max(mTit.Width, Math.Max(mDesc.Width, mMeta.Width)))) + 24;
                int altura = 10 + mTit.Height + 4 + mDesc.Height + (meta.Length > 0 ? 6 + mMeta.Height : 0) + 10;
                e.ToolTipSize = new Size(largura, altura);
            };

            dicas.Draw += delegate(object sender, DrawToolTipEventArgs e)
            {
                Graphics g = e.Graphics;
                using (var fundo = new SolidBrush(Color.FromArgb(18, 21, 27)))
                    g.FillRectangle(fundo, e.Bounds);
                using (var borda = new Pen(Tema.LaranjaBorda))
                    g.DrawRectangle(borda, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
                using (var faixa = new SolidBrush(Tema.Laranja))
                    g.FillRectangle(faixa, e.Bounds.X, e.Bounds.Y, 3, e.Bounds.Height);

                string texto = e.ToolTipText ?? "";
                string[] linhas = texto.Split('\n');
                string titulo = linhas.Length > 0 ? linhas[0] : "";
                string desc = linhas.Length > 1 ? linhas[1] : "";
                string meta = linhas.Length > 2 ? linhas[2] : "";

                int x = e.Bounds.X + 12;
                int w = Math.Max(60, e.Bounds.Width - 20);
                int y = e.Bounds.Y + 9;

                Size mTit = TextRenderer.MeasureText(g, titulo, FonteDicaTitulo, new Size(w, 40),
                    TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
                TextRenderer.DrawText(g, titulo, FonteDicaTitulo, new Rectangle(x, y, w, mTit.Height + 2),
                    Tema.LaranjaClaro, TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
                y += mTit.Height + 4;

                Size mDesc = TextRenderer.MeasureText(g, desc, FonteDicaTexto, new Size(w, 120),
                    TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
                TextRenderer.DrawText(g, desc, FonteDicaTexto, new Rectangle(x, y, w, mDesc.Height + 2),
                    Tema.Texto, TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
                y += mDesc.Height + 6;

                if (meta.Length > 0)
                {
                    TextRenderer.DrawText(g, meta, FonteDicaMeta, new Rectangle(x, y, w, Math.Max(16, e.Bounds.Bottom - y - 6)),
                        Tema.TextoSuave, TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
                }
            };
        }

        void ConfigurarMenuOpcoes()
        {
            menuOpcoes.Renderer = new RendererMenuEscuro();
            menuOpcoes.BackColor = Tema.FundoEscuro;
            menuOpcoes.ForeColor = Tema.Texto;
            menuOpcoes.Font = new Font("Segoe UI", 9f);
            menuOpcoes.ShowImageMargin = true;
            menuOpcoes.ShowCheckMargin = false;
        }

        string TextoDica(ItemPrograma item)
        {
            string rotDisco = item.App.PorCliente ? "Disco escolhido no " + ClienteJogos.De(item.App).Nome : item.Disco == "C" ? "Disco C: (padrão)" : "Disco " + item.Disco + ":";
            string idade = ClassificacaoIndicativa.Texto(item.App);
            return item.App.Nome + (idade.Length == 0 ? "" : " — " + idade) + "\n" + item.App.Descricao + "\n" +
                   item.App.Categoria + "  ·  " + rotDisco + "  ·  " + item.App.Vias;
        }

        void AtualizarDica(ItemPrograma item)
        {
            dicas.SetToolTip(item, TextoDica(item));
        }

        void AbrirMenuDisco(ItemPrograma item, Point pontoLocal)
        {
            menuOpcoes.Items.Clear();

            ClienteJogos cliente = ClienteJogos.De(item.App);
            if (cliente != null)
            {
                foreach (string texto in new string[] {
                    item.App.Nome + ": instalação por " + cliente.Nome,
                    "O AutoInstall instala o cliente em silêncio e deixa o atalho do jogo na área de trabalho.",
                    "Entre na sua conta, abra o atalho e confirme o download (e o disco) por lá." })
                {
                    var linha = new ToolStripMenuItem(texto);
                    linha.Enabled = false;
                    menuOpcoes.Items.Add(linha);
                }
                menuOpcoes.Items[0].Image = IconesApps.ObterPequeno(item.App.Chave);
                menuOpcoes.Show(item, pontoLocal);
                return;
            }

            var cabecalho = new ToolStripMenuItem("Instalar " + item.App.Nome + " em:");
            cabecalho.Enabled = false;
            cabecalho.Image = IconesApps.ObterPequeno(item.App.Chave);
            menuOpcoes.Items.Add(cabecalho);
            menuOpcoes.Items.Add(new ToolStripSeparator());

            List<InfoDisco> discos = DiscosInstalacao.Listar();
            bool temAtualNaLista = false;
            foreach (InfoDisco d in discos)
                if (string.Equals(d.Letra, item.Disco, StringComparison.OrdinalIgnoreCase)) temAtualNaLista = true;
            if (!temAtualNaLista)
            {
                var salvo = new InfoDisco();
                salvo.Letra = item.Disco;
                salvo.Rotulo = "Salvo anteriormente";
                salvo.Padrao = item.Disco == "C";
                discos.Add(salvo);
            }

            foreach (InfoDisco d in discos)
            {
                string letra = d.Letra;
                var opcao = new ToolStripMenuItem(d.DescricaoMenu());
                opcao.Checked = string.Equals(item.Disco, letra, StringComparison.OrdinalIgnoreCase);
                opcao.Click += delegate
                {
                    item.Disco = letra;
                };
                menuOpcoes.Items.Add(opcao);
            }

            if (UsaApenasSistema(item.App))
            {
                menuOpcoes.Items.Add(new ToolStripSeparator());
                var nota = new ToolStripMenuItem("Nota: o Microsoft 365 instala sempre no disco do sistema (C:).");
                nota.Enabled = false;
                menuOpcoes.Items.Add(nota);
            }

            menuOpcoes.Items.Add(new ToolStripSeparator());
            string discoAtual = item.Disco;
            var aplicarTodos = new ToolStripMenuItem(
                string.Format("Aplicar Disco {0}: a todos os programas marcados", discoAtual));
            aplicarTodos.Click += delegate
            {
                foreach (ItemPrograma outro in itens)
                    if (outro.Marcado)
                    {
                        outro.DefinirDiscoSemAvisar(discoAtual);
                        AtualizarDica(outro);
                    }
                AtualizarResumo();
            };
            menuOpcoes.Items.Add(aplicarTodos);

            if (ContarDiscosPersonalizados() > 0)
            {
                var restaurarPadrao = new ToolStripMenuItem("Restaurar todos para o Disco C: (padrão)");
                restaurarPadrao.Click += delegate
                {
                    foreach (ItemPrograma outro in itens)
                    {
                        outro.DefinirDiscoSemAvisar("C");
                        AtualizarDica(outro);
                    }
                    AtualizarResumo();
                };
                menuOpcoes.Items.Add(restaurarPadrao);
            }

            menuOpcoes.Show(item, pontoLocal);
        }

        static bool UsaApenasSistema(AppCatalogo app)
        {
            if (app == null || app.Metodos == null) return false;
            foreach (MetodoInstalacao m in app.Metodos)
                if (m.Via == Via.ODT) return true;
            return false;
        }

        int ContarDiscosPersonalizados()
        {
            int n = 0;
            foreach (ItemPrograma i in itens)
                if (i.Marcado && i.Disco != "C") n++;
            return n;
        }

        int MontarAtalhos(Panel dono, int y, out Label outLblBusca, out Label outLblCategoria)
        {
            var recomendados = Atalho("Recomendados", 24, y, 128);
            recomendados.Click += delegate { MarcarRecomendados(); };
            dono.Controls.Add(recomendados);

            var todos = Atalho("Todos visíveis", 160, y, 118);
            todos.Click += delegate { MarcarVisiveis(true); };
            dono.Controls.Add(todos);

            var limpar = Atalho("Limpar visíveis", 286, y, 118);
            limpar.Click += delegate { MarcarVisiveis(false); };
            dono.Controls.Add(limpar);

            var porIdade = Atalho("Jogos por idade ▾", 412, y, 134);
            porIdade.AccessibleDescription = "Marca jogos sem Steam conforme a classificação indicativa";
            porIdade.Click += delegate { AbrirMenuIdade(porIdade); };
            dono.Controls.Add(porIdade);

            resultadoBusca = new Label();
            resultadoBusca.Font = new Font("Segoe UI", 9f);
            resultadoBusca.ForeColor = Tema.TextoSuave;
            resultadoBusca.TextAlign = ContentAlignment.MiddleRight;
            resultadoBusca.SetBounds(554, y, 256, 28);
            dono.Controls.Add(resultadoBusca);

            outLblBusca = new Label();
            outLblBusca.Text = "Buscar aplicativo ou finalidade";
            outLblBusca.ForeColor = Tema.TextoSuave;
            outLblBusca.SetBounds(24, y + 38, 390, 20);
            dono.Controls.Add(outLblBusca);

            buscaApps = new TextBox();
            buscaApps.Font = new Font("Segoe UI", 10f);
            buscaApps.BackColor = Tema.FundoEscuro;
            buscaApps.ForeColor = Tema.Texto;
            buscaApps.SetBounds(24, y + 60, 390, 28);
            buscaApps.AccessibleName = "Buscar aplicativo ou finalidade";
            dono.Controls.Add(buscaApps);

            outLblCategoria = new Label();
            outLblCategoria.Text = "Categoria";
            outLblCategoria.ForeColor = Tema.TextoSuave;
            outLblCategoria.SetBounds(432, y + 38, 378, 20);
            dono.Controls.Add(outLblCategoria);

            filtroCategoria = new ComboBox();
            filtroCategoria.DropDownStyle = ComboBoxStyle.DropDownList;
            filtroCategoria.Font = new Font("Segoe UI", 10f);
            filtroCategoria.BackColor = Tema.FundoEscuro;
            filtroCategoria.ForeColor = Tema.Texto;
            filtroCategoria.DrawMode = DrawMode.OwnerDrawFixed;
            filtroCategoria.DrawItem += delegate(object sender, DrawItemEventArgs e)
            {
                e.DrawBackground();
                if (e.Index >= 0)
                    TextRenderer.DrawText(e.Graphics, (string)filtroCategoria.Items[e.Index],
                        filtroCategoria.Font, e.Bounds, e.ForeColor,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                e.DrawFocusRectangle();
            };
            filtroCategoria.SetBounds(432, y + 60, 378, 28);
            filtroCategoria.AccessibleName = "Filtrar categoria de aplicativos";
            filtroCategoria.Items.Add("Todas as categorias");
            filtroCategoria.Items.AddRange(Catalogo.Categorias);
            filtroCategoria.SelectedIndex = 0;
            dono.Controls.Add(filtroCategoria);
            return y + 94;
        }

        static Button Atalho(string texto, int x, int y, int largura)
        {
            var b = new Button();
            b.Text = texto;
            b.Font = new Font("Segoe UI", 9f);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Tema.Borda;
            b.BackColor = Color.FromArgb(28, 31, 38);
            b.ForeColor = Tema.Texto;
            b.SetBounds(x, y, largura, 28);
            b.Cursor = Cursors.Hand;
            return b;
        }

        void MontarItens(Panel dono)
        {
            foreach (string categoria in Catalogo.Categorias)
            {
                List<AppCatalogo> apps = Catalogo.Da(categoria);
                if (apps.Count == 0) continue;

                var titulo = new Label();
                titulo.Text = categoria.ToUpperInvariant();
                titulo.Font = new Font("Segoe UI Semibold", 8.5f);
                titulo.ForeColor = Tema.Laranja;
                titulo.TextAlign = ContentAlignment.BottomLeft;
                dono.Controls.Add(titulo);
                titulos.Add(categoria, titulo);

                foreach (AppCatalogo app in apps)
                {
                    var item = new ItemPrograma(app);
                    item.AoMudar += delegate { AtualizarResumo(); };
                    item.AoAbrirOpcoes += AbrirMenuDisco;
                    item.AoMudarDisco += delegate(ItemPrograma alterado)
                    {
                        AtualizarDica(alterado);
                        AtualizarResumo();
                    };
                    dono.Controls.Add(item);
                    AtualizarDica(item);
                    itens.Add(item);
                }
            }
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            if (rolagem != null && itens.Count > 0)
                ReorganizarLayout(false);
        }

        void ReorganizarLayout(bool resetarScroll)
        {
            int w = Math.Max(600, ClientSize.Width);
            int h = Math.Max(360, ClientSize.Height);

            int scrollY = resetarScroll ? 0 : Math.Max(0, -rolagem.AutoScrollPosition.Y);

            SuspendLayout();
            rolagem.SuspendLayout();
            painelApps.SuspendLayout();

            lblTitulo.SetBounds(MARGEM, 10, w - MARGEM * 2, 34);
            lblSub.SetBounds(MARGEM, 44, w - MARGEM * 2, 36);

            int alturaBarraBase = 58;
            int yBarraBase = h - alturaBarraBase;
            btnIniciar.SetBounds(w - MARGEM - 210, yBarraBase + 6, 210, 44);
            lblResumo.SetBounds(MARGEM, yBarraBase + 3, Math.Max(220, btnIniciar.Left - MARGEM - 16), 50);

            int alturaRolagem = Math.Max(120, yBarraBase - 84 - 6);
            rolagem.SetBounds(MARGEM, 84, w - MARGEM * 2, alturaRolagem);
            rolagem.AutoScrollPosition = Point.Empty;

            int larguraCartao = Math.Max(540, rolagem.Width - SystemInformation.VerticalScrollBarWidth - 6);

            cartaoUpdate.SetBounds(0, 0, larguraCartao, 84);
            cartaoApps.SetBounds(1, 1, larguraCartao - 2, 84);

            // Atalhos, busca e categoria acompanham a largura disponivel.
            const int ESQ = 22;
            const int GAP = 18;
            int larguraUtil = larguraCartao - 2 - ESQ * 2;
            int larguraResultado = Math.Max(100, larguraCartao - 2 - ESQ - 554);
            resultadoBusca.SetBounds(554, 90, larguraResultado, 28);

            int larguraCampo = Math.Max(220, (larguraUtil - GAP) / 2);
            lblBusca.SetBounds(ESQ, 128, larguraCampo, 20);
            buscaApps.SetBounds(ESQ, 150, larguraCampo, 28);
            int xCat = ESQ + larguraCampo + GAP;
            int larguraCat = Math.Max(200, larguraUtil - larguraCampo - GAP);
            lblCategoria.SetBounds(xCat, 128, larguraCat, 20);
            filtroCategoria.SetBounds(xCat, 150, larguraCat, 28);

            // 1 coluna em telas muito estreitas, 2 no padrao, 3 quando maximizado em tela larga.
            colunasAtuais = larguraCartao >= 1220 ? 3 : (larguraCartao >= 640 ? 2 : 1);
            int larguraColuna = (larguraUtil - GAP * (colunasAtuais - 1)) / colunasAtuais;
            var alturas = new int[colunasAtuais];
            for (int c = 0; c < colunasAtuais; c++) alturas[c] = inicioGrade;

            foreach (string categoria in Catalogo.Categorias)
            {
                Label titulo = titulos[categoria];
                var visiveis = itens.FindAll(delegate(ItemPrograma i)
                {
                    return i.App.Categoria == categoria && Corresponde(i);
                });
                titulo.Visible = visiveis.Count > 0;
                foreach (ItemPrograma item in itens)
                    if (item.App.Categoria == categoria) item.Visible = Corresponde(item);
                if (visiveis.Count == 0) continue;

                int col = 0;
                for (int c = 1; c < colunasAtuais; c++)
                    if (alturas[c] < alturas[col]) col = c;

                int x = ESQ + col * (larguraColuna + GAP);
                titulo.SetBounds(x, alturas[col], larguraColuna, 26);
                alturas[col] += 30;
                foreach (ItemPrograma item in visiveis)
                {
                    item.SetBounds(x, alturas[col], larguraColuna, ALTURA_ITEM);
                    alturas[col] += ALTURA_ITEM;
                }
                alturas[col] += 12;
            }

            int alturaGrade = inicioGrade;
            for (int c = 0; c < colunasAtuais; c++)
                if (alturas[c] > alturaGrade) alturaGrade = alturas[c];

            painelApps.SetBounds(0, 96, larguraCartao, alturaGrade + 14);
            cartaoUpgrade.SetBounds(0, painelApps.Bottom + 12, larguraCartao, 84);
            cartaoOusado.SetBounds(0, cartaoUpgrade.Bottom + 12, larguraCartao, 90);

            painelApps.ResumeLayout(true);
            rolagem.ResumeLayout(true);
            ResumeLayout(true);

            if (!resetarScroll && scrollY > 0)
                rolagem.AutoScrollPosition = new Point(0, scrollY);

            AtualizarResumo();
        }

        void MarcarRecomendados()
        {
            Marcar(delegate(ItemPrograma i) { return i.App.Recomendado; });
        }

        bool Corresponde(ItemPrograma item)
        {
            string categoria = filtroCategoria.SelectedIndex > 0 ? (string)filtroCategoria.SelectedItem : null;
            return Catalogo.Corresponde(item.App, buscaApps.Text, categoria);
        }

        void AbrirMenuIdade(Control dono)
        {
            menuOpcoes.Items.Clear();
            var cab = new ToolStripMenuItem("Marcar os jogos sem Steam para qual idade?");
            cab.Enabled = false;
            menuOpcoes.Items.Add(cab);
            menuOpcoes.Items.Add(new ToolStripSeparator());
            foreach (int faixa in ClassificacaoIndicativa.Faixas)
            {
                int anos = faixa;
                int n = itens.FindAll(delegate(ItemPrograma i) { return ServeParaIdade(i.App, anos); }).Count;
                var op = new ToolStripMenuItem(ClassificacaoIndicativa.NomeFaixa(anos) + "  ·  " + n + " jogos");
                op.Click += delegate { MarcarJogosPorIdade(anos); };
                menuOpcoes.Items.Add(op);
            }
            menuOpcoes.Items.Add(new ToolStripSeparator());
            var nota = new ToolStripMenuItem("Desmarca jogos acima da idade ou sem classificação confirmada.");
            nota.Enabled = false;
            menuOpcoes.Items.Add(nota);
            menuOpcoes.Show(dono, new Point(0, dono.Height + 2));
        }

        static bool ServeParaIdade(AppCatalogo app, int anos)
        {
            int? idade = ClassificacaoIndicativa.Idade(app);
            return idade.HasValue && idade.Value <= anos && !app.PelaSteam;
        }

        // Um clique: marca todos os jogos sem Steam permitidos para a idade. Os
        // da Steam continuam a escolha do tecnico, desde que caibam na idade.
        void MarcarJogosPorIdade(int anos)
        {
            foreach (ItemPrograma i in itens)
            {
                if (ClassificacaoIndicativa.De(i.App) == null) continue;
                int? idade = ClassificacaoIndicativa.Idade(i.App);
                if (ServeParaIdade(i.App, anos)) i.DefinirSemAvisar(true);
                else if (anos < 18 && (!idade.HasValue || idade.Value > anos)) i.DefinirSemAvisar(false);
            }
            if (!cartaoApps.Marcado) cartaoApps.Marcado = true;
            AtualizarResumo();
        }

        void MarcarVisiveis(bool marcado)
        {
            foreach (ItemPrograma item in itens)
                if (Corresponde(item)) item.DefinirSemAvisar(marcado);
            AtualizarResumo();
        }

        void Marcar(Predicate<ItemPrograma> regra)
        {
            foreach (ItemPrograma i in itens) i.DefinirSemAvisar(regra(i));
            if (!cartaoApps.Marcado) cartaoApps.Marcado = true;
            AtualizarResumo();
        }

        // Desmarcar a etapa 2 apaga a lista inteira em vez de esconde-la: o
        // tecnico continua vendo o que deixou de fora.
        void AlternarLista()
        {
            foreach (Control c in painelApps.Controls)
            {
                if (c == cartaoApps) continue;
                c.Enabled = cartaoApps.Marcado;
            }
            painelApps.Invalidate();
            AtualizarResumo();
        }

        int Escolhidos
        {
            get
            {
                if (!cartaoApps.Marcado) return 0;
                int n = 0;
                foreach (ItemPrograma i in itens) if (i.Marcado) n++;
                return n;
            }
        }

        void AtualizarResumo()
        {
            if (resultadoBusca != null)
            {
                int visiveis = itens.FindAll(Corresponde).Count;
                resultadoBusca.Text = string.Format("{0} de {1} aplicativos · {2} selecionados",
                    visiveis, Catalogo.Apps.Length, Escolhidos);
                if (resultadoBusca.Width < 260)
                    resultadoBusca.Text = string.Format("{0} apps · {1} marcados", visiveis, Escolhidos);
                if (visiveis == 0) resultadoBusca.Text = "Nenhum resultado · " + Escolhidos + " selecionados";
            }
            var partes = new List<string>();
            if (cartaoUpdate.Marcado) partes.Add("Windows Update completo");
            int n = Escolhidos;
            if (n > 0)
            {
                int outrosDiscos = ContarDiscosPersonalizados();
                string txtApps = n == 1 ? "1 programa" : n + " programas";
                if (outrosDiscos > 0)
                    txtApps += string.Format(" ({0} em outro disco)", outrosDiscos);
                partes.Add(txtApps);
            }
            if (cartaoUpgrade.Marcado) partes.Add("atualização geral");

            string fim = cartaoOusado.Marcado
                ? "   Ao fim: desempenho máximo + monitor desliga em " + Energia.MINUTOS_MONITOR_OUSADO + " min."
                : "   Ao fim: plano Equilibrado (padrão).";

            if (partes.Count == 0)
            {
                lblResumo.Text = "Nada marcado — escolha pelo menos uma etapa acima.";
                lblResumo.ForeColor = Tema.LaranjaClaro;
                btnIniciar.Enabled = false;
                btnIniciar.BackColor = Color.FromArgb(64, 52, 38);
                btnIniciar.ForeColor = Tema.TextoSuave;
                return;
            }
            lblResumo.Text = "Vai executar: " + string.Join("  ·  ", partes.ToArray()) + "." +
                Environment.NewLine + fim;
            lblResumo.ForeColor = Tema.TextoSuave;
            btnIniciar.Enabled = true;
            btnIniciar.BackColor = Tema.Laranja;
            btnIniciar.ForeColor = Color.FromArgb(24, 16, 6);
        }

        // Grava as escolhas no estado — e delas que a retomada depois de cada
        // reinicializacao vai saber o que ainda falta fazer.
        public void Aplicar(Estado e)
        {
            e.FazerWindowsUpdate = cartaoUpdate.Marcado;
            e.FazerInstalacao = cartaoApps.Marcado;
            e.FazerAtualizacaoGeral = cartaoUpgrade.Marcado;
            e.ModoOusado = cartaoOusado.Marcado;
            e.Escolhidos = new List<string>();
            e.DiscosApps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (ItemPrograma i in itens)
                e.DefinirDisco(i.App.Chave, i.Disco);
            if (cartaoApps.Marcado)
                foreach (ItemPrograma i in itens)
                    if (i.Marcado) e.Escolhidos.Add(i.App.Chave);
            e.Configurado = true;
        }

        // Reabre a tela com o que ja tinha sido escolhido (o caso do "Refazer").
        public void Carregar(Estado e)
        {
            if (!e.Configurado) return;
            cartaoUpdate.Marcado = e.FazerWindowsUpdate;
            cartaoUpgrade.Marcado = e.FazerAtualizacaoGeral;
            cartaoOusado.Marcado = e.ModoOusado;
            foreach (ItemPrograma i in itens)
            {
                i.DefinirSemAvisar(e.Escolhidos.Contains(i.App.Chave));
                i.DefinirDiscoSemAvisar(e.ObterDisco(i.App.Chave));
                AtualizarDica(i);
            }
            cartaoApps.Marcado = e.FazerInstalacao;
            AlternarLista();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                dicas.Dispose();
                menuOpcoes.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
