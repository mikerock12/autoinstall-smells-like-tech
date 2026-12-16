using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace AutoInstall
{
    // Pacote com atualizacao pendente, lido da tabela do winget.
    public class PacotePendente
    {
        public string Nome;
        public string Id;
        public string Fonte;
        public string Versao;
        public string Disponivel;
        // Versao instalada desconhecida: o winget so atualiza com --include-unknown
        // e, depois, continua sem conseguir provar que atualizou.
        public bool Desconhecida;
        // Pacote marcado como "exige segmentacao explicita" (RequireExplicitUpgrade):
        // o "upgrade --all" pula esses de proposito; so saem pedindo pelo id.
        public bool Explicito;
        public string Chave { get { return Fonte + "/" + Id; } }
    }

    public class ListaPendentes
    {
        public readonly List<PacotePendente> Pacotes = new List<PacotePendente>();
        // Falso quando alguma linha nao foi entendida, um id veio truncado ou o
        // total anunciado pelo winget nao bate com o que foi lido. Nesse caso
        // ninguem declara "tudo em dia" a partir desta lista.
        public bool Confiavel;
        // Pacotes com pin, que o winget deixa de fora da lista. Pin e decisao
        // de quem usa a maquina: o AutoInstall respeita e so informa.
        public int Fixados;
        public int Codigo;
    }

    // A tabela do winget e texto para gente, nao uma API. Este leitor usa a
    // posicao das colunas do cabecalho e, quando a linha tem caracteres largos
    // (que deslocam as colunas), le os quatro campos finais pelo fim da linha.
    // Qualquer duvida torna a lista nao confiavel em vez de virar um palpite.
    public static class AtualizacaoWinget
    {
        public const int COD_HASH = unchecked((int)0x8A150011);
        public const int COD_NENHUM_PACOTE = unchecked((int)0x8A150014);
        public const int COD_SEM_ATUALIZACAO = unchecked((int)0x8A15002B);
        public const int COD_VERSAO_NAO_MAIS_NOVA = unchecked((int)0x8A15004F);
        public const int COD_FIXADO = unchecked((int)0x8A150068);
        public const int COD_SEM_SUPORTE_A_UPGRADE = unchecked((int)0x8A150114);

        // Falhas de rede/servico: costumam passar sozinhas em segundos.
        static readonly int[] Rede = Codigos(0x8A150008, 0x8A15002E, 0x8A15003B, 0x8A150040,
            0x8A150045, 0x8A15004B, 0x8A15006D, 0x8A150086, 0x8A150107);
        // Programa aberto ou outra instalacao em curso: esperar e repetir.
        static readonly int[] EmUso = Codigos(0x8A150101, 0x8A150102, 0x8A150103, 0x8A150111);
        // O instalador concluiu, mas o Windows precisa reiniciar.
        static readonly int[] Reinicio = Codigos(0x8A150109, 0x8A15010A, 0x8A15010B,
            0x00000BC2, 0x00000669);

        static int[] Codigos(params long[] v)
        {
            var r = new int[v.Length];
            for (int i = 0; i < v.Length; i++) r[i] = unchecked((int)v[i]);
            return r;
        }

        public static bool EhRede(int c) { return Array.IndexOf(Rede, c) >= 0; }
        public static bool EhEmUso(int c) { return Array.IndexOf(EmUso, c) >= 0; }
        public static bool EhReinicio(int c) { return Array.IndexOf(Reinicio, c) >= 0; }

        public static string Hex(int c) { return string.Format("0x{0:X8}", c); }

        static readonly Regex RxCabecalho = new Regex(
            @"^\s*(?:Name|Nome)\s+(?<id>Id)\s+(?<old>Version|Vers.o)\s+(?<new>Available|Dispon.vel)\s+(?<src>Source|Origem|Fonte)\s*$",
            RegexOptions.IgnoreCase);
        static readonly Regex RxSeparador = new Regex(@"^\s*-{10,}\s*$");
        static readonly Regex RxTotal = new Regex(
            @"^\s*(\d+)\s+(?:upgrades?|updates?|atualiza\S*|pacotes?|packages?)\b.*(?:available|dispon.ve)",
            RegexOptions.IgnoreCase);
        static readonly Regex RxFimTabela = new Regex(
            @"^\s*\d+\s+(?:upgrades?|updates?|atualiza\S*|pacotes?|packages?)", RegexOptions.IgnoreCase);
        static readonly Regex RxPin = new Regex(
            @"^\s*(\d+)\s+(?:pacotes?|packages?)\S*\s.*(?:\bpins?\b|fixa)", RegexOptions.IgnoreCase);
        static readonly Regex RxExplicito = new Regex(
            @"explicit|expl.cit", RegexOptions.IgnoreCase);
        static readonly Regex RxId = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._+\-]*$");
        static readonly Regex RxFonte = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._\-]*$");
        static readonly Regex RxPeloFim = new Regex(
            @"^\s*(?<nome>.+?)\s+(?<id>[A-Za-z0-9][A-Za-z0-9._+\-]*)\s+(?<old>\S+)\s+(?<new>\S+)\s+(?<src>[A-Za-z0-9][A-Za-z0-9._\-]*)\s*$");
        static readonly Regex RxDesconhecida = new Regex(
            @"^(Unknown|Desconhecid[oa]|Indeterminad[oa]|N/A|\?)$", RegexOptions.IgnoreCase);
        static readonly Regex RxAnsi = new Regex(@"\x1B\[[0-?]*[ -/]*[@-~]");

        // Le a saida de "winget list --upgrade-available --include-unknown".
        public static ListaPendentes Interpretar(string saida, int codigo)
        {
            var lista = new ListaPendentes();
            lista.Codigo = codigo;
            bool ruim = false;
            bool naTabela = false;
            bool explicito = false;
            Match cab = null;
            int anunciados = 0;
            var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string texto = RxAnsi.Replace(saida ?? "", "");
            foreach (string bruta in texto.Replace("\r", "\n").Split('\n'))
            {
                string l = bruta.TrimEnd();
                string t = l.Trim();
                if (t.Length == 0 || Regex.IsMatch(t, @"^[-\\/|]$")) continue;

                Match mt = RxTotal.Match(l);
                if (mt.Success) anunciados = Math.Max(anunciados, int.Parse(mt.Groups[1].Value));
                Match mp = RxPin.Match(l);
                if (mp.Success) lista.Fixados = Math.Max(lista.Fixados, int.Parse(mp.Groups[1].Value));

                Match h = RxCabecalho.Match(l);
                if (h.Success) { cab = h; naTabela = false; continue; }
                if (RxSeparador.IsMatch(l))
                {
                    if (cab != null) naTabela = true; else ruim = true;
                    continue;
                }
                if (!naTabela)
                {
                    // A frase que abre a segunda tabela avisa que os pacotes
                    // abaixo so atualizam pedidos pelo id.
                    if (RxExplicito.IsMatch(l)) explicito = true;
                    continue;
                }
                if (RxFimTabela.IsMatch(l)) { naTabela = false; cab = null; continue; }

                var p = LerLinha(l, cab);
                if (p == null)
                {
                    // Id truncado, aviso no meio da tabela ou linha que nao
                    // entendi: a lista deixa de ser prova de nada.
                    ruim = true; naTabela = false; cab = null;
                    continue;
                }
                p.Explicito = explicito;
                if (vistos.Add(p.Chave)) lista.Pacotes.Add(p);
            }

            bool codigoOk = codigo == 0 || codigo == COD_NENHUM_PACOTE || codigo == COD_SEM_ATUALIZACAO;
            if (anunciados > lista.Pacotes.Count) ruim = true;
            lista.Confiavel = codigoOk && !ruim;
            return lista;
        }

        static PacotePendente LerLinha(string l, Match cab)
        {
            string nome = "", id = "", velha = "", nova = "", fonte = "";
            int i = cab.Groups["id"].Index, o = cab.Groups["old"].Index;
            int n = cab.Groups["new"].Index, f = cab.Groups["src"].Index;
            if (l.Length > f)
            {
                nome = l.Substring(0, i).Trim();
                id = l.Substring(i, o - i).Trim();
                velha = l.Substring(o, n - o).Trim();
                nova = l.Substring(n, f - n).Trim();
                fonte = l.Substring(f).Trim();
            }
            bool largo = false;
            foreach (char c in l) if (c > 0x7F) { largo = true; break; }
            if (largo || !Valido(id, velha, nova, fonte))
            {
                // Caracteres largos no nome deslocam as colunas; os quatro
                // ultimos campos nao tem espacos e sao lidos pelo fim.
                Match m = RxPeloFim.Match(l);
                if (m.Success)
                {
                    nome = m.Groups["nome"].Value.Trim();
                    id = m.Groups["id"].Value; velha = m.Groups["old"].Value;
                    nova = m.Groups["new"].Value; fonte = m.Groups["src"].Value;
                }
            }
            if (!Valido(id, velha, nova, fonte)) return null;
            return new PacotePendente
            {
                Nome = nome.Length > 0 ? nome : id,
                Id = id, Fonte = fonte, Versao = velha, Disponivel = nova,
                Desconhecida = RxDesconhecida.IsMatch(velha)
            };
        }

        static bool Valido(string id, string velha, string nova, string fonte)
        {
            return RxId.IsMatch(id) && RxFonte.IsMatch(fonte) && velha.Length > 0 && nova.Length > 0 &&
                !Truncado(id) && !Truncado(velha) && !Truncado(nova);
        }

        static bool Truncado(string s)
        {
            return s.EndsWith("...") || s.EndsWith("…");
        }

        // O App Installer vai por ultimo: atualiza-lo troca o proprio winget.
        public static List<PacotePendente> Ordenar(IEnumerable<PacotePendente> pacotes)
        {
            var antes = new List<PacotePendente>();
            var depois = new List<PacotePendente>();
            foreach (var p in pacotes)
            {
                if (string.Equals(p.Id, "Microsoft.AppInstaller", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.Id, "9NBLGGH4NNS1", StringComparison.OrdinalIgnoreCase))
                    depois.Add(p);
                else antes.Add(p);
            }
            antes.AddRange(depois);
            return antes;
        }

        // Texto do relatorio para o resultado de um pacote.
        public static string Situacao(int codigo)
        {
            if (codigo == 0) return "atualizado";
            if (codigo == COD_SEM_ATUALIZACAO || codigo == COD_NENHUM_PACOTE)
                return "sem atualização aplicável";
            if (codigo == COD_VERSAO_NAO_MAIS_NOVA)
                return "a versão oferecida não é mais nova que a instalada";
            if (EhReinicio(codigo)) return "atualizado; reinicie o Windows para concluir";
            if (codigo == COD_FIXADO) return "mantido: o pacote tem um pin que bloqueia a atualização";
            if (codigo == COD_SEM_SUPORTE_A_UPGRADE)
                return "o próprio aplicativo cuida da atualização (o winget não atualiza este pacote)";
            if (EhEmUso(codigo)) return "não atualizado: o programa estava em uso";
            if (EhRede(codigo)) return "não atualizado: falha de rede ou do serviço";
            return "falhou";
        }

        public static bool Concluido(int codigo)
        {
            return codigo == 0 || EhReinicio(codigo);
        }
    }
}
