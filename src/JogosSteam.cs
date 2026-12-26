using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AutoInstall
{
    // Reconhece na maquina os jogos ja instalados pela Steam. A instalacao em si
    // passa por ClienteJogos (JogosCliente.cs).
    public static class JogosSteam
    {
        // Pasta do cliente, ou null quando a Steam nao esta instalada.
        public static string PastaCliente()
        {
            try
            {
                using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                using (RegistryKey k = b.OpenSubKey(@"SOFTWARE\Valve\Steam"))
                {
                    string p = k == null ? null : k.GetValue("InstallPath") as string;
                    if (!string.IsNullOrEmpty(p) && File.Exists(Path.Combine(p, "steam.exe"))) return p;
                }
            }
            catch { }
            return null;
        }

        // Bibliotecas da Steam: a do cliente e as de outros discos, listadas em
        // steamapps\libraryfolders.vdf.
        public static List<string> Bibliotecas(string pastaCliente)
        {
            var lista = new List<string>();
            if (string.IsNullOrEmpty(pastaCliente)) return lista;
            lista.Add(pastaCliente);
            try
            {
                string vdf = Path.Combine(pastaCliente, @"steamapps\libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    {
                        string p = m.Groups[1].Value.Replace(@"\\", @"\");
                        if (!lista.Exists(delegate(string x) { return string.Equals(x, p, StringComparison.OrdinalIgnoreCase); }))
                            lista.Add(p);
                    }
            }
            catch { }
            return lista;
        }

        // O manifesto existe desde o inicio do download; so o bit 4 de
        // StateFlags indica jogo completamente instalado.
        public static bool Instalado(string pastaCliente, string appId)
        {
            foreach (string b in Bibliotecas(pastaCliente))
            {
                try
                {
                    string acf = Path.Combine(b, @"steamapps\appmanifest_" + appId + ".acf");
                    if (!File.Exists(acf)) continue;
                    Match m = Regex.Match(File.ReadAllText(acf), "\"StateFlags\"\\s+\"(\\d+)\"");
                    int flags;
                    if (m.Success && int.TryParse(m.Groups[1].Value, out flags) && (flags & 4) != 0) return true;
                }
                catch { }
            }
            return false;
        }
    }
}
