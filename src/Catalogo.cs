using System;
using System.Collections.Generic;
using System.Globalization;

namespace AutoInstall
{
    // Como um programa e instalado. A ordem em AppCatalogo.Metodos e a ordem
    // de tentativa: o primeiro que colocar o programa na maquina ganha.
    public enum Via
    {
        Winget,       // Alvo = id do pacote no winget (fonte padrao)
        MSStore,      // Alvo = id do produto na Microsoft Store (winget -s msstore)
        PowerShell,   // Alvo = comando PowerShell (o caso do "irm ... | iex")
        Direto,       // Alvo = URL do instalador oficial; Args = argumentos silenciosos
        ODT,          // Office Deployment Tool (InstaladorOffice.cs)
        Steam,        // Alvo = appid na Steam          \
        Epic,         // Alvo = id do app na Epic       | instala o cliente e deixa
        GooglePlay,   // Alvo = pacote Android          | o atalho (JogosCliente.cs)
        BlueStacks,   // Alvo = pacote Android          /
        GitHub        // Alvo = "dono/repositorio"; Padrao = regex do asset na ultima
                      // release estavel; Args = argumentos silenciosos;
                      // NomeInstalado = DisplayName que confirma a instalacao
    }

    public class MetodoInstalacao
    {
        public Via Via;
        public string Alvo;
        public string Args;
        public string Padrao;          // so Via.GitHub
        public string NomeInstalado;   // Via.GitHub e Via.Direto

        public MetodoInstalacao(Via via, string alvo) { Via = via; Alvo = alvo; }
        public MetodoInstalacao(Via via, string alvo, string args) { Via = via; Alvo = alvo; Args = args; }

        // Como esse metodo aparece na tela de escolha e no relatorio.
        public string Rotulo
        {
            get
            {
                switch (Via)
                {
                    case Via.Winget: return "winget";
                    case Via.MSStore: return "Microsoft Store";
                    case Via.Steam: return "Steam";
                    case Via.Epic: return "Epic Games";
                    case Via.GooglePlay: return "Google Play Games";
                    case Via.BlueStacks: return "BlueStacks";
                    case Via.PowerShell: return "PowerShell";
                    case Via.Direto: return "instalador oficial";
                    case Via.ODT: return "Office Deployment Tool";
                    case Via.GitHub: return "release oficial no GitHub";
                }
                return "";
            }
        }
    }

    public class AppCatalogo
    {
        public string Chave;        // identificador estavel: e o que fica salvo no estado
        public string Nome;
        public string Descricao;    // resumo de uma linha, para ajudar a escolher
        public string Categoria;
        public bool Recomendado;    // vem marcado quando o tecnico clica em "Recomendados"
        public MetodoInstalacao[] Metodos;

        public AppCatalogo(string chave, string nome, string descricao, string categoria,
            bool recomendado, params MetodoInstalacao[] metodos)
        {
            Chave = chave;
            Nome = nome;
            Descricao = descricao;
            Categoria = categoria;
            Recomendado = recomendado;
            Metodos = metodos;
        }

        public bool PelaSteam
        {
            get { return Metodos.Length > 0 && Metodos[0].Via == Via.Steam; }
        }

        // Steam, Epic, Google Play Games ou BlueStacks: o jogo e baixado por
        // dentro do cliente, que tambem decide o disco.
        public bool PorCliente { get { return ClienteJogos.De(this) != null; } }

        // "winget · instalador oficial" — mostrado em cinza ao lado do nome,
        // para o tecnico saber por onde a instalacao vai sair.
        public string Vias
        {
            get
            {
                var partes = new List<string>();
                foreach (MetodoInstalacao m in Metodos)
                    if (!partes.Contains(m.Rotulo)) partes.Add(m.Rotulo);
                return string.Join(" · ", partes.ToArray());
            }
        }
    }

    // Catalogo por publico e finalidade. Novas opcoes sao opt-in para nao
    // transformar "Recomendados" numa instalacao de todos os perfis.
    //
    // IDs conferidos no repositorio oficial microsoft/winget-pkgs.
    // Onde existe um endereco oficial que sempre aponta para a ultima versao,
    // ele entra como metodo de reserva — assim uma falha do winget (manifesto
    // com hash velho, fonte fora do ar) nao derruba a instalacao.
    public static class Catalogo
    {
        public const string NAVEGADORES = "Navegadores";
        public const string COMPACTADORES = "Compactadores";
        public const string TEXTO = "Editores de texto e documentos";
        public const string DESENVOLVIMENTO = "Desenvolvimento de software";
        public const string IMAGEM = "Editores de imagem";
        public const string VIDEO = "Vídeo, áudio e codecs";
        public const string SEGURANCA = "Antivírus e segurança";
        public const string IA = "Inteligência artificial";
        public const string UTILITARIOS = "Utilitários do dia a dia";
        public const string PDF = "PDF e digitalização";
        public const string COMUNICACAO = "Comunicação e reuniões";
        public const string PRODUTIVIDADE = "Organização e produtividade";
        public const string NUVEM = "Nuvem e sincronização";
        public const string ESTUDOS = "Estudos e pesquisa";
        public const string AUDIO = "Música e produção de áudio";
        public const string MODELAGEM = "3D, CAD e eletrônica";
        public const string JOGOS = "Jogos e plataformas";
        public const string JOGOS_SEM_STEAM = "Jogos populares · sem Steam";
        public const string JOGOS_LOW = "Jogos gratuitos · Low (PC simples)";
        public const string JOGOS_MEDIUM = "Jogos gratuitos · Medium (placa de entrada)";
        public const string JOGOS_HIGH = "Jogos gratuitos · High (PC gamer forte)";
        public const string SUPORTE = "Acesso remoto e redes";
        public const string DIAGNOSTICO = "Diagnóstico e manutenção";
        public const string ACESSIBILIDADE = "Acessibilidade e leitura";

        // Ordem em que as categorias aparecem na tela.
        public static readonly string[] Categorias = new string[]
        {
            NAVEGADORES, COMPACTADORES, TEXTO, PDF, COMUNICACAO,
            PRODUTIVIDADE, NUVEM, ESTUDOS, DESENVOLVIMENTO, IMAGEM,
            VIDEO, AUDIO, MODELAGEM, JOGOS, JOGOS_SEM_STEAM, JOGOS_LOW, JOGOS_MEDIUM, JOGOS_HIGH, SEGURANCA, IA, SUPORTE,
            DIAGNOSTICO, ACESSIBILIDADE, UTILITARIOS
        };

        static MetodoInstalacao Winget(string id) { return new MetodoInstalacao(Via.Winget, id); }
        static MetodoInstalacao Loja(string id) { return new MetodoInstalacao(Via.MSStore, id); }
        static MetodoInstalacao Epic(string app) { return new MetodoInstalacao(Via.Epic, app); }
        static MetodoInstalacao GooglePlay(string pacote) { return new MetodoInstalacao(Via.GooglePlay, pacote); }
        static MetodoInstalacao BlueStacks(string pacote) { return new MetodoInstalacao(Via.BlueStacks, pacote); }
        // Instalador que nao termina sozinho (abre o programa no fim): a
        // conclusao e lida no registro, pelo nome instalado.
        static MetodoInstalacao Direto(string url, string args, string nomeInstalado)
        {
            var m = new MetodoInstalacao(Via.Direto, url, args);
            m.NomeInstalado = nomeInstalado;
            return m;
        }
        static MetodoInstalacao Steam(string appId) { return new MetodoInstalacao(Via.Steam, appId); }
        static MetodoInstalacao Direto(string url, string args) { return new MetodoInstalacao(Via.Direto, url, args); }
        static MetodoInstalacao Ps(string comando) { return new MetodoInstalacao(Via.PowerShell, comando); }
        // Projetos de codigo aberto que publicam o instalador so nas releases
        // do GitHub: a versao e resolvida na hora e o SHA-256 publicado pelo
        // GitHub e conferido antes de executar.
        static MetodoInstalacao GitHub(string repo, string padrao, string args, string nomeInstalado)
        {
            var m = new MetodoInstalacao(Via.GitHub, repo, args);
            m.Padrao = padrao;
            m.NomeInstalado = nomeInstalado;
            return m;
        }

        public static readonly AppCatalogo[] Apps = new AppCatalogo[]
        {
            // ---------------- Navegadores ----------------
            new AppCatalogo("chrome", "Google Chrome",
                "O navegador mais usado do mundo; sincroniza com o Google.",
                NAVEGADORES, true,
                Winget("Google.Chrome"),
                // O Google republica o instalador no mesmo endereco e o hash do
                // manifesto do winget fica velho — por isso a reserva oficial.
                Direto("https://dl.google.com/tag/s/dl/chrome/install/googlechromestandaloneenterprise64.msi", null)),

            new AppCatalogo("firefox", "Mozilla Firefox",
                "Independente e forte em privacidade, com anti-rastreamento.",
                NAVEGADORES, false,
                Winget("Mozilla.Firefox"),
                Direto("https://download.mozilla.org/?product=firefox-latest-ssl&os=win64&lang=pt-BR", "/S")),

            new AppCatalogo("brave", "Brave",
                "Base do Chrome, com bloqueador de anúncios embutido.",
                NAVEGADORES, false,
                Winget("Brave.Brave"),
                Direto("https://laptop-updates.brave.com/latest/winx64", "/silent /install")),

            // ---------------- Compactadores ----------------
            new AppCatalogo("7zip", "7-Zip",
                "Compactador leve e gratuito; abre ZIP, RAR, 7z e ISO.",
                COMPACTADORES, true,
                Winget("7zip.7zip")),

            new AppCatalogo("winrar", "WinRAR",
                "O compactador clássico; cria e abre arquivos RAR.",
                COMPACTADORES, false,
                Winget("RARLab.WinRAR")),

            // ---------------- Texto e documentos ----------------
            new AppCatalogo("notepadpp", "Notepad++",
                "Bloco de notas com abas, sintaxe colorida e busca em pastas.",
                TEXTO, false,
                Winget("Notepad++.Notepad++")),

            new AppCatalogo("office365", "Microsoft 365 (Word, Excel, PowerPoint)",
                "Word, Excel e PowerPoint em português, pela via oficial.",
                TEXTO, true,
                new MetodoInstalacao(Via.ODT, InstaladorOffice.PRODUTO)),

            new AppCatalogo("libreoffice", "LibreOffice",
                "Suíte de escritório gratuita; abre os formatos do Office.",
                TEXTO, false,
                Winget("TheDocumentFoundation.LibreOffice")),

            new AppCatalogo("acrobat", "Adobe Acrobat Reader",
                "O leitor de PDF padrão do mercado, com assinatura digital.",
                PDF, true,
                Winget("Adobe.Acrobat.Reader.64-bit")),

            // ---------------- Desenvolvimento ----------------
            new AppCatalogo("vscode", "Visual Studio Code",
                "Editor de código da Microsoft, leve e cheio de extensões.",
                DESENVOLVIMENTO, false,
                Winget("Microsoft.VisualStudioCode"),
                Direto("https://update.code.visualstudio.com/latest/win32-x64-user/stable",
                       "/VERYSILENT /NORESTART /MERGETASKS=!runcode")),

            new AppCatalogo("git", "Git",
                "Controle de versão; obrigatório para trabalhar com GitHub.",
                DESENVOLVIMENTO, false,
                Winget("Git.Git")),

            new AppCatalogo("node", "Node.js LTS",
                "Runtime JavaScript com npm; base de todo projeto web.",
                DESENVOLVIMENTO, false,
                Winget("OpenJS.NodeJS.LTS")),

            new AppCatalogo("python", "Python 3",
                "Linguagem geral, forte em automação, dados e IA.",
                DESENVOLVIMENTO, false,
                Winget("Python.Python.3.13")),

            new AppCatalogo("innosetup", "Inno Setup",
                "Cria instaladores .exe profissionais para Windows.",
                DESENVOLVIMENTO, false,
                Winget("JRSoftware.InnoSetup")),

            new AppCatalogo("terminal", "Windows Terminal",
                "Terminal com abas para PowerShell, CMD e WSL juntos.",
                DESENVOLVIMENTO, false,
                Winget("Microsoft.WindowsTerminal"),
                Loja("9N0DX20HK701")),

            new AppCatalogo("pwsh", "PowerShell 7",
                "A versão atual do PowerShell, bem mais rápida.",
                DESENVOLVIMENTO, false,
                Winget("Microsoft.PowerShell"),
                // Instalador oficial da Microsoft por script — o caminho "irm".
                Ps("iex \"& { $(irm https://aka.ms/install-powershell.ps1) } -UseMSI -Quiet\"")),

            // ---------------- Imagem ----------------
            new AppCatalogo("paintnet", "paint.net",
                "Editor de imagens rápido, com camadas e efeitos.",
                IMAGEM, false,
                Winget("dotPDN.PaintDotNet")),

            new AppCatalogo("gimp", "GIMP",
                "Editor profissional gratuito, alternativa ao Photoshop.",
                IMAGEM, false,
                Winget("GIMP.GIMP")),

            new AppCatalogo("inkscape", "Inkscape",
                "Desenho vetorial (SVG) para logos e ilustrações.",
                IMAGEM, false,
                Winget("Inkscape.Inkscape")),

            new AppCatalogo("irfanview", "IrfanView",
                "Visualizador de imagens instantâneo, converte em lote.",
                IMAGEM, false,
                Winget("IrfanSkiljan.IrfanView")),

            // ---------------- Vídeo, áudio e codecs ----------------
            new AppCatalogo("vlc", "VLC Media Player",
                "Toca qualquer vídeo ou áudio sem instalar mais nada.",
                VIDEO, true,
                Winget("VideoLAN.VLC")),

            new AppCatalogo("klite", "K-Lite Codec Pack Mega",
                "Codecs de áudio e vídeo atualizados + o player MPC-HC.",
                VIDEO, true,
                Winget("CodecGuide.K-LiteCodecPack.Mega")),

            new AppCatalogo("obs", "OBS Studio",
                "Gravação de tela e transmissão ao vivo; padrão do meio.",
                VIDEO, false,
                Winget("OBSProject.OBSStudio")),

            new AppCatalogo("shotcut", "Shotcut",
                "Editor de vídeo gratuito e sem marca d'água.",
                VIDEO, false,
                Winget("Meltytech.Shotcut")),

            new AppCatalogo("handbrake", "HandBrake",
                "Converte e comprime vídeos para qualquer formato.",
                VIDEO, false,
                Winget("HandBrake.HandBrake")),

            // ---------------- Segurança ----------------
            new AppCatalogo("malwarebytes", "Malwarebytes",
                "Remove vírus e adware que o antivírus comum deixa passar.",
                SEGURANCA, false,
                Winget("Malwarebytes.Malwarebytes")),

            new AppCatalogo("adwcleaner", "AdwCleaner",
                "Faxina adware, toolbars e sequestro de navegador.",
                SEGURANCA, false,
                Winget("Malwarebytes.AdwCleaner")),

            new AppCatalogo("bitdefender", "Bitdefender",
                "Antivírus completo, sempre no topo dos testes.",
                SEGURANCA, false,
                Winget("Bitdefender.Bitdefender")),

            new AppCatalogo("bitwarden", "Bitwarden",
                "Cofre de senhas gratuito; sincroniza com o celular.",
                SEGURANCA, false,
                Winget("Bitwarden.Bitwarden")),

            // ---------------- IA ----------------
            new AppCatalogo("chatgpt", "ChatGPT",
                "O aplicativo oficial da OpenAI para Windows.",
                IA, false,
                Loja("9PLM9XGG6VKS")),

            new AppCatalogo("claude", "Claude",
                "App oficial da Anthropic; forte em texto e programação.",
                IA, false,
                Winget("Anthropic.Claude")),

            new AppCatalogo("ollama", "Ollama",
                "Roda modelos de IA no seu PC, sem internet.",
                IA, false,
                Winget("Ollama.Ollama"),
                Direto("https://ollama.com/download/OllamaSetup.exe", "/VERYSILENT /NORESTART")),

            new AppCatalogo("lmstudio", "LM Studio",
                "Interface para baixar e conversar com IAs locais.",
                IA, false,
                Winget("ElementLabs.LMStudio")),

            // ---------------- Utilitários ----------------
            new AppCatalogo("powertoys", "Microsoft PowerToys",
                "Utilitários oficiais: renomear em lote, cores, atalhos.",
                UTILITARIOS, false,
                Winget("Microsoft.PowerToys")),

            new AppCatalogo("everything", "Everything",
                "Acha qualquer arquivo do PC na hora, pelo nome.",
                UTILITARIOS, false,
                Winget("voidtools.Everything")),

            new AppCatalogo("rufus", "Rufus",
                "Cria pendrive bootável de instalação do Windows.",
                UTILITARIOS, false,
                Winget("Rufus.Rufus")),

            new AppCatalogo("edge", "Microsoft Edge", "Navegador da Microsoft com perfis e sincronização.",
                NAVEGADORES, false, Winget("Microsoft.Edge")),
            new AppCatalogo("vivaldi", "Vivaldi", "Navegador com abas organizáveis e personalização.",
                NAVEGADORES, false, Winget("Vivaldi.Vivaldi")),
            new AppCatalogo("peazip", "PeaZip", "Compactação gratuita com criptografia de arquivos.",
                COMPACTADORES, false, Winget("Giorgiotani.Peazip")),
            new AppCatalogo("onlyoffice", "ONLYOFFICE Desktop", "Documentos, planilhas e apresentações no desktop.",
                TEXTO, false, Winget("ONLYOFFICE.DesktopEditors")),

            new AppCatalogo("sumatrapdf", "SumatraPDF", "Leitor leve de PDFs, e-books e quadrinhos.",
                PDF, false, Winget("SumatraPDF.SumatraPDF")),
            new AppCatalogo("pdf24", "PDF24 Creator", "Cria, junta, comprime e converte arquivos PDF.",
                PDF, false, Winget("geeksoftwareGmbH.PDF24Creator")),
            new AppCatalogo("naps2", "NAPS2", "Digitaliza documentos e reconhece texto com OCR.",
                PDF, false, Winget("Cyanfish.NAPS2")),

            new AppCatalogo("whatsapp", "WhatsApp", "Mensagens e chamadas; requer conta e vinculação.",
                COMUNICACAO, true, Loja("9NKSQGP7F2NH")),
            new AppCatalogo("telegram", "Telegram Desktop", "Mensagens, grupos e canais sincronizados.",
                COMUNICACAO, true, Winget("Telegram.TelegramDesktop")),
            new AppCatalogo("signal", "Signal", "Mensagens privadas vinculadas ao seu celular.",
                COMUNICACAO, false, Winget("OpenWhisperSystems.Signal")),
            new AppCatalogo("discord", "Discord", "Comunidades, chat e chamadas de voz e vídeo.",
                COMUNICACAO, false, Winget("Discord.Discord")),
            new AppCatalogo("zoom", "Zoom Workplace", "Videoconferências para trabalho, aulas e reuniões.",
                COMUNICACAO, false, Winget("Zoom.Zoom")),
            new AppCatalogo("teams", "Microsoft Teams", "Reuniões e colaboração; requer conta compatível.",
                COMUNICACAO, false, Winget("Microsoft.Teams")),
            new AppCatalogo("thunderbird", "Mozilla Thunderbird", "E-mail, agenda e contatos em um só aplicativo.",
                COMUNICACAO, false, Winget("Mozilla.Thunderbird")),

            new AppCatalogo("obsidian", "Obsidian", "Notas locais em Markdown com links entre assuntos.",
                PRODUTIVIDADE, false, Winget("Obsidian.Obsidian")),
            new AppCatalogo("joplin", "Joplin", "Notas e tarefas com opção de sincronização.",
                PRODUTIVIDADE, false, Winget("Joplin.Joplin")),
            new AppCatalogo("notion", "Notion", "Notas, projetos e bases de dados; requer conta.",
                PRODUTIVIDADE, false, Winget("Notion.Notion")),

            new AppCatalogo("googledrive", "Google Drive", "Sincroniza arquivos do Google; requer conta.",
                NUVEM, false, Winget("Google.GoogleDrive")),
            new AppCatalogo("onedrive", "Microsoft OneDrive", "Sincroniza pastas e arquivos com a conta Microsoft.",
                NUVEM, false, Winget("Microsoft.OneDrive")),
            new AppCatalogo("dropbox", "Dropbox", "Arquivos na nuvem e compartilhamento; requer conta.",
                NUVEM, false, Winget("Dropbox.Dropbox")),
            new AppCatalogo("syncthing", "Syncthing", "Sincroniza pastas entre dispositivos; exige configuração.",
                NUVEM, false, Winget("Syncthing.Syncthing")),

            new AppCatalogo("anki", "Anki", "Cartões de estudo com revisão espaçada.",
                ESTUDOS, false, Winget("Anki.Anki")),
            new AppCatalogo("calibre", "calibre", "Organiza, converte e lê livros digitais.",
                ESTUDOS, false, Winget("calibre.calibre")),
            new AppCatalogo("zotero", "Zotero", "Organiza referências, artigos e citações acadêmicas.",
                ESTUDOS, false, Winget("DigitalScholar.Zotero")),
            new AppCatalogo("geogebra", "GeoGebra Classic", "Geometria, álgebra e gráficos para aprender matemática.",
                ESTUDOS, false, Winget("GeoGebra.Classic")),

            new AppCatalogo("githubdesktop", "GitHub Desktop", "Interface gráfica para repositórios Git e GitHub.",
                DESENVOLVIMENTO, false, Winget("GitHub.GitHubDesktop")),
            new AppCatalogo("githubcli", "GitHub CLI", "Issues, pull requests e repositórios pelo terminal.",
                DESENVOLVIMENTO, false, Winget("GitHub.cli")),
            new AppCatalogo("dbeaver", "DBeaver Community", "Cliente SQL para consultar e administrar bancos.",
                DESENVOLVIMENTO, false, Winget("DBeaver.DBeaver.Community")),
            new AppCatalogo("postman", "Postman", "Cria e testa requisições de APIs.",
                DESENVOLVIMENTO, false, Winget("Postman.Postman")),

            new AppCatalogo("krita", "Krita", "Pintura digital e ilustração com mesa digitalizadora.",
                IMAGEM, false, Winget("KDE.Krita")),
            new AppCatalogo("darktable", "darktable", "Revelação de fotos RAW e fluxo de fotografia.",
                IMAGEM, false, Winget("darktable.darktable")),
            new AppCatalogo("kdenlive", "Kdenlive", "Edição de vídeo com múltiplas faixas e efeitos.",
                VIDEO, false, Winget("KDE.Kdenlive")),
            new AppCatalogo("audacity", "Audacity", "Gravação e edição de áudio para voz e podcasts.",
                AUDIO, false, Winget("Audacity.Audacity")),
            new AppCatalogo("musescore", "MuseScore Studio", "Cria, edita e reproduz partituras musicais.",
                AUDIO, false, Winget("Musescore.Musescore")),
            new AppCatalogo("spotify", "Spotify", "Músicas e podcasts; requer conta, com plano opcional.",
                AUDIO, false, Winget("Spotify.Spotify")),
            new AppCatalogo("foobar2000", "foobar2000", "Player leve para organizar e ouvir músicas locais.",
                AUDIO, false, Winget("PeterPawlowski.foobar2000")),

            new AppCatalogo("blender", "Blender", "Modelagem, animação e renderização 3D.",
                MODELAGEM, false, Winget("BlenderFoundation.Blender")),
            new AppCatalogo("freecad", "FreeCAD", "CAD paramétrico para projetos e peças 3D.",
                MODELAGEM, false, Winget("FreeCAD.FreeCAD")),
            new AppCatalogo("kicad", "KiCad", "Esquemas eletrônicos e desenho de placas de circuito.",
                MODELAGEM, false, Winget("KiCad.KiCad")),
            new AppCatalogo("cura", "UltiMaker Cura", "Prepara modelos para impressão 3D; configure sua máquina.",
                MODELAGEM, false, Winget("Ultimaker.Cura")),

            new AppCatalogo("steam", "Steam", "Loja e biblioteca de jogos; requer conta.",
                JOGOS, false, Winget("Valve.Steam")),
            new AppCatalogo("epicgames", "Epic Games Launcher", "Biblioteca de jogos da Epic; requer conta.",
                JOGOS, false, Winget("EpicGames.EpicGamesLauncher")),
            new AppCatalogo("gog", "GOG GALAXY", "Cliente da loja GOG e biblioteca de jogos.",
                JOGOS, false, Winget("GOG.Galaxy")),
            new AppCatalogo("playnite", "Playnite", "Reúne bibliotecas de diferentes lojas de jogos.",
                JOGOS, false, Winget("Playnite.Playnite")),
            new AppCatalogo("googleplaygames", "Google Play Games", "Jogos Android oficiais no PC; requer conta Google.",
                JOGOS, false, Winget("Google.PlayGames")),
            new AppCatalogo("bluestacks", "BlueStacks", "Emulador Android para jogos de celular; requer conta Google.",
                JOGOS, false, Winget("BlueStack.BlueStacks")),

            // ---------------- Jogos populares que nao usam a Steam ----------------
            // Os que tem instalador proprio entram em silencio; os demais saem
            // pelo cliente oficial (ver JogosCliente.cs). O Free Fire e o Brawl
            // Stars nao estao no Google Play Games para PC no Brasil, por isso
            // usam o BlueStacks. O pacote "Roblox.Roblox" do winget e do tipo
            // portable: so copia o instalador, sem instalar o jogo.
            new AppCatalogo("roblox", "Roblox", "Milhões de jogos criados por usuários; requer conta.",
                JOGOS_SEM_STEAM, false, Direto("https://www.roblox.com/download/client?os=win", "", "Roblox Player")),
            new AppCatalogo("freefire", "Free Fire", "Battle royale de celular no PC, pelo BlueStacks; requer conta Google.",
                JOGOS_SEM_STEAM, false, BlueStacks("com.dts.freefireth")),
            new AppCatalogo("minecraft", "Minecraft Launcher", "Instala o iniciador oficial; o jogo é pago e requer conta Microsoft.",
                JOGOS_SEM_STEAM, false, Winget("Mojang.MinecraftLauncher")),
            new AppCatalogo("fortnite", "Fortnite", "Battle royale e criação de mapas, pela Epic Games; requer conta.",
                JOGOS_SEM_STEAM, false, Epic("Fortnite")),
            new AppCatalogo("fallguys", "Fall Guys", "Corrida de obstáculos com até 40 jogadores, pela Epic Games.",
                JOGOS_SEM_STEAM, false, Epic("0a2d9f6403244d12969e11da6713137b")),
            new AppCatalogo("rocketleague", "Rocket League", "Futebol com carros, pela Epic Games; requer conta.",
                JOGOS_SEM_STEAM, false, Epic("Sugar")),
            new AppCatalogo("subwaysurfers", "Subway Surfers", "Corrida nos trilhos, pelo Google Play Games.",
                JOGOS_SEM_STEAM, false, GooglePlay("com.kiloo.subwaysurf")),
            new AppCatalogo("talkingtom2", "Meu Talking Tom 2", "Cuide do gato virtual, pelo Google Play Games.",
                JOGOS_SEM_STEAM, false, GooglePlay("com.outfit7.mytalkingtom2")),
            new AppCatalogo("hillclimb", "Hill Climb Racing", "Corrida nas montanhas, pelo Google Play Games.",
                JOGOS_SEM_STEAM, false, GooglePlay("com.fingersoft.hillclimb")),
            new AppCatalogo("clashroyale", "Clash Royale", "Duelos de cartas em tempo real, pelo Google Play Games.",
                JOGOS_SEM_STEAM, false, GooglePlay("com.supercell.clashroyale")),
            new AppCatalogo("clashofclans", "Clash of Clans", "Construção de vila e batalhas, pelo Google Play Games.",
                JOGOS_SEM_STEAM, false, GooglePlay("com.supercell.clashofclans")),
            new AppCatalogo("brawlstars", "Brawl Stars", "Batalhas rápidas 3x3, pelo BlueStacks; requer conta Google.",
                JOGOS_SEM_STEAM, false, BlueStacks("com.supercell.brawlstars")),
            new AppCatalogo("cookierun", "CookieRun: Kingdom", "RPG de biscoitos e construção de reino, pelo Google Play Games.",
                JOGOS_SEM_STEAM, false, GooglePlay("com.devsisters.ck")),
            new AppCatalogo("fruitninja", "Fruit Ninja", "Corte frutas na tela, pelo Google Play Games.",
                JOGOS_SEM_STEAM, false, GooglePlay("com.halfbrick.fruitninjafree")),
            new AppCatalogo("jetpackjoyride", "Jetpack Joyride", "Corrida com mochila a jato, pelo Google Play Games.",
                JOGOS_SEM_STEAM, false, GooglePlay("com.halfbrick.jetpackjoyride")),
            new AppCatalogo("pokemontcglive", "Pokémon TCG Live", "Jogo de cartas Pokémon oficial; requer conta.",
                JOGOS_SEM_STEAM, false, Winget("ThePokemonCompany.PokemonTCGLive")),
            new AppCatalogo("supertux", "SuperTux", "Plataforma 2D de código aberto; joga sem internet.",
                JOGOS_SEM_STEAM, false, Winget("SuperTux.SuperTux")),
            new AppCatalogo("luanti", "Luanti", "Mundo de blocos livre e gratuito (antigo Minetest).",
                JOGOS_SEM_STEAM, false, Winget("LuantiTeam.Luanti")),

            // ---------------- Jogos gratuitos por porte do PC ----------------
            // Todos sao gratuitos para jogar; varios vendem itens opcionais.
            // Faixas pela placa RECOMENDADA pelo fabricante na pagina da Steam:
            //   Low    = video integrado ou placa antiga;
            //   Medium = ate a classe GTX 1060;
            //   High   = GTX 1660 / RTX 2060 ou melhor, com 16 GB de RAM.
            // tools\verificar-catalogo.ps1 confere se seguem gratuitos.
            new AppCatalogo("lol", "League of Legends",
                "Estratégia 5x5 (MOBA); requer conta Riot.",
                JOGOS_LOW, false, Winget("RiotGames.LeagueOfLegends.BR")),
            new AppCatalogo("valorant", "VALORANT",
                "Tiro tático 5x5; menor de idade só com autorização dos pais. Win 11 exige TPM 2.0.",
                JOGOS_LOW, false, Winget("RiotGames.Valorant.BR")),
            new AppCatalogo("dota2", "Dota 2",
                "Estratégia 5x5 (MOBA). Mínimo: 4 GB RAM · 60 GB livres.",
                JOGOS_LOW, false, Steam("570")),
            new AppCatalogo("tf2", "Team Fortress 2",
                "Tiro em equipes por classes. Rec.: 1 GB RAM · 15 GB livres.",
                JOGOS_LOW, false, Steam("440")),
            new AppCatalogo("brawlhalla", "Brawlhalla",
                "Luta em plataformas para até 8. Rec.: 4 GB RAM · 2 GB livres.",
                JOGOS_LOW, false, Steam("291550")),
            new AppCatalogo("stumbleguys", "Stumble Guys",
                "Corrida de obstáculos para até 32. Mínimo: 4 GB de RAM.",
                JOGOS_LOW, false, Steam("1677740")),
            new AppCatalogo("albion", "Albion Online",
                "MMORPG de mundo aberto. Rec.: 8 GB de RAM.",
                JOGOS_LOW, false, Steam("761890")),
            new AppCatalogo("osu", "osu!",
                "Jogo de ritmo de código aberto, no mouse ou teclado.",
                JOGOS_LOW, false, Winget("ppy.osu")),
            new AppCatalogo("supertuxkart", "SuperTuxKart",
                "Corrida de kart de código aberto; joga sem internet.",
                JOGOS_LOW, false, Winget("SuperTuxKart.SuperTuxKart")),
            new AppCatalogo("openttd", "OpenTTD",
                "Simulador de transportes de código aberto; joga sem internet.",
                JOGOS_LOW, false, Winget("OpenTTD.OpenTTD")),
            new AppCatalogo("cs2", "Counter-Strike 2",
                "Tiro tático 5x5. Mínimo: 8 GB de RAM, vídeo DX11; 85 GB livres.",
                JOGOS_MEDIUM, false, Steam("730")),
            new AppCatalogo("apex", "Apex Legends",
                "Battle royale em trios. Rec.: GTX 970, 8 GB RAM · 75 GB livres.",
                JOGOS_MEDIUM, false, Steam("1172470")),
            new AppCatalogo("overwatch", "Overwatch",
                "Tiro em equipes com heróis. Rec.: GTX 1060, 8 GB RAM · 50 GB livres.",
                JOGOS_MEDIUM, false, Steam("2357570")),
            new AppCatalogo("warframe", "Warframe",
                "Ação cooperativa espacial; baixa cerca de 75 GB ao abrir.",
                JOGOS_MEDIUM, false, Winget("DigitalExtremes.Warframe")),
            new AppCatalogo("warthunder", "War Thunder",
                "Tanques, aviões e navios. Rec.: GTX 1060, 16 GB RAM · 95 GB livres.",
                JOGOS_MEDIUM, false, Steam("236390")),
            new AppCatalogo("pubg", "PUBG: BATTLEGROUNDS",
                "Battle royale realista. Rec.: GTX 1060, 16 GB RAM · 50 GB livres.",
                JOGOS_MEDIUM, false, Steam("578080")),
            new AppCatalogo("warzone", "Call of Duty: Warzone",
                "Battle royale. Rec.: GTX 1060, 12 GB RAM · 125 GB livres.",
                JOGOS_MEDIUM, false, Steam("1962663")),
            new AppCatalogo("deltaforce", "Delta Force",
                "Tiro em guerra moderna. Rec.: GTX 1060, 16 GB RAM · 88 GB livres.",
                JOGOS_MEDIUM, false, Steam("2507950")),
            new AppCatalogo("pathofexile", "Path of Exile",
                "RPG de ação. Rec.: GTX 1050 Ti, 16 GB RAM · 40 GB livres.",
                JOGOS_MEDIUM, false, Steam("238960")),
            new AppCatalogo("trackmania", "Trackmania",
                "Corrida contra o tempo. Rec.: GTX 970, 8 GB RAM · 3 GB livres.",
                JOGOS_MEDIUM, false, Steam("2225070")),
            new AppCatalogo("marvelrivals", "Marvel Rivals",
                "Tiro em equipes com heróis. Rec.: RTX 2060 Super, 16 GB RAM · 70 GB livres.",
                JOGOS_HIGH, false, Steam("2767030")),
            new AppCatalogo("thefinals", "THE FINALS",
                "Tiro com cenário destrutível. Rec.: RTX 2070, 16 GB RAM · 92 GB livres.",
                JOGOS_HIGH, false, Steam("2073850")),
            new AppCatalogo("haloinfinite", "Halo Infinite",
                "Multijogador gratuito; a campanha é paga. Rec.: RTX 2070, 16 GB RAM · 50 GB livres.",
                JOGOS_HIGH, false, Steam("1240440")),
            new AppCatalogo("firstdescendant", "The First Descendant",
                "Tiro cooperativo com saque. Rec.: RTX 2060, 16 GB RAM · 100 GB livres.",
                JOGOS_HIGH, false, Steam("2074920")),
            new AppCatalogo("wutheringwaves", "Wuthering Waves",
                "RPG de ação em mundo aberto. Rec.: RTX 2060, 32 GB RAM · 150 GB livres.",
                JOGOS_HIGH, false, Steam("3513350")),
            new AppCatalogo("infinitynikki", "Infinity Nikki",
                "Aventura e moda em mundo aberto. Rec.: RTX 2060, 16 GB RAM · 60 GB livres.",
                JOGOS_HIGH, false, Steam("3164330")),
            new AppCatalogo("wherewindsmeet", "Where Winds Meet",
                "RPG wuxia em mundo aberto. Rec.: RTX 2070 Super, 32 GB RAM · 200 GB livres.",
                JOGOS_HIGH, false, Steam("3564740")),
            new AppCatalogo("skate", "skate.",
                "Skate em mundo aberto. Rec.: RTX 3060, 16 GB RAM · 25 GB livres.",
                JOGOS_HIGH, false, Steam("3354750")),
            new AppCatalogo("lostark", "Lost Ark",
                "MMORPG de ação. Rec.: GTX 1660 Super, 16 GB RAM · 110 GB livres.",
                JOGOS_HIGH, false, Steam("1599340")),
            new AppCatalogo("throneandliberty", "Throne and Liberty",
                "MMORPG de grandes batalhas. Rec.: GTX 1660, 16 GB RAM · 63 GB livres.",
                JOGOS_HIGH, false, Steam("2429640")),

            new AppCatalogo("keepassxc", "KeePassXC", "Cofre de senhas local com banco criptografado.",
                SEGURANCA, false, Winget("KeePassXCTeam.KeePassXC")),
            new AppCatalogo("veracrypt", "VeraCrypt", "Volumes criptografados; configuração manual necessária.",
                SEGURANCA, false, Winget("IDRIX.VeraCrypt")),

            new AppCatalogo("teamviewer", "TeamViewer", "Suporte remoto; uso profissional exige licença.",
                SUPORTE, false, Winget("TeamViewer.TeamViewer")),
            new AppCatalogo("anydesk", "AnyDesk", "Suporte remoto; uso profissional pode exigir licença.",
                SUPORTE, false, Winget("AnyDesk.AnyDesk")),
            new AppCatalogo("winscp", "WinSCP", "Transferência de arquivos por SFTP, SCP e FTP.",
                SUPORTE, false, Winget("WinSCP.WinSCP")),
            new AppCatalogo("putty", "PuTTY", "Conexões SSH e serial para administração de sistemas.",
                SUPORTE, false, Winget("PuTTY.PuTTY")),
            new AppCatalogo("wireshark", "Wireshark", "Análise de tráfego de rede; captura pode exigir Npcap.",
                SUPORTE, false, Winget("WiresharkFoundation.Wireshark")),

            new AppCatalogo("cpuz", "CPU-Z", "Identifica processador, placa-mãe e memória.",
                DIAGNOSTICO, false, Winget("CPUID.CPU-Z")),
            new AppCatalogo("hwinfo", "HWiNFO", "Sensores e hardware; confira a licença para uso comercial.",
                DIAGNOSTICO, false, Winget("REALiX.HWiNFO")),
            new AppCatalogo("crystaldiskinfo", "CrystalDiskInfo", "Mostra saúde e dados SMART de SSDs e discos.",
                DIAGNOSTICO, false, Winget("CrystalDewWorld.CrystalDiskInfo")),
            new AppCatalogo("windirstat", "WinDirStat", "Visualiza quais pastas e arquivos ocupam o disco.",
                DIAGNOSTICO, false, Winget("WinDirStat.WinDirStat")),

            new AppCatalogo("nvda", "NVDA", "Leitor de tela gratuito para pessoas com deficiência visual.",
                ACESSIBILIDADE, false, Winget("NVAccess.NVDA")),
            new AppCatalogo("balabolka", "Balabolka", "Lê textos em voz alta usando as vozes do Windows.",
                ACESSIBILIDADE, false, Winget("CrossPlusA.Balabolka")),
            new AppCatalogo("sharex", "ShareX", "Capturas de tela, gravações e anotações.",
                UTILITARIOS, false, Winget("ShareX.ShareX")),
            new AppCatalogo("localsend", "LocalSend", "Transfere arquivos entre aparelhos na mesma rede.",
                UTILITARIOS, false, Winget("LocalSend.LocalSend")),

            // ---------------- Código aberto: TraceDraw e ArtCraft ----------------
            // TraceDraw (MIT/Apache-2.0) e o pacote Craft da ArtCraft (Apache-2.0),
            // escritos do zero em Rust. Ainda em fase alfa/beta nos projetos.
            new AppCatalogo("tracedraw", "TraceDraw", "Editor vetorial de código aberto; abre arquivos CDR.",
                IMAGEM, false,
                GitHub("tracedraw/tracedraw", @"^tracedraw-[0-9.]+-windows-x86_64-setup\.exe$",
                    "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /ALLUSERS", "TraceDraw")),
            new AppCatalogo("artcraft", "ArtCraft", "Criação de imagem e vídeo com IA em cenas 2D e 3D.",
                IA, false, Winget("ArtCraft.ArtCraft")),
            new AppCatalogo("craftlauncher", "ArtCraft Launcher", "Instala e atualiza os apps Craft; fica no usuário atual.",
                UTILITARIOS, false,
                GitHub("storytold/craft-launcher", @"^artcraft-launcher-[0-9.]+-windows-x64\.msi$",
                    null, "ArtCraft Launcher")),
            new AppCatalogo("craftanything", "Craft Anything", "Estuda um app ou site e cria sua versão com agente de IA.",
                IA, false, Winget("ArtCraft.CraftAnything")),
            new AppCatalogo("photocraft", "PhotoCraft", "Editor de fotos com camadas, aberto e em Rust.",
                IMAGEM, false, Winget("ArtCraft.PhotoCraft")),
            new AppCatalogo("lightcraft", "LightCraft", "Revelação RAW e edição de fotos não destrutiva.",
                IMAGEM, false, Winget("ArtCraft.LightCraft")),
            new AppCatalogo("vectorcraft", "VectorCraft", "Ilustração vetorial de código aberto.",
                IMAGEM, false, Winget("ArtCraft.VectorCraft")),
            new AppCatalogo("designcraft", "DesignCraft", "Diagramação de páginas, revistas e impressos.",
                IMAGEM, false, Winget("ArtCraft.DesignCraft")),
            new AppCatalogo("figcraft", "FigCraft", "Design de interfaces e protótipos de telas.",
                IMAGEM, false,
                GitHub("storytold/figcraft", @"^figcraft-[0-9.]+-windows-x64\.msi$", "ALLUSERS=1", "FigCraft")),
            new AppCatalogo("wordcraft", "WordCraft", "Processador de texto de código aberto.",
                TEXTO, false, Winget("ArtCraft.WordCraft")),
            new AppCatalogo("gridcraft", "GridCraft", "Planilhas de código aberto.",
                TEXTO, false, Winget("ArtCraft.GridCraft")),
            new AppCatalogo("deckcraft", "DeckCraft", "Apresentações de slides de código aberto.",
                TEXTO, false, Winget("ArtCraft.DeckCraft")),
            new AppCatalogo("pdfcraft", "PdfCraft", "Lê e edita arquivos PDF; código aberto.",
                PDF, false, Winget("ArtCraft.PdfCraft")),
            new AppCatalogo("filmcraft", "FilmCraft", "Editor de vídeo não linear de código aberto.",
                VIDEO, false, Winget("ArtCraft.FilmCraft")),
            new AppCatalogo("effectcraft", "EffectCraft", "Motion graphics e composição de vídeo.",
                VIDEO, false, Winget("ArtCraft.EffectCraft")),
            new AppCatalogo("anicraft", "AniCraft", "Animação 2D quadro a quadro e por linha do tempo.",
                VIDEO, false,
                GitHub("storytold/anicraft", @"^anicraft-[0-9.]+-windows-x64\.msi$", "ALLUSERS=1", "AniCraft")),
            new AppCatalogo("soundcraft", "SoundCraft", "Estação de produção de áudio (DAW) aberta.",
                AUDIO, false, Winget("ArtCraft.SoundCraft")),
            new AppCatalogo("cadcraft", "CADCraft", "Desenho técnico e CAD de código aberto.",
                MODELAGEM, false, Winget("ArtCraft.CadCraft")),
            new AppCatalogo("materialcraft", "MaterialCraft", "Cria materiais 3D por nós.",
                MODELAGEM, false, Winget("ArtCraft.MaterialCraft")),
            new AppCatalogo("texturecraft", "TextureCraft", "Pintura de texturas direto no modelo 3D.",
                MODELAGEM, false, Winget("ArtCraft.TextureCraft")),
        };

        public static bool Corresponde(AppCatalogo app, string termo, string categoria)
        {
            if (!string.IsNullOrEmpty(categoria) && app.Categoria != categoria) return false;
            if (string.IsNullOrWhiteSpace(termo)) return true;
            string texto = app.Nome + " " + app.Descricao + " " + app.Categoria +
                " " + ClassificacaoIndicativa.Texto(app);
            return CultureInfo.GetCultureInfo("pt-BR").CompareInfo.IndexOf(texto, termo.Trim(),
                CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        }

        public static AppCatalogo Achar(string chave)
        {
            foreach (AppCatalogo a in Apps)
                if (string.Equals(a.Chave, chave, StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        public static List<AppCatalogo> Da(string categoria)
        {
            var lista = new List<AppCatalogo>();
            foreach (AppCatalogo a in Apps)
                if (a.Categoria == categoria) lista.Add(a);
            return lista;
        }

        // Resolve as chaves salvas no estado para os itens do catalogo,
        // preservando a ordem do catalogo (categorias juntas no relatorio).
        public static List<AppCatalogo> Resolver(List<string> chaves)
        {
            var lista = new List<AppCatalogo>();
            if (chaves == null) return lista;
            foreach (string categoria in Categorias)
                foreach (AppCatalogo a in Da(categoria))
                    if (chaves.Contains(a.Chave)) lista.Add(a);
            return lista;
        }
    }
}
