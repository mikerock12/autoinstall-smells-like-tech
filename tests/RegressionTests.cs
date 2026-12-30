using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using AutoInstall;
using WUApiLib;

class RegressionTests
{
    // Host fora da area visivel para renderizar os controles nativos de WinForms
    // com handles reais, sem ativar uma janela sobre o trabalho do usuario.
    class JanelaTeste : Form
    {
        protected override bool ShowWithoutActivation { get { return true; } }
    }
    static int verificacoes;
    static void Conferir(bool condicao, string descricao)
    {
        if (!condicao) throw new Exception(descricao);
        verificacoes++;
    }
    static void EsperarExcecao<T>(Action acao) where T : Exception
    {
        try { acao(); } catch (T) { verificacoes++; return; }
        throw new Exception("Esperava " + typeof(T).Name);
    }
    class Cenario
    {
        public int Segundos, Abortos, Avisos;
        public readonly List<string> MensagensStatus = new List<string>();
        public readonly List<string> MensagensLog = new List<string>();
        public string Operacao = "Operação";
        public int Fim = 3;
        public int Limite = 10;
        public int Graca = 4;
        public bool ConfirmaAborto = true;
        public bool PodeAbortar = true;
        public ControleExecucao Controle = new ControleExecucao();
        public Func<string> Progresso;
        public Action AoEsperar;
        public void Rodar()
        {
            EsperaWindowsUpdate.Aguardar(() => Segundos >= Fim, Progresso,
                PodeAbortar ? (Action)delegate { Abortos++; if (ConfirmaAborto) Fim = Segundos + 2; } : null,
                Controle, TimeSpan.FromSeconds(Limite), TimeSpan.FromSeconds(Graca),
                delegate(string mensagem) { Avisos++; MensagensStatus.Add(mensagem); }, () => TimeSpan.FromSeconds(Segundos),
                delegate { Segundos++; if (AoEsperar != null) AoEsperar();
                    if (Segundos > 10000) throw new Exception("Espera sem limite no teste"); }, MensagensLog.Add, Operacao);
        }
    }
    static void TestarEspera()
    {
        var semCallback = new Cenario();
        semCallback.Rodar();
        Conferir(semCallback.Segundos == 3 && semCallback.Abortos == 0,
            "Conclusao deve funcionar sem qualquer callback");

        var buscaTravada = new Cenario { Fim = int.MaxValue };
        EsperarExcecao<TimeoutException>(buscaTravada.Rodar);
        Conferir(buscaTravada.Abortos == 1 && buscaTravada.Segundos == 12,
            "Timeout so libera nova tentativa depois de confirmar o aborto");

        var semConfirmacao = new Cenario { Fim = int.MaxValue, ConfirmaAborto = false };
        EsperarExcecao<WindowsUpdateEmAndamentoException>(semConfirmacao.Rodar);
        Conferir(semConfirmacao.Abortos == 1 && semConfirmacao.Segundos == 14,
            "Cancelamento sem resposta deve bloquear sobreposicao de operacoes");

        var parada = new Cenario { Fim = 100 };
        parada.AoEsperar = delegate { if (parada.Segundos == 2) parada.Controle.Parar(); };
        EsperarExcecao<OperationCanceledException>(parada.Rodar);
        Conferir(parada.Segundos == 4 && parada.Abortos == 1, "Parar deve cancelar a busca em andamento");

        var baixando = new Cenario { Fim = 40 };
        baixando.Progresso = () => (baixando.Segundos / 3).ToString();
        baixando.Rodar();
        Conferir(baixando.Abortos == 0 && baixando.Segundos > baixando.Limite,
            "Bytes avancando devem renovar o prazo mesmo sem mudar a porcentagem");

        var parouDownload = new Cenario { Fim = 100 };
        parouDownload.Progresso = () => Math.Min(parouDownload.Segundos, 20).ToString();
        EsperarExcecao<TimeoutException>(parouDownload.Rodar);
        Conferir(parouDownload.Segundos == 32, "Prazo deve contar da ultima mudanca, nao do inicio");

        var instalando = new Cenario { Fim = 3700, PodeAbortar = false, Limite = 0 };
        instalando.Controle.Parar();
        instalando.Rodar();
        Conferir(instalando.Abortos == 0 && instalando.Segundos == 3700 && instalando.Avisos > 0,
            "Instalacao lenta deve aguardar com heartbeat e nunca ser abortada");

        // Reproduz a imagem: instalacao longa, percentual parado por minutos,
        // depois avancando. A espera nao deve ser apresentada como erro.
        var imagem = new Cenario { Fim = 670, PodeAbortar = false, Limite = 0, Operacao = "Instalação" };
        imagem.Progresso = () => imagem.Segundos < 570 ? "item:62:100" : "item:80:100";
        imagem.Rodar();
        Conferir(imagem.MensagensStatus.Count > 10 && imagem.MensagensStatus.All(m =>
            m.StartsWith("Instalação em andamento") && !m.Contains("sem mudança") && !m.Contains("falhou")),
            "Espera normal deve informar instalacao em andamento mesmo com percentual parado");
        Conferir(imagem.MensagensLog.Count == 0, "Heartbeats de instalacao nao devem inundar o log");

        var cancelamentoLento = new Cenario { Fim = int.MaxValue, Limite = 30, Graca = 61, ConfirmaAborto = false };
        EsperarExcecao<WindowsUpdateEmAndamentoException>(cancelamentoLento.Rodar);
        Conferir(cancelamentoLento.MensagensLog.Count == 1 && cancelamentoLento.MensagensLog[0].Contains("cancelando"),
            "Timeout verdadeiro deve continuar registrado no log");
        Conferir(cancelamentoLento.MensagensStatus.Last().Contains("cancelando") &&
            cancelamentoLento.MensagensStatus.All(m => !m.Contains("em andamento")),
            "Heartbeat nao deve sobrescrever o aviso de cancelamento pendente");

        foreach (Type tipo in new[] { typeof(AtualizadorWindows.CallbackFim),
            typeof(AtualizadorWindows.CallbackDownload), typeof(AtualizadorWindows.CallbackInstalacao) })
            Conferir(Marshal.IsTypeVisibleFromCom(tipo), "Callback deve estar visivel para COM: " + tipo.Name);
    }
    static void TestarProgressoInstalacao()
    {
        var busca = new ResultadoBusca();
        for (int i = 0; i < 35; i++) busca.Itens.Add(new ItemUpdate { Titulo = "Atualização " + i });
        var indices = Enumerable.Range(0, 20).Concat(Enumerable.Range(30, 5)).ToList();
        int geral = -1, posicao = -1, pctItem = -1;
        string titulo = null;
        Action<int, int, int, string> receber = delegate(int pct, int idx, int item, string nome)
        { geral = pct; posicao = idx; pctItem = item; titulo = nome; };
        AtualizadorWindows.NotificarProgressoInstalacao(busca, indices, 0, 25, 21, 62, 100, receber);
        Conferir(geral == 62 && posicao == 22 && titulo == "Atualização 31" && pctItem == 100,
            "35 encontrados e 25 baixados: posicao na fila baixada deve corresponder ao titulo original");
        AtualizadorWindows.NotificarProgressoInstalacao(busca, new List<int> { 34 }, 24, 25, 0, 100, 100, receber);
        Conferir(geral == 100 && posicao == 25 && titulo == "Atualização 34",
            "Ultima exclusiva deve fechar em 25 de 25 e 100 por cento");
        AtualizadorWindows.NotificarProgressoInstalacao(busca, indices, 0, 25, 25, 100, 100, receber);
        Conferir(posicao == 25 && geral == 100, "Indice final do agente nao pode exceder o total da fila");
    }
    static T Campo<T>(object objeto, string nome)
    {
        return (T)objeto.GetType().GetField(nome, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(objeto);
    }
    static void TestarJogosGratuitos()
    {
        foreach (string c in new[] { Catalogo.JOGOS_LOW, Catalogo.JOGOS_MEDIUM, Catalogo.JOGOS_HIGH })
        {
            var jogos = Catalogo.Da(c);
            Conferir(jogos.Count == 10 && jogos.All(a => !a.Recomendado && a.Metodos.Length == 1), "Faixa deve ter dez jogos opcionais: " + c);
            Conferir(Array.IndexOf(Catalogo.Categorias, c) > Array.IndexOf(Catalogo.Categorias, Catalogo.JOGOS),
                "O cliente Steam escolhido pelo tecnico deve ser instalado antes dos jogos");
        }
        var pelaSteam = Catalogo.Apps.Where(a => a.PelaSteam).ToList();
        Conferir(pelaSteam.Count == 24 && pelaSteam.All(a => a.Metodos[0].Alvo.All(char.IsDigit) && a.Vias == "Steam") &&
            pelaSteam.Select(a => a.Metodos[0].Alvo).Distinct().Count() == 24, "Jogos da Steam precisam de appid numerico e unico");
        Conferir(!Catalogo.Achar("steam").PelaSteam, "O cliente Steam vem do winget");
        Conferir(Catalogo.Apps.Count(a => Catalogo.Corresponde(a, "jogos gratuitos high", null)) == 0 && Catalogo.Apps.Count(a => Catalogo.Corresponde(a, "jogos gratuitos", null)) == 30, "Busca por jogos gratuitos");

        string raiz = Path.Combine(Path.GetTempPath(), "slt-steam-" + Guid.NewGuid().ToString("N"));
        try
        {
            string outra = Path.Combine(raiz, "Outra");
            Directory.CreateDirectory(Path.Combine(raiz, "steamapps"));
            Directory.CreateDirectory(Path.Combine(outra, "steamapps"));
            File.WriteAllText(Path.Combine(raiz, @"steamapps\libraryfolders.vdf"),
                "\"libraryfolders\" { \"0\" { \"path\" \"" + raiz.Replace(@"\", @"\\") + "\" } \"1\" { \"path\"\t\t\"" + outra.Replace(@"\", @"\\") + "\" } }");
            Conferir(JogosSteam.Bibliotecas(raiz).SequenceEqual(new[] { raiz, outra }), "Bibliotecas da Steam em outros discos, sem repetir");
            string acf = Path.Combine(outra, @"steamapps\appmanifest_730.acf");
            File.WriteAllText(acf, "\"AppState\" { \"appid\" \"730\" \"StateFlags\" \"1026\" }");
            Conferir(!JogosSteam.Instalado(raiz, "730"), "Download em andamento nao e jogo instalado");
            File.WriteAllText(acf, "\"AppState\" { \"appid\" \"730\" \"StateFlags\" \"4\" }");
            Conferir(JogosSteam.Instalado(raiz, "730") && !JogosSteam.Instalado(raiz, "73") && !JogosSteam.Instalado(null, "730"),
                "Jogo completo em outra biblioteca deve ser reconhecido");
            foreach (var jogo in pelaSteam)
                Conferir(File.ReadAllText(ClienteJogos.De(jogo).CriarAtalho(Path.Combine(raiz, "Atalhos"), jogo.Nome, jogo.Metodos[0].Alvo))
                    .Contains("URL=steam://install/" + jogo.Metodos[0].Alvo + Environment.NewLine), "Atalho da Steam: " + jogo.Nome);
            Conferir(Directory.GetFiles(Path.Combine(raiz, "Atalhos"), "*.url").Length == 24, "Um atalho por jogo, sem colisao de nomes");
        }
        finally { try { Directory.Delete(raiz, true); } catch { } }

        var item = new ItemPrograma(Catalogo.Achar("cs2"));
        item.Disco = "D";
        Conferir(item.Disco == "C", "Disco de jogo da Steam e escolhido na propria Steam");
        item.Dispose();
        var e = new Estado { FazerInstalacao = true, Escolhidos = new List<string> { "cs2" } };
        e.Apps.Add(new AppInstalado { Nome = "Counter-Strike 2", Id = "cs2", Disco = "C", Status = ClienteJogos.De(Catalogo.Achar("cs2")).Status });
        var rel = (string)typeof(TelaFinal).GetMethod("MontarRelatorio", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { e });
        Conferir(rel.Contains("Para terminar os jogos com atalho") && rel.Contains("Counter-Strike 2 (classificação 18 anos) — atalho") &&
            !rel.Contains("— instalado"), "Relatorio deve dizer que falta confirmar e a idade");

        var todosJogos = Catalogo.Apps.Where(a => a.Categoria == Catalogo.JOGOS_SEM_STEAM || a.Categoria == Catalogo.JOGOS_LOW ||
            a.Categoria == Catalogo.JOGOS_MEDIUM || a.Categoria == Catalogo.JOGOS_HIGH).ToList();
        Conferir(todosJogos.Count == 48 && Catalogo.Da(Catalogo.JOGOS_SEM_STEAM).Count == 18 &&
            Catalogo.Da(Catalogo.JOGOS_SEM_STEAM).All(a => !a.PelaSteam && !a.Recomendado), "48 jogos, 18 populares sem Steam");
        foreach (var a in Catalogo.Apps)
            Conferir((ClassificacaoIndicativa.De(a) != null) == todosJogos.Contains(a), "Classificacao em todo jogo e so em jogos: " + a.Chave);
        Conferir(todosJogos.All(a => { var i = ClassificacaoIndicativa.Idade(a); return !i.HasValue || ClassificacaoIndicativa.Faixas.Contains(i.Value); }), "Faixas da classificacao indicativa");
        Conferir(ClassificacaoIndicativa.Idade(Catalogo.Achar("supertux")) == 0 && !ClassificacaoIndicativa.Idade(Catalogo.Achar("osu")).HasValue &&
            ClassificacaoIndicativa.Texto(Catalogo.Achar("roblox")) == "classificação 16 anos", "Leitura da classificacao");
        Conferir(Catalogo.Corresponde(Catalogo.Achar("roblox"), "16 anos", null), "Busca pela idade");
        Conferir(!Catalogo.Achar("roblox").PorCliente && Catalogo.Achar("roblox").Metodos[0].NomeInstalado != null, "Roblox usa o instalador oficial, conferido no registro");
        Conferir(todosJogos.Where(a => a.PorCliente).All(a => Catalogo.Achar(ClienteJogos.De(a).Chave).Categoria == Catalogo.JOGOS), "Todo cliente de jogos existe no catalogo");
        Conferir(ClienteJogos.ArgumentosBlueStacks("bst.feature=1\nbst.instance.Tiramisu64.adb_port=\"5555\"\n", "a.b") ==
            "--instance Tiramisu64 --cmd installApp --package \"a.b\" --store \"com.android.vending\"", "Instancia do BlueStacks lida da configuracao");
        Conferir(todosJogos.Where(ClienteJogos.BaixaAoAbrir).Select(a => a.Chave).OrderBy(c => c).SequenceEqual(new[] { "lol", "minecraft", "valorant", "warframe" }),
            "Jogos que terminam de baixar ao abrir");
        Conferir(ClienteJogos.ArgumentosBlueStacks("", "a.b").StartsWith("--cmd installApp"), "BlueStacks sem configuracao");

        using (var tela = new TelaSelecao())
        {
            tela.Size = new Size(1000, 700);
            var marcar = typeof(TelaSelecao).GetMethod("MarcarJogosPorIdade", BindingFlags.NonPublic | BindingFlags.Instance);
            var lista = Campo<List<ItemPrograma>>(tela, "itens");
            Func<string, ItemPrograma> it = k => lista.First(i => i.App.Chave == k);
            it("tf2").DefinirSemAvisar(true); it("trackmania").DefinirSemAvisar(true); it("osu").DefinirSemAvisar(true);
            int programas = lista.Count(i => i.Marcado && ClassificacaoIndicativa.De(i.App) == null);
            marcar.Invoke(tela, new object[] { 10 });
            Conferir(lista.Where(i => i.Marcado && ClassificacaoIndicativa.De(i.App) != null).All(i => ClassificacaoIndicativa.Idade(i.App) <= 10), "Nada acima da idade fica marcado");
            Conferir(it("jetpackjoyride").Marcado && it("supertux").Marcado && !it("roblox").Marcado && !it("osu").Marcado && !it("tf2").Marcado, "Selecao de jogos ate 10 anos");
            Conferir(it("trackmania").Marcado && lista.Count(i => i.Marcado && ClassificacaoIndicativa.De(i.App) == null) == programas, "Escolha da Steam dentro da idade e programas sao preservados");
            marcar.Invoke(tela, new object[] { 16 });
            Conferir(it("roblox").Marcado && it("freefire").Marcado && !it("brawlstars").Marcado, "Selecao ate 16 anos");
        }
    }
    static void TestarEscolhaAsset()
    {
        string json = "{\"tag_name\":\"v0.57.1\",\"prerelease\":false,\"assets\":[" +
            "{\"name\":\"tracedraw-0.57.1-windows-x86-setup.exe\",\"size\":1,\"digest\":\"sha256:aa\",\"browser_download_url\":\"https://github.com/tracedraw/tracedraw/releases/download/v0.57.1/tracedraw-0.57.1-windows-x86-setup.exe\"}," +
            "{\"name\":\"tracedraw-0.57.1-windows-x86_64-setup.exe\",\"size\":44437391,\"digest\":\"sha256:D20BB3\",\"browser_download_url\":\"https://github.com/tracedraw/tracedraw/releases/download/v0.57.1/tracedraw-0.57.1-windows-x86_64-setup.exe\"}]}";
        var tracedraw = Catalogo.Achar("tracedraw").Metodos[0];
        var a = InstaladorApps.EscolherAsset(json, tracedraw.Padrao);
        Conferir(a != null && a.Nome == "tracedraw-0.57.1-windows-x86_64-setup.exe" && a.Sha256 == "d20bb3" && a.Tag == "v0.57.1" && a.Tamanho == 44437391,
            "Release GitHub deve escolher o setup x86_64 e ler o SHA-256");
        Conferir(InstaladorApps.EscolherAsset(json.Replace("\"prerelease\":false", "\"prerelease\":true"), tracedraw.Padrao) == null,
            "Pre-release nao deve ser instalada");
        Conferir(InstaladorApps.EscolherAsset(json.Replace(",\"digest\":\"sha256:D20BB3\"", ""), tracedraw.Padrao).Sha256 == null,
            "Asset sem digest deve ficar sem SHA-256 (instalacao recusada)");
        Conferir(InstaladorApps.EscolherAsset(json.Replace("https://github.com/tracedraw/tracedraw/releases/download/v0.57.1/tracedraw-0.57.1-windows-x86_64", "https://exemplo.invalid/x"), tracedraw.Padrao) == null,
            "Download fora do GitHub deve ser recusado");
        string fig = "{\"tag_name\":\"v0.19.0\",\"prerelease\":false,\"assets\":[{\"name\":\"figcraft-0.19.0-windows-arm64.msi\",\"browser_download_url\":\"https://github.com/a\"},{\"name\":\"figcraft-0.19.0-windows-x64-symbols.zip\",\"browser_download_url\":\"https://github.com/b\"},{\"name\":\"figcraft-0.19.0-windows-x64.msi\",\"digest\":\"sha256:ff\",\"browser_download_url\":\"https://github.com/c\"}]}";
        var f = InstaladorApps.EscolherAsset(fig, Catalogo.Achar("figcraft").Metodos[0].Padrao);
        Conferir(f != null && f.Nome == "figcraft-0.19.0-windows-x64.msi", "FigCraft deve usar o MSI x64");
        Conferir(Catalogo.Achar("figcraft").Vias == "release oficial no GitHub", "Rotulo da via GitHub");
        Conferir(InstaladorApps.VersaoNoRegistro("Programa SLT inexistente 7f3c") == null, "Registro sem o programa deve dar null");
    }
    static void TestarIconesEDiscos()
    {
        var hashes = new HashSet<string>();
        foreach (AppCatalogo app in Catalogo.Apps)
        {
            Bitmap bmp = IconesApps.Obter(app.Chave);
            Conferir(bmp != null && bmp.Width == IconesApps.TAMANHO && bmp.Height == IconesApps.TAMANHO,
                "App deve ter icone 28x28: " + app.Chave);
            int visiveis = 0;
            int soma = 17;
            for (int y = 0; y < bmp.Height; y += 2)
                for (int x = 0; x < bmp.Width; x += 2)
                {
                    Color c = bmp.GetPixel(x, y);
                    if (c.A > 20) visiveis++;
                    soma = unchecked(soma * 31 + c.ToArgb());
                }
            Conferir(visiveis > 30, "Icone nao pode estar em branco: " + app.Chave);
            hashes.Add(app.Chave + ":" + soma);
        }
        var amostra = new string[] { "chrome", "firefox", "vscode", "vlc", "steam", "whatsapp", "tracedraw", "photocraft", "blender", "chatgpt", "claude" };
        var assinaturas = new HashSet<int>();
        foreach (string chave in amostra)
        {
            Bitmap bmp = IconesApps.Obter(chave);
            int h = 17;
            for (int y = 0; y < bmp.Height; y += 2)
                for (int x = 0; x < bmp.Width; x += 2)
                    h = unchecked(h * 31 + bmp.GetPixel(x, y).ToArgb());
            assinaturas.Add(h);
        }
        Conferir(assinaturas.Count == amostra.Length, "Icones de aplicativos distintos devem ter visual proprio");

        var discos = DiscosInstalacao.Listar();
        Conferir(discos.Count >= 1 && discos[0].Letra == "C" && discos[0].Padrao,
            "Lista de discos deve trazer C: como primeira opcao e padrao");
        Conferir(InstaladorApps.NormalizarDisco(null) == "C" && InstaladorApps.NormalizarDisco("d:") == "D" && InstaladorApps.NormalizarDisco("9") == "C",
            "Normalizacao da letra do disco deve cair em C para valores invalidos");
        Conferir(InstaladorApps.PastaDestinoNoDisco(Catalogo.Achar("steam"), "C") == null,
            "Disco padrao C: nao deve forcar pasta personalizada");
        Conferir(InstaladorApps.PastaDestinoNoDisco(Catalogo.Achar("steam"), "d") == @"D:\Program Files\Steam",
            "Disco secundario deve apontar para Program Files no disco escolhido");
        Conferir(InstaladorApps.ArgumentosInstaladorComDisco(".msi", "ALLUSERS=1", @"D:\Program Files\FigCraft").Contains("INSTALLDIR=\"D:\\Program Files\\FigCraft\""),
            "MSI deve receber INSTALLDIR no disco escolhido");
        Conferir(InstaladorApps.ArgumentosInstaladorComDisco(".exe", "/VERYSILENT /NORESTART", @"D:\Program Files\TraceDraw").Contains("/DIR=\"D:\\Program Files\\TraceDraw\""),
            "Inno Setup deve receber /DIR no disco escolhido");
        Conferir(InstaladorApps.ArgumentosInstaladorComDisco(".exe", "/S", @"D:\Program Files\Mozilla Firefox") == @"/S /D=D:\Program Files\Mozilla Firefox",
            "NSIS deve receber /D= sem aspas ao final dos argumentos");

        var est = new Estado();
        Conferir(est.ObterDisco("steam") == "C", "Disco padrao no estado deve ser C");
        est.DefinirDisco("steam", "d");
        Conferir(est.ObterDisco("steam") == "D" && est.DiscosApps.Count == 1, "Definir disco diferente de C deve persistir no estado");
        est.DefinirDisco("steam", "C");
        Conferir(est.ObterDisco("steam") == "C" && est.DiscosApps.Count == 0, "Voltar para C deve limpar entrada redundante");
    }

    static void TestarJanelaEPersistencia()
    {
        string temp = Path.Combine(Path.GetTempPath(), "slt-janela-test-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var salvo = new JanelaEstado { X = 140, Y = 90, Largura = 1040, Altura = 720, Maximizado = true };
            Conferir(JanelaConfig.SalvarEm(temp, salvo), "Deve salvar estado da janela em disco");
            JanelaEstado lido = JanelaConfig.CarregarDe(temp);
            Conferir(lido != null && lido.X == 140 && lido.Y == 90 && lido.Largura == 1040 && lido.Altura == 720 && lido.Maximizado,
                "Deve restaurar posicao, tamanho e estado maximizado salvos");
        }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }

        var minimo = new Size(760, 520);
        Rectangle[] telaPequena = new Rectangle[] { new Rectangle(0, 0, 1024, 600) };
        Rectangle inicialPeq = JanelaConfig.AjustarParaTelas(null, minimo, telaPequena, new Point(100, 100));
        Conferir(inicialPeq.Width <= 1024 && inicialPeq.Height <= 600 && inicialPeq.X >= 0 && inicialPeq.Y >= 0,
            "Janela inicial deve se ajustar automaticamente a telas pequenas");

        var foraDaTela = new JanelaEstado { X = 3200, Y = 1800, Largura = 960, Altura = 680, Maximizado = false };
        Rectangle recuperado = JanelaConfig.AjustarParaTelas(foraDaTela, minimo, new Rectangle[] { new Rectangle(0, 0, 1920, 1040) }, new Point(50, 50));
        Conferir(recuperado.X >= 0 && recuperado.Right <= 1920 && recuperado.Y >= 0 && recuperado.Bottom <= 1040,
            "Janela salva em monitor desconectado deve voltar para a area visivel");

        var cantoEsq = new JanelaEstado { X = 0, Y = 0, Largura = 820, Altura = 860, Maximizado = false };
        Rectangle mantido = JanelaConfig.AjustarParaTelas(cantoEsq, minimo, new Rectangle[] { new Rectangle(0, 0, 1920, 1040) }, new Point(50, 50));
        Conferir(mantido == new Rectangle(0, 0, 820, 860),
            "Janela restaurada em parte especifica da tela deve abrir exatamente onde foi fechada");

        var tam = new Size(1000, 700);
        Conferir(RedimensionamentoJanela.DetectarBorda(tam, new Point(2, 2), false) == DirecaoRedimensionar.TopoEsquerda, "Canto superior esquerdo");
        Conferir(RedimensionamentoJanela.DetectarBorda(tam, new Point(998, 2), false) == DirecaoRedimensionar.TopoDireita, "Canto superior direito");
        Conferir(RedimensionamentoJanela.DetectarBorda(tam, new Point(2, 698), false) == DirecaoRedimensionar.BaseEsquerda, "Canto inferior esquerdo");
        Conferir(RedimensionamentoJanela.DetectarBorda(tam, new Point(998, 698), false) == DirecaoRedimensionar.BaseDireita, "Canto inferior direito");
        Conferir(RedimensionamentoJanela.DetectarBorda(tam, new Point(980, 18), false) == DirecaoRedimensionar.Nenhuma, "Area do botao fechar nao deve virar resize");
        Conferir(RedimensionamentoJanela.DetectarBorda(tam, new Point(998, 698), true) == DirecaoRedimensionar.Nenhuma, "Maximizado nao deve detectar borda de resize");

        Rectangle encolhido = RedimensionamentoJanela.CalcularNovosLimites(
            new Rectangle(100, 100, 900, 600), new Point(500, 500), DirecaoRedimensionar.TopoEsquerda, minimo);
        Conferir(encolhido.Width == minimo.Width && encolhido.Height == minimo.Height && encolhido.Right == 1000 && encolhido.Bottom == 700,
            "Redimensionar pelo canto superior esquerdo deve respeitar o tamanho minimo sem mover o canto oposto");

        using (var form = new MainForm(false, true))
        {
            form.ShowInTaskbar = false;
            form.Opacity = 0;
            form.Bounds = new Rectangle(80, 60, 960, 640);
            form.Show();
            Application.DoEvents();
            Conferir(form.FormBorderStyle == FormBorderStyle.None && form.Cabecalho != null && !form.Cabecalho.Maximizado,
                "Janela principal deve usar cabecalho padronizado proprio");
            Rectangle antes = form.Bounds;
            form.AlternarMaximizar();
            Application.DoEvents();
            Conferir(form.WindowState == FormWindowState.Maximized && form.Cabecalho.Maximizado,
                "Maximizar deve expandir a janela e atualizar o botao do cabecalho");
            Rectangle work = Screen.FromControl(form).WorkingArea;
            Conferir(form.ClientSize.Height <= work.Height && form.ClientSize.Width <= work.Width,
                "Janela maximizada nao deve invadir a barra de tarefas");
            form.AlternarMaximizar();
            Application.DoEvents();
            Conferir(form.WindowState == FormWindowState.Normal && !form.Cabecalho.Maximizado && form.Bounds == antes,
                "Restaurar deve devolver exatamente a posicao e o tamanho anteriores sem drift");
            form.Close();
        }
    }

    static void GerarCapturasDocumentacao()
    {
        string docs = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "docs"));
        if (!Directory.Exists(docs)) return;
        using (var form = new MainForm(false, true))
        {
            form.ShowInTaskbar = false;
            form.Opacity = 0;
            form.Bounds = new Rectangle(-20000, -20000, 1040, 720);
            form.Show();
            Application.DoEvents();
            var tela = Campo<TelaSelecao>(form, "telaSelecao");
            var itens = Campo<List<ItemPrograma>>(tela, "itens");
            var steam = itens.First(i => i.App.Chave == "steam");
            steam.Marcado = true;
            steam.Disco = "D";
            Application.DoEvents();
            using (var bmp = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                bmp.Save(Path.Combine(docs, "tela-1-escolha.png"));
            }
            var rolagem = Campo<PainelRolagem>(tela, "rolagem");
            int ySteam = Math.Max(0, steam.Top - 80);
            rolagem.AutoScrollPosition = new Point(0, ySteam);
            Application.DoEvents();
            using (var bmp = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                bmp.Save(Path.Combine(docs, "tela-2-catalogo.png"));
            }
            Campo<TextBox>(tela, "buscaApps").Text = "jogos";
            form.Size = new Size(1440, 1000);
            Application.DoEvents();
            Campo<Panel>(tela, "rolagem").AutoScrollPosition = new Point(0, 250);
            Application.DoEvents();
            using (var bmp = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                bmp.Save(Path.Combine(docs, "tela-6-jogos.png"));
            }
            form.Close();
        }
    }

    static void TestarCatalogoETela()
    {
        Conferir(Catalogo.Apps.Select(a => a.Chave).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Catalogo.Apps.Length,
            "Chaves de aplicativos devem ser unicas");
        Conferir(Catalogo.Categorias.Distinct().Count() == Catalogo.Categorias.Length, "Categorias duplicadas");
        Conferir(Catalogo.Apps.All(a => Catalogo.Categorias.Contains(a.Categoria) && a.Metodos.Length > 0),
            "Todos os aplicativos precisam de categoria e metodo");
        Conferir(Catalogo.Categorias.All(c => Catalogo.Da(c).Count > 0), "Categorias vazias");
        Conferir(Catalogo.Corresponde(Catalogo.Achar("nvda"), "deficiencia", null), "Busca deve ignorar acentos");
        Conferir(!Catalogo.Corresponde(Catalogo.Achar("steam"), "steam", Catalogo.ESTUDOS), "Filtro de categoria");
        var antigos = "chrome firefox brave 7zip winrar notepadpp office365 libreoffice acrobat vscode git node python innosetup terminal pwsh paintnet gimp inkscape irfanview vlc klite obs shotcut handbrake malwarebytes adwcleaner bitdefender bitwarden chatgpt claude ollama lmstudio powertoys everything rufus".Split(' ');
        Conferir(antigos.All(c => Catalogo.Achar(c) != null), "Preservar todas as chaves da versao anterior");
        Conferir(Catalogo.Apps.Where(a => a.Recomendado).Select(a => a.Chave).OrderBy(x => x).SequenceEqual(new[] { "chrome", "7zip", "office365", "acrobat", "whatsapp", "telegram", "vlc", "klite" }.OrderBy(x => x)), "Recomendados devem ser exatamente os oito apps definidos");
        Conferir(Catalogo.Achar("klite").Metodos[0].Alvo == "CodecGuide.K-LiteCodecPack.Mega", "K-Lite deve instalar a edicao Mega");
        var craftWinget = "artcraft:ArtCraft.ArtCraft craftanything:ArtCraft.CraftAnything photocraft:ArtCraft.PhotoCraft lightcraft:ArtCraft.LightCraft vectorcraft:ArtCraft.VectorCraft designcraft:ArtCraft.DesignCraft wordcraft:ArtCraft.WordCraft gridcraft:ArtCraft.GridCraft deckcraft:ArtCraft.DeckCraft pdfcraft:ArtCraft.PdfCraft filmcraft:ArtCraft.FilmCraft effectcraft:ArtCraft.EffectCraft soundcraft:ArtCraft.SoundCraft cadcraft:ArtCraft.CadCraft materialcraft:ArtCraft.MaterialCraft texturecraft:ArtCraft.TextureCraft".Split(' ');
        Conferir(craftWinget.All(p => { var a = Catalogo.Achar(p.Split(':')[0]); return a != null && !a.Recomendado && a.Metodos[0].Via == Via.Winget && a.Metodos[0].Alvo == p.Split(':')[1]; }),
            "Pacote Craft da ArtCraft disponivel no winget deve usar os IDs oficiais");
        var porGitHub = new[] { "tracedraw:tracedraw/tracedraw:TraceDraw", "figcraft:storytold/figcraft:FigCraft", "anicraft:storytold/anicraft:AniCraft", "craftlauncher:storytold/craft-launcher:ArtCraft Launcher" };
        Conferir(porGitHub.All(p => { var x = p.Split(':'); var a = Catalogo.Achar(x[0]); return a != null && !a.Recomendado && a.Metodos.Length == 1 && a.Metodos[0].Via == Via.GitHub && a.Metodos[0].Alvo == x[1] && a.Metodos[0].NomeInstalado == x[2] && !string.IsNullOrEmpty(a.Metodos[0].Padrao); }),
            "TraceDraw e apps Craft fora do winget devem usar a release oficial do GitHub");
        Conferir(Catalogo.Apps.Length == 165, "Catalogo deve ter 165 aplicativos");
        TestarEscolhaAsset();
        TestarJogosGratuitos();
        var js = new JavaScriptSerializer();
        var legado = js.Deserialize<Estado>("{\"Versao\":2,\"Fase\":\"updates\",\"Escolhidos\":[\"chrome\",\"acrobat\"]}");
        Conferir(legado.AvisosWindowsUpdate != null && Catalogo.Resolver(legado.Escolhidos).Count == 2,
            "Estado antigo deve permanecer compativel");

        using (var janela = new JanelaTeste())
        using (var tela = new TelaSelecao())
        {
            janela.ShowInTaskbar = false;
            janela.StartPosition = FormStartPosition.Manual;
            janela.Location = new Point(-20000, -20000);
            janela.ClientSize = new Size(920, 602);
            janela.Controls.Add(tela);
            tela.Size = new Size(920, 602);
            janela.Show();
            Application.DoEvents();
            var estado = new Estado { Configurado = true, FazerInstalacao = true, FazerWindowsUpdate = true,
                Escolhidos = new List<string> { "chrome", "vlc" } };
            estado.DefinirDisco("vlc", "D");
            tela.Carregar(estado);
            var pesquisa = Campo<TextBox>(tela, "buscaApps");
            var categoria = Campo<ComboBox>(tela, "filtroCategoria");
            var painel = Campo<Panel>(tela, "painelApps");
            var itens = Campo<List<ItemPrograma>>(tela, "itens");
            var dicas = Campo<ToolTip>(tela, "dicas");
            var itemVlc = itens.Single(i => i.App.Chave == "vlc");
            Conferir(itemVlc.Disco == "D" && itens.Single(i => i.App.Chave == "chrome").Disco == "C",
                "Carregar estado deve restaurar disco personalizado e manter C: nos demais");
            string dicaVlc = dicas.GetToolTip(itemVlc);
            Conferir(dicaVlc.Contains(itemVlc.App.Descricao) && dicaVlc.Contains("Disco D:"),
                "Tooltip do app deve exibir sua breve descricao e o disco selecionado");
            bool abriuOpcoes = false;
            itemVlc.AoAbrirOpcoes += delegate { abriuOpcoes = true; };
            bool marcadoAntes = itemVlc.Marcado;
            Conferir(itemVlc.EstaNasOpcoes(new Point(itemVlc.AreaPontinhos.X + 4, itemVlc.AreaPontinhos.Y + 4)),
                "Area de tres pontinhos deve ser reconhecida para abrir opcoes de disco");
            itemVlc.AbrirMenuOpcoes();
            Conferir(abriuOpcoes && itemVlc.Marcado == marcadoAntes,
                "Abrir opcoes de disco nao deve inverter a marcacao do aplicativo");
            pesquisa.Text = "zotero";
            Conferir(itens.Count(i => i.Visible) == 1, "Busca deve mostrar somente Zotero");
            painel.Controls.OfType<Button>().Single(b => b.Text == "Todos visíveis").PerformClick();
            var selecionados = new Estado();
            tela.Aplicar(selecionados);
            Conferir(selecionados.Escolhidos.Count == 3 && selecionados.Escolhidos.Contains("chrome") &&
                selecionados.Escolhidos.Contains("zotero") && selecionados.ObterDisco("vlc") == "D",
                "Marcar filtrados deve preservar escolhas ocultas e discos escolhidos");
            painel.Controls.OfType<Button>().Single(b => b.Text == "Limpar visíveis").PerformClick();
            tela.Aplicar(selecionados);
            Conferir(selecionados.Escolhidos.Count == 2 && !selecionados.Escolhidos.Contains("zotero"),
                "Limpar filtrados deve preservar escolhas ocultas");
            pesquisa.Text = "sem-resultado-xyz";
            Conferir(itens.All(i => !i.Visible) && Campo<Label>(tela, "resultadoBusca").Text.Contains("Nenhum resultado"),
                "Busca vazia deve informar nenhum resultado");
            pesquisa.Text = "";
            categoria.SelectedItem = Catalogo.ESTUDOS;
            Conferir(categoria.Text == Catalogo.ESTUDOS, "Categoria selecionada deve aparecer no campo");
            Application.DoEvents();
            Conferir(itens.Where(i => i.Visible).All(i => i.App.Categoria == Catalogo.ESTUDOS), "Filtro por categoria na tela");
            using (var bitmap = new Bitmap(920, 602))
            {
                tela.DrawToBitmap(bitmap, new Rectangle(0, 0, 920, 602));
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "teste-catalogo-estudos.png"));
            }
            categoria.SelectedIndex = 0;
            Application.DoEvents();
            Conferir(itens.Count(i => i.Visible) == Catalogo.Apps.Length, "Limpar filtro deve restaurar catalogo completo");
            tela.Size = new Size(1500, 820);
            Application.DoEvents();
            Conferir(tela.ColunasAtuais == 3, "Em tela larga/maximizada, catalogo deve se expandir para 3 colunas");
            tela.Size = new Size(760, 500);
            Application.DoEvents();
            Conferir(tela.ColunasAtuais == 2 && Campo<Button>(tela, "btnIniciar").Right <= 760,
                "Em tela reduzida, botoes devem permanecer dentro da area visivel");
            tela.Size = new Size(920, 602);
            Application.DoEvents();
            using (var bitmap = new Bitmap(920, 602))
            {
                tela.DrawToBitmap(bitmap, new Rectangle(0, 0, 920, 602));
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "teste-catalogo.png"));
            }
        }
        using (var prog = new TelaProgresso())
        using (var fim = new TelaFinal(null))
        {
            prog.Size = new Size(1400, 820);
            Conferir(Campo<TextBox>(prog, "caixaLog").Width > 1200 && Campo<TextBox>(prog, "caixaLog").Height > 450,
                "TelaProgresso deve expandir o log proporcionalmente ao tamanho da janela");
            fim.Size = new Size(1400, 820);
            Conferir(Campo<TextBox>(fim, "caixaRelatorio").Width > 1200 && Campo<TextBox>(fim, "caixaRelatorio").Height > 350,
                "TelaFinal deve expandir o relatorio proporcionalmente ao tamanho da janela");
        }
        var comFalha = new Estado { FazerWindowsUpdate = true, FazerInstalacao = true, Escolhidos = new List<string> { "steam" } };
        comFalha.AvisosWindowsUpdate.Add("Busca falhou");
        comFalha.Apps.Add(new AppInstalado { Nome = "Steam", Id = "steam", Versao = "2.10", Disco = "D", Status = "instalado" });
        var relatorio = (string)typeof(TelaFinal).GetMethod("MontarRelatorio", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { comFalha });
        Conferir(relatorio.Contains("Busca falhou") && !relatorio.Contains("nenhuma atualização pendente foi encontrada"),
            "Erro de busca nao deve virar relatorio de Windows atualizado");
        Conferir(relatorio.Contains("[disco D:]"), "Relatorio deve informar quando o programa foi instalado em outro disco");
    }
    static void TestarResultadosWindowsUpdate()
    {
        var logs = new List<string>();
        Func<AtualizadorWindows.ResultadoComItem> semDados = delegate
        { throw new COMException("Dados ausentes", unchecked((int)0x80248007)); };

        var pronto = new ItemUpdate { Titulo = "Atualização cumulativa" };
        AtualizadorWindows.RegistrarResultadoDownload(pronto, () => true, semDados, logs.Add);
        Conferir(pronto.Baixado && pronto.Resultado == null,
            "Item confirmado como baixado nao pode ser descartado por metadado de resultado ausente");
        Conferir(logs.Count == 1 && logs[0].Contains("Atualização cumulativa") && logs[0].Contains("0x80248007"),
            "Perda do detalhe deve identificar o item e preservar o HRESULT");

        var pendente = new ItemUpdate { Titulo = "Driver" };
        AtualizadorWindows.RegistrarResultadoDownload(pendente, () => false, semDados, logs.Add);
        Conferir(!pendente.Baixado && pendente.Resultado.Contains("download não confirmado") &&
            pendente.Resultado.Contains("0x80248007"),
            "Item sem download e sem metadado deve ficar pendente, nao derrubar o lote");

        var falhaConfirmacao = new ItemUpdate { Titulo = "Driver antigo" };
        AtualizadorWindows.RegistrarResultadoDownload(falhaConfirmacao,
            delegate { throw new COMException("Dados ausentes", unchecked((int)0x80248007)); },
            () => new AtualizadorWindows.ResultadoComItem {
                Codigo = OperationResultCode.orcFailed, HResult = unchecked((int)0x80240034) }, logs.Add);
        Conferir(!falhaConfirmacao.Baixado && falhaConfirmacao.Resultado.Contains("0x80240034") &&
            falhaConfirmacao.Resultado.Contains("0x80248007"),
            "Falha de confirmacao deve conservar o resultado e o erro da consulta");

        var baixado = new ItemUpdate { Titulo = "Outra atualização", Resultado = "erro anterior" };
        AtualizadorWindows.RegistrarResultadoDownload(baixado, () => true,
            () => new AtualizadorWindows.ResultadoComItem {
                Codigo = OperationResultCode.orcSucceeded, HResult = 0 }, logs.Add);
        Conferir(baixado.Baixado && baixado.Resultado == null,
            "Nova confirmacao de download deve limpar estado anterior antes da instalacao");

        var instalado = new ItemUpdate { Titulo = "Atualização cumulativa" };
        AtualizadorWindows.RegistrarResultadoInstalacao(instalado, semDados, logs.Add);
        Conferir(instalado.Resultado.Contains("resultado da instalação indisponível") &&
            instalado.Resultado.Contains("0x80248007"),
            "Falha ao ler resultado de instalacao deve ficar somente no item afetado");

        var seguinte = new ItemUpdate { Titulo = "Driver seguinte" };
        AtualizadorWindows.RegistrarResultadoInstalacao(seguinte,
            () => new AtualizadorWindows.ResultadoComItem {
                Codigo = OperationResultCode.orcSucceededWithErrors, HResult = 0 }, logs.Add);
        Conferir(seguinte.Resultado == "ok com avisos",
            "Resultado de um item nao pode impedir o registro do item seguinte");
    }
    static void SmokeCom()
    {
        // Somente leitura do cache local: nao registra servicos, nao aceita EULAs,
        // nao baixa nem instala atualizacoes e nao altera energia/estado da maquina.
        Task.Run(delegate
        {
            var sessao = (IUpdateSession3)Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session"));
            var buscador = sessao.CreateUpdateSearcher();
            buscador.Online = false;
            var job = buscador.BeginSearch("IsInstalled=0 and IsHidden=0", new AtualizadorWindows.CallbackFim(), null);
            try
            {
                EsperaWindowsUpdate.Aguardar(() => job.IsCompleted, null, job.RequestAbort, null,
                    TimeSpan.FromMinutes(2), Console.WriteLine);
                var resultado = buscador.EndSearch(job);
                Console.WriteLine("COM local: " + resultado.ResultCode + "; itens: " + resultado.Updates.Count);
                Conferir(resultado.ResultCode == OperationResultCode.orcSucceeded, "Busca COM local deve concluir");
            }
            finally { if (job.IsCompleted) job.CleanUp(); }
        }).GetAwaiter().GetResult();
    }
    static void TestarAtualizacaoWinget()
    {
        // Saida real do winget 1.30 em pt-BR: a segunda tabela traz o pacote
        // que o "upgrade --all" pula (exige segmentacao explicita).
        string pt = "Nome                 ID                         Versão Disponível Origem\r\n" +
            "------------------------------------------------------------------------\r\n" +
            "Kimi Code 1.7.0      MoonshotAI.KimiCodeDesktop 1.7.0  1.7.1      winget\r\n" +
            "WinRAR 7.23 (64-bit) RARLab.WinRAR              7.23.0 7.30.0     winget\r\n" +
            "3 atualizações disponíveis.\r\n\r\n" +
            "Os pacotes a seguir têm uma atualização disponível, mas exigem uma segmentação explícita para atualização:\r\n" +
            "Nome           ID                   Versão Disponível Origem\r\n" +
            "------------------------------------------------------------\r\n" +
            "Android Studio Google.AndroidStudio 2026.2 2026.2.3.6 winget\r\n";
        var l = AtualizacaoWinget.Interpretar(pt, 0);
        Conferir(l.Confiavel && l.Pacotes.Count == 3, "Saida pt-BR deve render 3 pacotes confiaveis");
        Conferir(l.Pacotes[0].Id == "MoonshotAI.KimiCodeDesktop" && l.Pacotes[0].Versao == "1.7.0" &&
            l.Pacotes[0].Disponivel == "1.7.1" && l.Pacotes[0].Fonte == "winget" && !l.Pacotes[0].Explicito,
            "Colunas lidas pelo cabecalho");
        Conferir(l.Pacotes[1].Nome == "WinRAR 7.23 (64-bit)" && l.Pacotes[1].Disponivel == "7.30.0",
            "Nome com espacos e parenteses");
        Conferir(l.Pacotes[2].Id == "Google.AndroidStudio" && l.Pacotes[2].Explicito,
            "Pacote da segunda tabela deve ser marcado como explicito");
        Conferir(AtualizacaoWinget.Interpretar(pt.Replace("3 atualizações", "4 atualizações"), 0).Confiavel == false,
            "Total anunciado maior que o lido nao pode ser confiavel");
        Conferir(!AtualizacaoWinget.Interpretar(pt, unchecked((int)0x8A15004B)).Confiavel,
            "Falha ao abrir fontes nao pode ser confiavel");

        string en = "\x1b[2K\r   - \r\n" +
            "Name               Id                   Version   Available Source\r\n" +
            "--------------------------------------------------------------------\r\n" +
            "Mozilla Firefox    Mozilla.Firefox      132.0     133.0     winget\r\n" +
            "Old Tool           Vendor.OldTool       Unknown   2.0       winget\r\n" +
            "Store App          9NBLGGH4NNS1         1.0       1.1       msstore\r\n" +
            "Ranged             Vendor.Ranged        < 3.0     3.1       winget\r\n" +
            "4 upgrades available.\r\n" +
            "2 package(s) have pins that prevent upgrade. Use the 'winget pin' command to view and edit pins.\r\n";
        var e = AtualizacaoWinget.Interpretar(en, 0);
        Conferir(e.Confiavel && e.Pacotes.Count == 4 && e.Fixados == 2, "Saida em ingles com pins");
        Conferir(e.Pacotes[1].Desconhecida && !e.Pacotes[0].Desconhecida, "Versao Unknown deve ser marcada");
        Conferir(e.Pacotes[3].Versao == "< 3.0" && !e.Pacotes[3].Desconhecida, "Versao com faixa lida pela coluna");
        var ordem = AtualizacaoWinget.Ordenar(e.Pacotes);
        Conferir(ordem[3].Id == "9NBLGGH4NNS1" && ordem[0].Id == "Mozilla.Firefox", "App Installer vai por ultimo");

        string truncado = "Name               Id                   Version   Available Source\r\n" +
            "--------------------------------------------------------------------\r\n" +
            "Programa longo     Fabricante.Program…  1.0       2.0       winget\r\n" +
            "1 upgrades available.\r\n";
        Conferir(!AtualizacaoWinget.Interpretar(truncado, 0).Confiavel, "Id truncado nao pode ser confiavel");

        // Caracteres largos ocupam duas colunas no console: as demais colunas
        // deslocam-se para a esquerda na string e sao lidas pelo fim da linha.
        string largo = "Name         Id                Version Available Source\r\n" +
            "--------------------------------------------------------\r\n" +
            "微信 WeChat  Tencent.WeChat   3.9.1   3.9.12    winget\r\n" +
            "1 upgrades available.\r\n";
        var w = AtualizacaoWinget.Interpretar(largo, 0);
        Conferir(w.Confiavel && w.Pacotes.Count == 1 && w.Pacotes[0].Id == "Tencent.WeChat" &&
            w.Pacotes[0].Versao == "3.9.1" && w.Pacotes[0].Disponivel == "3.9.12" && w.Pacotes[0].Nome == "微信 WeChat",
            "Nome com caracteres largos deve ser lido pelo fim da linha");

        string outroIdioma = "Nombre   Id          Versión Disponible Origen\r\n" +
            "-----------------------------------------------\r\n" +
            "Foo      Foo.Bar     1.0     2.0        winget\r\n";
        Conferir(!AtualizacaoWinget.Interpretar(outroIdioma, 0).Confiavel, "Cabecalho desconhecido cai no modo em lote");

        var vazio = AtualizacaoWinget.Interpretar("No installed package found matching input criteria.\r\n",
            AtualizacaoWinget.COD_NENHUM_PACOTE);
        Conferir(vazio.Confiavel && vazio.Pacotes.Count == 0, "Sem pendencias deve ser confiavel e vazio");
        Conferir(!AtualizacaoWinget.Interpretar("", -1).Confiavel, "winget que nao rodou nao e confiavel");

        Conferir(AtualizacaoWinget.Situacao(0) == "atualizado", "Situacao de sucesso");
        Conferir(AtualizacaoWinget.Situacao(unchecked((int)0x8A150114)).Contains("próprio aplicativo"),
            "0x8A150114 e atualizacao pelo fabricante");
        Conferir(AtualizacaoWinget.Situacao(unchecked((int)0x8A150109)).Contains("reinicie") &&
            AtualizacaoWinget.Concluido(unchecked((int)0x8A150109)), "Reinicio conta como concluido");
        Conferir(AtualizacaoWinget.EhRede(unchecked((int)0x8A150008)) && AtualizacaoWinget.EhEmUso(unchecked((int)0x8A150101)) &&
            !AtualizacaoWinget.EhRede(unchecked((int)0x8A150101)), "Classificacao de codigos para repeticao");
        Conferir(AtualizacaoWinget.Situacao(unchecked((int)0x8A150068)).Contains("pin"), "Pin informado no relatorio");
    }
    static void TestarTelemetriaEPersistencia()
    {
        // EstimadorProgresso por bytes (velocidade e ETA) e por percentual
        var est = new EstimadorProgresso();
        est.RegistrarBytes(10 * 1048576L, 100 * 1048576L, TimeSpan.FromSeconds(1));
        est.RegistrarBytes(20 * 1048576L, 100 * 1048576L, TimeSpan.FromSeconds(3));
        Conferir(est.VelocidadeBytesPorSeg > 1024 * 1024, "Velocidade em bytes/s deve ser positiva");
        TimeSpan? etaBytes = est.TempoRestante(TimeSpan.FromSeconds(3));
        Conferir(etaBytes.HasValue && etaBytes.Value.TotalSeconds >= 5 && etaBytes.Value.TotalSeconds <= 40,
            "ETA por bytes deve refletir o restante proporcional a velocidade");
        // Parado sem novos bytes por > 20s -> ETA volta null (nao mostra numero falso)
        est.RegistrarBytes(20 * 1048576L, 100 * 1048576L, TimeSpan.FromSeconds(30));
        Conferir(!est.TempoRestante(TimeSpan.FromSeconds(30)).HasValue,
            "Download travado por mais de 20s nao deve mostrar ETA enganoso");

        var estPct = new EstimadorProgresso();
        estPct.RegistrarPercentual(0, TimeSpan.FromSeconds(0));
        estPct.RegistrarPercentual(25, TimeSpan.FromSeconds(10));
        TimeSpan? etaPct = estPct.TempoRestante(TimeSpan.FromSeconds(10));
        Conferir(etaPct.HasValue && etaPct.Value.TotalSeconds >= 25 && etaPct.Value.TotalSeconds <= 35,
            "ETA por percentual deve estimar ~30s quando 25% levou 10s");

        Conferir(EstimadorProgresso.FormatarBytes(512) == "512 B" &&
            EstimadorProgresso.FormatarBytes(5 * 1048576L).Contains("MB"), "Formatacao de bytes");
        Conferir(EstimadorProgresso.FormatarVelocidade(2.5 * 1048576).Contains("MB/s") &&
            EstimadorProgresso.FormatarVelocidade(0) == "", "Formatacao de velocidade");
        Conferir(EstimadorProgresso.FormatarDuracao(TimeSpan.FromSeconds(125)) == "2m 05s" &&
            EstimadorProgresso.FormatarRelogio(TimeSpan.FromSeconds(65)) == "00:01:05", "Formatacao de tempo");
        Conferir(MedidorPing.FormatarPing(-2).Contains("medindo") &&
            MedidorPing.FormatarPing(-1).Contains("sem resposta") &&
            MedidorPing.FormatarPing(19) == "Ping Microsoft: 19 ms", "Formatacao do ping Microsoft");

        var fila = new EstimadorFila(5);
        fila.RegistrarConcluido(TimeSpan.FromSeconds(20));
        fila.RegistrarConcluido(TimeSpan.FromSeconds(30));
        TimeSpan? etaGeral = fila.TempoRestanteGeral(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15));
        Conferir(etaGeral.HasValue && etaGeral.Value.TotalSeconds >= 55 && etaGeral.Value.TotalSeconds <= 65,
            "Estimador de fila deve somar o restante do item atual com a media dos proximos itens");

        Conferir(AtualizadorWindows.TraduzirFaseDownload((int)DownloadPhase.dphDownloading) == "Baixando" &&
            AtualizadorWindows.TraduzirFaseDownload((int)DownloadPhase.dphVerifying).Contains("Verificando") &&
            AtualizadorWindows.DescreverFaseInstalacao(0).Contains("Preparando") &&
            AtualizadorWindows.DescreverFaseInstalacao(45) == "Instalando",
            "Traducao de fases de download e instalacao do Windows Update");

        // Protocolo detalhado e anti-travamento da Microsoft Store
        var loja = new LojaMicrosoft();
        var logsLoja = new List<string>();
        ProgressoLoja ultimoProg = null;
        loja.AoLogar = logsLoja.Add;
        loja.AoProgressoDetalhado = delegate(ProgressoLoja p) { ultimoProg = p; };
        loja.TratarLinha("SLT-TOTAL:31");
        loja.TratarLinha("SLT-ITEM:97:30:31:Microsoft.GamingApp_8wekyb3d8bbwe:Downloading:60:62914560:104857600:4:1");
        Conferir(ultimoProg != null && ultimoProg.PercentualGeral == 97 && ultimoProg.Concluidos == 30 &&
            ultimoProg.Total == 31 && ultimoProg.NomeItem == "Microsoft.GamingApp" &&
            ultimoProg.EstadoItem == "Baixando" && ultimoProg.PercentualItem == 60 &&
            ultimoProg.BytesTotal == 104857600,
            "Protocolo SLT-ITEM da Loja deve extrair status individual, bytes e porcentagem");
        Conferir(LojaMicrosoft.FormatarDetalhe(ultimoProg).Contains("Microsoft.GamingApp: Baixando (60%)"),
            "Detalhe da Loja deve identificar o item em andamento e sua porcentagem real");
        loja.TratarLinha("SLT-RETRY:Microsoft.GamingApp_8wekyb3d8bbwe:Pending:1");
        loja.TratarLinha("SLT-STALL:Microsoft.GamingApp_8wekyb3d8bbwe:Pending:0");
        loja.TratarLinha("SLT-OK:Microsoft.WindowsCalculator_8wekyb3d8bbwe");
        Conferir(loja.TravadosPulados == 1 && loja.Concluidos == 1 &&
            logsLoja.Any(l => l.Contains("retomando 1/2")) &&
            logsLoja.Any(l => l.Contains("tempo limite") && l.Contains("pulado")),
            "Loja deve registrar novas tentativas e pular item travado sem prender a fila");

        // Watchdog do Executor: processo que nao produz saida e encerrado pelo limite de inatividade
        int ticks = 0;
        var swVigilia = System.Diagnostics.Stopwatch.StartNew();
        var rTravado = Executor.RodarComVigilia(
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -Command \"Start-Sleep -Seconds 25\"",
            null, null, null,
            TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(6),
            delegate(TimeSpan d, TimeSpan s) { ticks++; });
        swVigilia.Stop();
        Conferir(rTravado.Expirou && ticks >= 1 && swVigilia.Elapsed.TotalSeconds < 12,
            "Executor.RodarComVigilia deve emitir ticks e encerrar processo travado ao atingir inatividade");

        // Modo "Sou ousado": desempenho maximo permanente + desligar APENAS o monitor em 15 min (sem protetor)
        string[] ajustes = Energia.AjustesModoOusado();
        Conferir(Energia.MINUTOS_MONITOR_OUSADO == 15 &&
            ajustes.Contains("/change monitor-timeout-ac 15") &&
            ajustes.Contains("/change monitor-timeout-dc 15") &&
            ajustes.Contains("/change disk-timeout-ac 0") &&
            ajustes.Contains("/change standby-timeout-ac 0") &&
            ajustes.Contains("/change hibernate-timeout-ac 0"),
            "Modo ousado deve manter discos/suspensao/hibernacao em 0 e desligar apenas o monitor em 15 min");
        var estOusado = new Estado { ModoOusado = true, ProtetorConfigurado = true };
        var relOusado = (string)typeof(TelaFinal).GetMethod("MontarRelatorio", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { estOusado });
        Conferir(relOusado.Contains("Apenas o monitor desliga automaticamente após 15 minutos") &&
            !relOusado.Contains("Protetor de tela"),
            "Relatorio do modo ousado deve informar desligamento do monitor em 15 min e nao protetor de tela");

        // Barra secundaria de item na TelaProgresso
        using (var prog = new TelaProgresso())
        {
            prog.Size = new Size(1400, 820);
            prog.ProgressoItem(42, "Baixando: 42%");
            var barraItem = Campo<BarraProgresso>(prog, "barraItem");
            Conferir(barraItem.Visible && barraItem.Valor == 42 && barraItem.TextoCentro == "Baixando: 42%" &&
                Campo<TextBox>(prog, "caixaLog").Height > 450,
                "TelaProgresso deve exibir barra secundaria do item mantendo espaco amplo para o log");
            prog.LimparItem();
            Conferir(!barraItem.Visible, "LimparItem deve ocultar a barra secundaria entre fases");
        }
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Estado.ModoPrevia = true;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            TestarEspera();
            TestarProgressoInstalacao();
            TestarAtualizacaoWinget();
            TestarResultadosWindowsUpdate();
            TestarIconesEDiscos();
            TestarJanelaEPersistencia();
            TestarTelemetriaEPersistencia();
            TestarCatalogoETela();
            if (args.Contains("--capturas")) GerarCapturasDocumentacao();
            if (args.Contains("--wu-smoke")) SmokeCom();
            Console.WriteLine("OK: " + verificacoes + " verificacoes; " + Catalogo.Apps.Length + " apps / " + Catalogo.Categorias.Length + " categorias.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
