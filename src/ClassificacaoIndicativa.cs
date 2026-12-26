using System;
using System.Collections.Generic;

namespace AutoInstall
{
    // Classificacao indicativa brasileira de cada jogo do catalogo.
    //
    // Fontes, conferidas em dezembro de 2026: pagina do jogo na Steam (Brasil)
    // e no Google Play (Brasil); League of Legends, pelo anuncio da Riot de
    // marco de 2026. Quando as lojas divergem vale a MAIS ALTA, porque o dado
    // serve para escolher jogo para crianca. As classificacoes mudam (o ECA
    // Digital elevou varias em 2026): tools\verificar-catalogo.ps1 acusa quando
    // uma loja passa a informar idade maior do que a desta tabela.
    public static class ClassificacaoIndicativa
    {
        public const string SEM = "?";

        public static readonly int[] Faixas = new int[] { 0, 6, 10, 12, 14, 16, 18 };

        static readonly Dictionary<string, string> Tabela =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Low
            { "lol", "18" }, { "valorant", SEM }, { "dota2", "18" }, { "tf2", "18" },
            { "brawlhalla", "18" }, { "stumbleguys", "16" }, { "albion", "16" },
            { "osu", SEM }, { "supertuxkart", "L" }, { "openttd", "L" },
            // Medium
            { "cs2", "18" }, { "apex", "18" }, { "overwatch", "12" }, { "warframe", "18" },
            { "warthunder", "18" }, { "pubg", "16" }, { "warzone", "18" },
            { "deltaforce", "18" }, { "pathofexile", "18" }, { "trackmania", "L" },
            // High
            { "marvelrivals", "18" }, { "thefinals", "14" }, { "haloinfinite", "16" },
            { "firstdescendant", "18" }, { "wutheringwaves", "18" }, { "infinitynikki", "18" },
            { "wherewindsmeet", "10" }, { "skate", "12" }, { "lostark", "16" },
            { "throneandliberty", "14" },
            // Populares sem Steam
            { "roblox", "16" }, { "freefire", "16" }, { "minecraft", "14" }, { "fortnite", "16" },
            { "fallguys", "6" }, { "rocketleague", "L" }, { "subwaysurfers", "16" },
            { "talkingtom2", "14" }, { "hillclimb", "18" }, { "clashroyale", "18" },
            { "clashofclans", "18" }, { "brawlstars", "18" }, { "cookierun", "L" },
            { "fruitninja", "L" }, { "jetpackjoyride", "10" }, { "pokemontcglive", "18" },
            { "supertux", "L" }, { "luanti", "12" }
        };

        // "L", "6"... "18"; SEM quando nao ha classificacao confirmada; null
        // quando o item nao e um jogo.
        public static string De(AppCatalogo app)
        {
            string c;
            return app != null && Tabela.TryGetValue(app.Chave, out c) ? c : null;
        }

        // Idade minima em anos (Livre = 0); null sem classificacao confirmada.
        public static int? Idade(AppCatalogo app)
        {
            string c = De(app);
            if (c == null || c == SEM) return null;
            return c == "L" ? 0 : int.Parse(c);
        }

        public static string Texto(AppCatalogo app)
        {
            string c = De(app);
            if (c == null) return "";
            if (c == SEM) return "classificação indicativa não confirmada";
            return c == "L" ? "classificação livre" : "classificação " + c + " anos";
        }

        public static string NomeFaixa(int anos)
        {
            return anos == 0 ? "Livre" : anos == 18 ? "18 anos (todos)" : "Até " + anos + " anos";
        }
    }
}
