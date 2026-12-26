using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AutoInstall
{
    // Jogos que so podem ser baixados por dentro de um cliente (Steam, Epic,
    // Google Play Games, BlueStacks).
    //
    // O cliente e instalado em silencio. O jogo em si exige que o dono da
    // maquina entre na conta dele, o que nao da para fazer sozinho numa maquina
    // recem-formatada: fica um atalho por jogo na area de trabalho que ja abre
    // a instalacao no cliente certo. O relatorio diz que falta confirmar, e
    // nunca "instalado" para um jogo que ainda nao foi baixado.
    public class ClienteJogos
    {
        public Via Via;
        public string Chave;    // o cliente no catalogo
        public string Nome;
        public string Url;      // {0} = id do jogo; null = atalho para programa

        static readonly ClienteJogos[] Todos = new ClienteJogos[]
        {
            Novo(Via.Steam, "steam", "Steam", "steam://install/{0}"),
            Novo(Via.Epic, "epicgames", "Epic Games", "com.epicgames.launcher://apps/{0}?action=install"),
            // Pagina oficial da loja para PC: o botao "Instalar no Windows"
            // entrega o jogo ao Google Play Games.
            Novo(Via.GooglePlay, "googleplaygames", "Google Play Games",
                "https://play.google.com/pc-store/games/details?id={0}&hl=pt_BR"),
            Novo(Via.BlueStacks, "bluestacks", "BlueStacks", null)
        };

        static ClienteJogos Novo(Via via, string chave, string nome, string url)
        {
            var c = new ClienteJogos();
            c.Via = via; c.Chave = chave; c.Nome = nome; c.Url = url;
            return c;
        }

        // Cliente usado pelo app, ou null quando ele se instala sozinho.
        public static ClienteJogos De(AppCatalogo app)
        {
            if (app == null || app.Metodos.Length == 0) return null;
            foreach (ClienteJogos c in Todos)
                if (c.Via == app.Metodos[0].Via) return c;
            return null;
        }

        public const string PASTA = "Jogos gratuitos";
        const string INICIO_STATUS = "atalho na área de trabalho — ";

        public string Status
        {
            get { return INICIO_STATUS + "entre na sua conta (" + Nome + ") e confirme o download"; }
        }

        public static bool FaltaConfirmar(string status)
        {
            return status != null && status.StartsWith(INICIO_STATUS, StringComparison.Ordinal);
        }

        public static string PastaAtalhos()
        {
            return Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.CommonDesktopDirectory), PASTA);
        }

        public string CriarAtalho(string pasta, string nome, string id)
        {
            Directory.CreateDirectory(pasta);
            string baseNome = Path.Combine(pasta, InstaladorApps.NomeSeguro(nome, id));
            if (Url == null)
            {
                string lnk = baseNome + ".lnk";
                string player = Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.ProgramFiles), @"BlueStacks_nxt\HD-Player.exe");
                if (!File.Exists(player)) throw new FileNotFoundException("HD-Player.exe do BlueStacks não encontrado");
                CriarLnk(lnk, player, ArgumentosBlueStacks(LerConf(), id));
                return lnk;
            }
            string arquivo = baseNome + ".url";
            File.WriteAllText(arquivo, "[InternetShortcut]\r\nURL=" + string.Format(Url, id) + "\r\n",
                Encoding.Default);
            return arquivo;
        }

        // Jogos cujo instalador oficial entrega so o iniciador: o Windows ja os
        // lista como instalados, mas o conteudo e baixado na primeira abertura.
        static readonly string[] BaixamAoAbrir = new string[] { "lol", "valorant", "warframe", "minecraft" };

        public static bool BaixaAoAbrir(AppCatalogo app)
        {
            return Array.IndexOf(BaixamAoAbrir, app.Chave) >= 0;
        }

        // Pacote portatil do winget nao cria atalho nenhum. Procura o programa
        // na pasta que o winget registrou e poe o atalho junto dos outros jogos.
        public static string AtalhoDePortatil(AppCatalogo app, string exe)
        {
            string id = app.Metodos[0].Alvo;
            foreach (RegistryHive raiz in new RegistryHive[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                using (RegistryKey b = RegistryKey.OpenBaseKey(raiz, RegistryView.Registry64))
                using (RegistryKey un = b.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"))
                {
                    if (un == null) continue;
                    foreach (string sub in un.GetSubKeyNames())
                    {
                        if (!sub.StartsWith(id + "_", StringComparison.OrdinalIgnoreCase)) continue;
                        using (RegistryKey k = un.OpenSubKey(sub))
                        {
                            string pasta = k == null ? null : k.GetValue("InstallLocation") as string;
                            if (string.IsNullOrEmpty(pasta) || !Directory.Exists(pasta)) continue;
                            string[] achados = Directory.GetFiles(pasta, exe, SearchOption.AllDirectories);
                            if (achados.Length == 0) continue;
                            Directory.CreateDirectory(PastaAtalhos());
                            string lnk = Path.Combine(PastaAtalhos(), InstaladorApps.NomeSeguro(app.Nome, app.Chave) + ".lnk");
                            CriarLnk(lnk, achados[0], "");
                            return lnk;
                        }
                    }
                }
            return null;
        }

        static string LerConf()
        {
            try
            {
                return File.ReadAllText(Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.CommonApplicationData), @"BlueStacks_nxt\bluestacks.conf"));
            }
            catch { return ""; }
        }

        // O nome da instancia Android muda com a versao (Pie64, Tiramisu64...),
        // por isso sai da configuracao do proprio BlueStacks.
        public static string ArgumentosBlueStacks(string conf, string pacote)
        {
            Match m = Regex.Match(conf ?? "", @"^bst\.instance\.([A-Za-z0-9_]+)\.", RegexOptions.Multiline);
            return (m.Success ? "--instance " + m.Groups[1].Value + " " : "") +
                "--cmd installApp --package \"" + pacote + "\" --store \"com.android.vending\"";
        }

        static void CriarLnk(string arquivo, string alvo, string args)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { arquivo });
            Type tl = lnk.GetType();
            tl.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { alvo });
            tl.InvokeMember("Arguments", BindingFlags.SetProperty, null, lnk, new object[] { args });
            tl.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(alvo) });
            tl.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
        }
    }
}
