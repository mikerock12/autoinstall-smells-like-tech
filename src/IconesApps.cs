using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;

namespace AutoInstall
{
    public class InfoDisco
    {
        public string Letra;
        public string Rotulo;
        public long LivreBytes;
        public bool Padrao;

        public string DescricaoMenu()
        {
            string livre = FormatarEspaco(LivreBytes);
            string detalhes = "";
            if (Padrao) detalhes = "Padrão";
            if (!string.IsNullOrEmpty(Rotulo))
                detalhes = detalhes.Length > 0 ? detalhes + " · " + Rotulo : Rotulo;
            if (livre.Length > 0)
                detalhes = detalhes.Length > 0 ? detalhes + " — " + livre + " livres" : livre + " livres";
            return detalhes.Length > 0
                ? string.Format("Disco {0}: ({1})", Letra, detalhes)
                : string.Format("Disco {0}:", Letra);
        }

        static string FormatarEspaco(long bytes)
        {
            if (bytes <= 0) return "";
            double gb = bytes / 1073741824.0;
            if (gb >= 1024.0)
                return string.Format(CultureInfo.GetCultureInfo("pt-BR"), "{0:0.#} TB", gb / 1024.0);
            if (gb >= 10.0)
                return string.Format(CultureInfo.GetCultureInfo("pt-BR"), "{0:0} GB", gb);
            return string.Format(CultureInfo.GetCultureInfo("pt-BR"), "{0:0.#} GB", gb);
        }
    }

    // Descobre discos locais NTFS prontos para instalacao de programas.
    // Unidades virtuais/nuvem montadas como FAT32 (ex.: Google Drive em G:\)
    // sao ignoradas automaticamente, e o disco C: fica sempre como padrao.
    public static class DiscosInstalacao
    {
        public static List<InfoDisco> Listar()
        {
            var lista = new List<InfoDisco>();
            var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                        if (!string.Equals(d.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase)) continue;
                        if (string.IsNullOrEmpty(d.Name)) continue;
                        string letra = char.ToUpperInvariant(d.Name[0]).ToString();
                        if (letra[0] < 'A' || letra[0] > 'Z') continue;
                        if (!vistos.Add(letra)) continue;

                        var info = new InfoDisco();
                        info.Letra = letra;
                        info.Rotulo = d.VolumeLabel == null ? "" : d.VolumeLabel.Trim();
                        info.LivreBytes = d.AvailableFreeSpace;
                        info.Padrao = string.Equals(letra, "C", StringComparison.OrdinalIgnoreCase);
                        lista.Add(info);
                    }
                    catch { }
                }
            }
            catch { }

            if (!vistos.Contains("C"))
            {
                var padrao = new InfoDisco();
                padrao.Letra = "C";
                padrao.Rotulo = "Sistema";
                padrao.LivreBytes = 0;
                padrao.Padrao = true;
                lista.Insert(0, padrao);
            }

            lista.Sort(delegate(InfoDisco a, InfoDisco b)
            {
                if (a.Padrao && !b.Padrao) return -1;
                if (!a.Padrao && b.Padrao) return 1;
                return string.Compare(a.Letra, b.Letra, StringComparison.OrdinalIgnoreCase);
            });
            return lista;
        }
    }

    // Icones vetoriais proprios (28x28 e 20x20) para todos os aplicativos
    // do catalogo: funcionam 100% offline em maquinas recem-formatadas, com
    // cache em memoria e anti-aliasing GDI+.
    public static class IconesApps
    {
        public const int TAMANHO = 28;
        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Bitmap> cachePequeno = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

        public static Bitmap Obter(string chave)
        {
            string k = string.IsNullOrEmpty(chave) ? "" : chave;
            Bitmap bmp;
            if (cache.TryGetValue(k, out bmp)) return bmp;
            bmp = Renderizar(k, TAMANHO);
            cache[k] = bmp;
            return bmp;
        }

        public static Bitmap ObterPequeno(string chave)
        {
            string k = string.IsNullOrEmpty(chave) ? "" : chave;
            Bitmap bmp;
            if (cachePequeno.TryGetValue(k, out bmp)) return bmp;
            Bitmap grande = Obter(k);
            bmp = new Bitmap(20, 20, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawImage(grande, 0, 0, 20, 20);
            }
            cachePequeno[k] = bmp;
            return bmp;
        }

        static Bitmap Renderizar(string chave, int tam)
        {
            // Desenha sempre num canvas logico de 28x28 com antialiasing suave.
            var bmp = new Bitmap(tam, tam, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                if (tam != 28)
                {
                    float esc = tam / 28f;
                    g.ScaleTransform(esc, esc);
                }
                DesenharPorChave(g, chave.ToLowerInvariant());
            }
            return bmp;
        }

        static void DesenharPorChave(Graphics g, string k)
        {
            switch (k)
            {
                // ---- Navegadores ----
                case "chrome":
                    DesenharChrome(g);
                    return;
                case "firefox":
                    DesenharFirefox(g);
                    return;
                case "brave":
                    FundoTile(g, Cor(251, 84, 43), Cor(215, 42, 24));
                    Poligono(g, Color.White, 14, 5, 22, 9, 20, 19, 14, 23, 8, 19, 6, 9);
                    Poligono(g, Cor(251, 84, 43), 10, 12, 14, 15, 18, 12, 14, 20);
                    return;
                case "edge":
                    DesenharEdge(g);
                    return;
                case "vivaldi":
                    FundoTile(g, Cor(239, 57, 57), Cor(196, 30, 30));
                    Circulo(g, Color.White, 14, 14, 9.5f);
                    Poligono(g, Cor(220, 42, 42), 9, 9.5f, 12.2f, 9.5f, 14.5f, 16.5f, 17, 9.5f, 19.6f, 9.5f, 15.2f, 20.5f, 12.8f, 20.5f);
                    return;

                // ---- Compactadores ----
                case "7zip":
                    FundoTile(g, Cor(30, 33, 40), Cor(18, 20, 26));
                    Retangulo(g, Color.White, 13.5f, 4.5f, 10.5f, 19, 3);
                    Texto(g, "7", 8.5f, true, Color.White, new RectangleF(3, 4, 11, 20));
                    Texto(g, "z", 8.5f, true, Cor(20, 22, 28), new RectangleF(13.5f, 4, 10.5f, 20));
                    return;
                case "winrar":
                    FundoTile(g, Cor(35, 38, 48), Cor(22, 24, 32));
                    Retangulo(g, Cor(168, 48, 160), 5, 5, 18, 5, 1.5f);
                    Retangulo(g, Cor(42, 118, 210), 5, 11.5f, 18, 5, 1.5f);
                    Retangulo(g, Cor(52, 168, 72), 5, 18, 18, 5, 1.5f);
                    Retangulo(g, Cor(230, 185, 45), 11.5f, 4.5f, 5, 19, 1);
                    return;
                case "peazip":
                    FundoTile(g, Cor(76, 175, 80), Cor(46, 125, 50));
                    Circulo(g, Cor(220, 250, 210), 10, 17, 3.8f);
                    Circulo(g, Cor(220, 250, 210), 15, 13, 3.8f);
                    Circulo(g, Cor(220, 250, 210), 19, 9.5f, 3.2f);
                    return;

                // ---- Editores de texto e documentos ----
                case "notepadpp":
                    FundoTile(g, Cor(144, 204, 86), Cor(90, 155, 52));
                    Retangulo(g, Color.White, 6, 5, 15, 18, 2.5f);
                    Linha(g, Cor(70, 135, 42), 1.8f, 9, 10, 18, 10);
                    Linha(g, Cor(70, 135, 42), 1.8f, 9, 14, 16, 14);
                    Texto(g, "++", 7.2f, true, Cor(45, 105, 28), new RectangleF(10, 14.5f, 14, 9));
                    return;
                case "office365":
                    FundoTile(g, Cor(235, 76, 36), Cor(190, 42, 22));
                    using (var pen = new Pen(Color.White, 3.2f))
                    {
                        pen.LineJoin = LineJoin.Round;
                        g.DrawPolygon(pen, new PointF[]
                        {
                            new PointF(14, 6), new PointF(21, 9.5f), new PointF(21, 18.5f),
                            new PointF(14, 22), new PointF(7, 18.5f), new PointF(7, 9.5f)
                        });
                    }
                    Retangulo(g, Cor(255, 200, 110), 11, 11, 6, 6, 1.5f);
                    return;
                case "libreoffice":
                    FundoTile(g, Cor(45, 52, 62), Cor(28, 32, 40));
                    Poligono(g, Color.White, 7, 5, 16, 5, 21, 10, 21, 23, 7, 23);
                    Poligono(g, Cor(120, 200, 80), 17, 5, 21, 5, 21, 9);
                    Linha(g, Cor(45, 52, 62), 1.5f, 10, 12, 18, 12);
                    Linha(g, Cor(45, 52, 62), 1.5f, 10, 16, 18, 16);
                    Linha(g, Cor(45, 52, 62), 1.5f, 10, 20, 15, 20);
                    return;
                case "onlyoffice":
                    FundoTile(g, Cor(36, 42, 54), Cor(24, 28, 38));
                    Poligono(g, Cor(255, 111, 61), 14, 5, 22, 9, 14, 13, 6, 9);
                    Poligono(g, Cor(140, 198, 63), 14, 10.5f, 22, 14.5f, 14, 18.5f, 6, 14.5f);
                    Poligono(g, Cor(68, 170, 240), 14, 16, 22, 20, 14, 24, 6, 20);
                    return;

                // ---- PDF e digitalizacao ----
                case "acrobat":
                    FundoTile(g, Cor(226, 35, 26), Cor(175, 18, 14));
                    using (var pen = new Pen(Color.White, 2.2f))
                    {
                        g.DrawBezier(pen, 13, 7, 15, 14, 11, 20, 8, 21);
                        g.DrawBezier(pen, 13, 7, 15, 14, 18, 18, 21, 17);
                        g.DrawBezier(pen, 8, 21, 12, 16, 17, 16, 21, 17);
                    }
                    return;
                case "sumatrapdf":
                    FundoTile(g, Cor(250, 205, 32), Cor(220, 165, 14));
                    Retangulo(g, Cor(35, 35, 38), 5, 5, 4, 18, 1);
                    Texto(g, "PDF", 6.5f, true, Cor(30, 30, 34), new RectangleF(8.5f, 7, 16, 14));
                    return;
                case "pdf24":
                    FundoTile(g, Cor(45, 125, 220), Cor(28, 86, 170));
                    Retangulo(g, Cor(232, 58, 48), 5, 5, 18, 7, 2);
                    Texto(g, "24", 8.5f, true, Color.White, new RectangleF(4, 11, 20, 13));
                    return;
                case "naps2":
                    FundoTile(g, Cor(36, 134, 212), Cor(20, 92, 164));
                    Retangulo(g, Color.White, 6, 7, 16, 14, 2);
                    Linha(g, Cor(60, 210, 255), 2.4f, 5, 14, 23, 14);
                    return;

                // ---- Comunicacao ----
                case "whatsapp":
                    FundoCirculo(g, Cor(37, 211, 102), Cor(22, 168, 76));
                    Poligono(g, Cor(22, 168, 76), 5, 23, 7, 18, 11, 21);
                    using (var pen = new Pen(Color.White, 2.8f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawArc(pen, 9, 9, 10, 10, 40, 195);
                    }
                    return;
                case "telegram":
                    FundoCirculo(g, Cor(42, 171, 238), Cor(28, 138, 205));
                    Poligono(g, Color.White, 7, 14, 21, 8.5f, 18.2f, 20.5f, 13.6f, 16.5f, 11, 18.8f, 11.4f, 15.2f);
                    return;
                case "signal":
                    FundoTile(g, Cor(58, 118, 240), Cor(38, 86, 208));
                    Circulo(g, Color.White, 14, 13.5f, 7.2f);
                    Poligono(g, Color.White, 7.5f, 21, 9, 16.5f, 12.8f, 19.5f);
                    return;
                case "discord":
                    FundoTile(g, Cor(88, 101, 242), Cor(68, 78, 208));
                    Retangulo(g, Color.White, 6.5f, 9, 15, 10, 4.5f);
                    Circulo(g, Cor(88, 101, 242), 11, 14, 1.8f);
                    Circulo(g, Cor(88, 101, 242), 17, 14, 1.8f);
                    return;
                case "zoom":
                    FundoTile(g, Cor(45, 140, 255), Cor(24, 104, 220));
                    Retangulo(g, Color.White, 6, 9.5f, 11.5f, 9, 2.5f);
                    Poligono(g, Color.White, 18, 12, 22.5f, 9.5f, 22.5f, 18.5f, 18, 16);
                    return;
                case "teams":
                    FundoTile(g, Cor(98, 100, 167), Cor(70, 71, 135));
                    Circulo(g, Cor(165, 168, 235), 19.5f, 9.5f, 3);
                    Retangulo(g, Cor(123, 125, 205), 15, 13.5f, 8.5f, 8.5f, 2.5f);
                    Retangulo(g, Cor(75, 76, 150), 4.5f, 8, 12.5f, 12.5f, 2.5f);
                    Texto(g, "T", 8.5f, true, Color.White, new RectangleF(4.5f, 8, 12.5f, 12.5f));
                    return;
                case "thunderbird":
                    FundoCirculo(g, Cor(42, 135, 225), Cor(24, 78, 168));
                    Retangulo(g, Color.White, 8, 11, 12, 9, 1.5f);
                    Linha(g, Cor(42, 135, 225), 1.5f, 8.5f, 11.5f, 14, 16);
                    Linha(g, Cor(42, 135, 225), 1.5f, 19.5f, 11.5f, 14, 16);
                    using (var pen = new Pen(Cor(125, 215, 255), 2.4f))
                        g.DrawArc(pen, 5, 5, 18, 18, 195, 150);
                    return;

                // ---- Produtividade ----
                case "obsidian":
                    FundoTile(g, Cor(46, 32, 76), Cor(26, 18, 48));
                    Poligono(g, Cor(158, 108, 245), 14, 4.5f, 21, 11, 18, 22.5f, 10, 21, 7, 12.5f);
                    Poligono(g, Cor(112, 68, 205), 14, 4.5f, 21, 11, 14, 15);
                    return;
                case "joplin":
                    FundoTile(g, Cor(18, 120, 216), Cor(12, 82, 168));
                    Texto(g, "J", 12f, true, Color.White, new RectangleF(2, 3, 24, 22));
                    return;
                case "notion":
                    FundoTile(g, Color.White, Cor(232, 234, 238));
                    using (var pen = new Pen(Cor(28, 30, 34), 1.8f))
                        g.DrawRectangle(pen, 5, 5, 18, 18);
                    Texto(g, "N", 10.5f, true, Cor(24, 26, 30), new RectangleF(4, 4, 20, 20));
                    return;

                // ---- Nuvem ----
                case "googledrive":
                    FundoTile(g, Cor(32, 36, 44), Cor(22, 25, 32));
                    Poligono(g, Cor(52, 168, 83), 11, 6, 14.5f, 6, 9, 21, 5.5f, 17);
                    Poligono(g, Cor(251, 188, 5), 11, 6, 17, 6, 22.5f, 17, 17.5f, 17);
                    Poligono(g, Cor(66, 133, 244), 9, 17, 22.5f, 17, 20, 21.5f, 7, 21.5f);
                    return;
                case "onedrive":
                    FundoTile(g, Cor(24, 118, 216), Cor(12, 78, 172));
                    Circulo(g, Cor(145, 215, 255), 11.5f, 13.5f, 4.8f);
                    Circulo(g, Color.White, 16.5f, 15, 4.5f);
                    Retangulo(g, Color.White, 8, 15, 12, 4.5f, 2);
                    return;
                case "dropbox":
                    FundoTile(g, Cor(0, 97, 255), Cor(0, 72, 204));
                    Poligono(g, Color.White, 10, 7, 14, 10, 10, 13, 6, 10);
                    Poligono(g, Color.White, 18, 7, 22, 10, 18, 13, 14, 10);
                    Poligono(g, Color.White, 10, 14, 14, 17, 10, 20, 6, 17);
                    Poligono(g, Color.White, 18, 14, 22, 17, 18, 20, 14, 17);
                    return;
                case "syncthing":
                    FundoCirculo(g, Cor(42, 168, 222), Cor(18, 122, 178));
                    using (var pen = new Pen(Color.White, 1.8f))
                    {
                        g.DrawEllipse(pen, 6.5f, 6.5f, 15, 15);
                        g.DrawLine(pen, 9, 14, 17, 10);
                        g.DrawLine(pen, 9, 14, 17, 18);
                    }
                    Circulo(g, Color.White, 9, 14, 2.2f);
                    Circulo(g, Color.White, 17, 10, 2.2f);
                    Circulo(g, Color.White, 17, 18, 2.2f);
                    return;

                // ---- Estudos ----
                case "anki":
                    FundoTile(g, Cor(36, 44, 58), Cor(22, 28, 38));
                    Estrela(g, Cor(66, 175, 255), 14, 14, 9.5f, 4.2f);
                    return;
                case "calibre":
                    FundoTile(g, Cor(126, 78, 42), Cor(88, 52, 26));
                    Retangulo(g, Cor(240, 198, 110), 6, 6, 4.5f, 16, 1);
                    Retangulo(g, Cor(220, 100, 60), 11.5f, 5, 4.5f, 17, 1);
                    Retangulo(g, Cor(95, 185, 145), 17, 7, 5, 15, 1);
                    return;
                case "zotero":
                    FundoTile(g, Cor(204, 41, 54), Cor(160, 24, 36));
                    Texto(g, "Z", 12f, true, Color.White, new RectangleF(2, 3, 24, 22));
                    return;
                case "geogebra":
                    FundoTile(g, Cor(245, 247, 252), Cor(218, 224, 236));
                    using (var pen = new Pen(Cor(90, 96, 120), 1.6f))
                        g.DrawEllipse(pen, 6, 8, 16, 12);
                    Circulo(g, Cor(102, 102, 220), 11, 8.5f, 2.2f);
                    Circulo(g, Cor(102, 102, 220), 20.5f, 11.5f, 2.2f);
                    Circulo(g, Cor(102, 102, 220), 15, 19.5f, 2.2f);
                    Circulo(g, Cor(102, 102, 220), 7, 15.5f, 2.2f);
                    return;

                // ---- Desenvolvimento ----
                case "vscode":
                    FundoTile(g, Cor(24, 40, 68), Cor(14, 24, 44));
                    Poligono(g, Cor(0, 152, 255), 18, 5, 22.5f, 7.5f, 22.5f, 20.5f, 18, 23, 7, 10.5f, 9.5f, 8.5f);
                    Poligono(g, Cor(36, 186, 255), 18, 5, 7, 17.5f, 9.5f, 19.5f, 18, 11.5f);
                    return;
                case "git":
                    FundoTile(g, Cor(240, 80, 50), Cor(204, 54, 30));
                    Linha(g, Color.White, 2f, 11, 8, 11, 20);
                    Linha(g, Color.White, 2f, 11, 12, 18, 15);
                    Circulo(g, Color.White, 11, 8.5f, 2.3f);
                    Circulo(g, Color.White, 11, 19.5f, 2.3f);
                    Circulo(g, Color.White, 18, 15, 2.3f);
                    return;
                case "node":
                    FundoTile(g, Cor(62, 134, 61), Cor(40, 96, 40));
                    Texto(g, "JS", 9.5f, true, Color.White, new RectangleF(2, 4, 24, 20));
                    return;
                case "python":
                    FundoTile(g, Cor(32, 40, 56), Cor(22, 28, 40));
                    Retangulo(g, Cor(55, 118, 171), 8, 5, 10, 9, 3.5f);
                    Retangulo(g, Cor(255, 211, 67), 10, 14, 10, 9, 3.5f);
                    Circulo(g, Color.White, 11, 8, 1.3f);
                    Circulo(g, Cor(32, 40, 56), 17, 20, 1.3f);
                    return;
                case "innosetup":
                    FundoTile(g, Cor(42, 98, 176), Cor(24, 64, 128));
                    Retangulo(g, Cor(220, 236, 255), 6, 7, 16, 14, 2);
                    Poligono(g, Cor(42, 98, 176), 14, 10, 18, 14.5f, 15.5f, 14.5f, 15.5f, 18.5f, 12.5f, 18.5f, 12.5f, 14.5f, 10, 14.5f);
                    return;
                case "terminal":
                    FundoTile(g, Cor(46, 50, 60), Cor(24, 26, 32));
                    Retangulo(g, Cor(80, 86, 102), 5, 5, 18, 4.5f, 1.5f);
                    Texto(g, ">_", 8.8f, true, Color.White, new RectangleF(4, 10, 20, 14));
                    return;
                case "pwsh":
                    FundoTile(g, Cor(20, 74, 158), Cor(12, 48, 112));
                    Texto(g, ">_", 9.2f, true, Color.White, new RectangleF(3, 5, 22, 18));
                    return;
                case "githubdesktop":
                    FundoCirculo(g, Cor(126, 72, 198), Cor(88, 44, 152));
                    Circulo(g, Color.White, 14, 15, 6.2f);
                    Poligono(g, Color.White, 9, 12, 9.5f, 7.5f, 12.5f, 10);
                    Poligono(g, Color.White, 19, 12, 18.5f, 7.5f, 15.5f, 10);
                    return;
                case "githubcli":
                    FundoTile(g, Cor(36, 41, 47), Cor(20, 24, 28));
                    Texto(g, "gh", 9.2f, true, Cor(125, 215, 255), new RectangleF(2, 4, 24, 20));
                    return;
                case "dbeaver":
                    FundoTile(g, Cor(114, 82, 62), Cor(78, 54, 40));
                    using (var pen = new Pen(Color.White, 1.7f))
                    {
                        g.DrawEllipse(pen, 7.5f, 6.5f, 13, 4.5f);
                        g.DrawLine(pen, 7.5f, 8.8f, 7.5f, 19);
                        g.DrawLine(pen, 20.5f, 8.8f, 20.5f, 19);
                        g.DrawArc(pen, 7.5f, 16.5f, 13, 4.5f, 0, 180);
                    }
                    return;
                case "postman":
                    FundoCirculo(g, Cor(255, 108, 55), Cor(222, 78, 28));
                    Circulo(g, Color.White, 14, 14, 6.5f);
                    Poligono(g, Cor(255, 108, 55), 10, 17, 17, 10, 18.5f, 11.5f, 11.5f, 18.5f);
                    return;

                // ---- Editores de imagem ----
                case "paintnet":
                    FundoTile(g, Cor(42, 138, 224), Cor(24, 96, 178));
                    Poligono(g, Cor(255, 206, 68), 6, 20, 12, 11, 18, 20);
                    Poligono(g, Cor(112, 220, 128), 12, 20, 17.5f, 13, 22, 20);
                    Circulo(g, Color.White, 19, 9, 2.4f);
                    return;
                case "gimp":
                    FundoTile(g, Cor(98, 92, 82), Cor(62, 58, 52));
                    Circulo(g, Cor(235, 228, 212), 13.5f, 14.5f, 6.5f);
                    Circulo(g, Cor(36, 36, 40), 11.5f, 13, 1.6f);
                    Circulo(g, Cor(36, 36, 40), 15.8f, 13, 1.6f);
                    Linha(g, Cor(240, 150, 48), 2.5f, 17, 17, 23, 22);
                    return;
                case "inkscape":
                    FundoTile(g, Cor(40, 44, 52), Cor(22, 24, 30));
                    Poligono(g, Color.White, 14, 5, 22.5f, 14, 14, 22.5f, 5.5f, 14);
                    Poligono(g, Cor(28, 32, 40), 14, 7.5f, 20, 14, 14, 19.5f, 8, 14);
                    Poligono(g, Color.White, 14, 8.5f, 17.5f, 12.5f, 15.5f, 12, 14, 13.5f, 12.2f, 12, 10.5f, 12.5f);
                    return;
                case "irfanview":
                    FundoTile(g, Cor(214, 48, 42), Cor(158, 26, 22));
                    Circulo(g, Color.White, 14, 14, 7.2f);
                    Circulo(g, Cor(32, 34, 40), 14, 14, 3.8f);
                    Circulo(g, Color.White, 15.6f, 12.4f, 1.2f);
                    return;
                case "krita":
                    FundoCirculo(g, Cor(226, 56, 152), Cor(66, 152, 238));
                    Linha(g, Cor(42, 42, 48), 3f, 8, 8, 18, 18);
                    Circulo(g, Color.White, 19.5f, 19.5f, 2.5f);
                    return;
                case "darktable":
                    FundoCirculo(g, Cor(42, 45, 52), Cor(24, 26, 32));
                    Circulo(g, Cor(232, 72, 62), 14, 8, 2.4f);
                    Circulo(g, Cor(246, 182, 48), 19.2f, 11, 2.4f);
                    Circulo(g, Cor(76, 196, 106), 19.2f, 17, 2.4f);
                    Circulo(g, Cor(62, 156, 238), 14, 20, 2.4f);
                    Circulo(g, Cor(168, 92, 230), 8.8f, 17, 2.4f);
                    Circulo(g, Cor(240, 126, 54), 8.8f, 11, 2.4f);
                    return;

                // ---- Video, audio e codecs ----
                case "vlc":
                    FundoTile(g, Cor(38, 30, 24), Cor(24, 18, 14));
                    Poligono(g, Cor(255, 136, 0), 12.2f, 5, 15.8f, 5, 20.5f, 21.5f, 7.5f, 21.5f);
                    Poligono(g, Color.White, 11.2f, 9.5f, 16.8f, 9.5f, 17.8f, 12.8f, 10.2f, 12.8f);
                    Poligono(g, Color.White, 9.5f, 15.8f, 18.5f, 15.8f, 19.5f, 18.8f, 8.5f, 18.8f);
                    Retangulo(g, Cor(255, 136, 0), 5.5f, 20.5f, 17, 2.6f, 1);
                    return;
                case "klite":
                    FundoTile(g, Cor(42, 74, 136), Cor(26, 46, 94));
                    Poligono(g, Cor(255, 176, 46), 10, 7.5f, 20.5f, 14, 10, 20.5f);
                    return;
                case "obs":
                    FundoCirculo(g, Cor(34, 36, 42), Cor(14, 16, 20));
                    using (var pen = new Pen(Color.White, 2.2f))
                    {
                        g.DrawArc(pen, 8, 6, 10, 10, 180, 220);
                        g.DrawArc(pen, 11, 11, 10, 10, 300, 220);
                        g.DrawArc(pen, 6, 12, 10, 10, 60, 220);
                    }
                    return;
                case "shotcut":
                    FundoTile(g, Cor(22, 104, 146), Cor(14, 72, 108));
                    Retangulo(g, Color.White, 5.5f, 6, 5.5f, 16, 1.5f);
                    Retangulo(g, Cor(126, 214, 245), 13, 6, 9.5f, 16, 1.5f);
                    return;
                case "handbrake":
                    FundoTile(g, Cor(228, 124, 34), Cor(182, 82, 18));
                    Circulo(g, Cor(255, 222, 92), 14, 16, 6.2f);
                    Poligono(g, Cor(86, 196, 86), 14, 5, 17.5f, 10, 14, 9, 10.5f, 10);
                    return;
                case "kdenlive":
                    FundoTile(g, Cor(38, 66, 108), Cor(24, 42, 74));
                    Linha(g, Cor(245, 92, 72), 2.2f, 14, 5, 14, 23);
                    Retangulo(g, Cor(112, 196, 255), 5.5f, 9, 7, 3.2f, 1);
                    Retangulo(g, Cor(112, 196, 255), 5.5f, 14, 5.5f, 3.2f, 1);
                    Poligono(g, Color.White, 16.5f, 9.5f, 22.5f, 14, 16.5f, 18.5f);
                    return;

                // ---- Musica e audio ----
                case "audacity":
                    FundoTile(g, Cor(30, 66, 152), Cor(18, 42, 106));
                    using (var pen = new Pen(Cor(125, 188, 255), 2.2f))
                        g.DrawArc(pen, 6, 6, 16, 16, 180, 180);
                    Linha(g, Cor(255, 188, 42), 2f, 9, 16, 11.5f, 12);
                    Linha(g, Cor(255, 120, 36), 2f, 11.5f, 12, 14, 19);
                    Linha(g, Cor(255, 188, 42), 2f, 14, 19, 16.5f, 11);
                    Linha(g, Cor(255, 120, 36), 2f, 16.5f, 11, 19, 16);
                    return;
                case "musescore":
                    FundoTile(g, Cor(26, 118, 206), Cor(16, 82, 158));
                    Circulo(g, Color.White, 11, 18.5f, 3);
                    Linha(g, Color.White, 2.2f, 13.5f, 18, 13.5f, 8);
                    Linha(g, Color.White, 2.4f, 13.5f, 8, 20, 10.5f);
                    return;
                case "spotify":
                    FundoCirculo(g, Cor(30, 215, 96), Cor(22, 168, 74));
                    using (var pen = new Pen(Cor(16, 24, 18), 2f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawArc(pen, 6, 8, 16, 10, 215, 110);
                        g.DrawArc(pen, 7.5f, 11.8f, 13, 8, 215, 110);
                        g.DrawArc(pen, 9, 15.2f, 10, 6, 215, 110);
                    }
                    return;
                case "foobar2000":
                    FundoTile(g, Cor(50, 54, 62), Cor(28, 30, 36));
                    Circulo(g, Color.White, 14, 13.5f, 7.2f);
                    Circulo(g, Cor(28, 30, 36), 11.5f, 13, 1.8f);
                    Circulo(g, Cor(28, 30, 36), 16.5f, 13, 1.8f);
                    Linha(g, Cor(28, 30, 36), 1.4f, 12, 17.5f, 16, 17.5f);
                    return;

                // ---- 3D, CAD e eletronica ----
                case "blender":
                    FundoTile(g, Cor(38, 42, 52), Cor(24, 26, 34));
                    Linha(g, Cor(245, 121, 0), 2.8f, 6.5f, 11, 14, 11);
                    Linha(g, Cor(245, 121, 0), 2.8f, 8, 19, 14, 14.5f);
                    Circulo(g, Cor(245, 121, 0), 15.8f, 15, 5.8f);
                    Circulo(g, Color.White, 15.8f, 15, 3.2f);
                    Circulo(g, Cor(38, 128, 216), 15.8f, 15, 2f);
                    return;
                case "freecad":
                    FundoTile(g, Cor(42, 52, 74), Cor(26, 32, 48));
                    Retangulo(g, Cor(220, 56, 56), 6, 6, 9, 16, 1.5f);
                    Retangulo(g, Cor(220, 56, 56), 6, 6, 14, 4.5f, 1.5f);
                    Retangulo(g, Cor(220, 56, 56), 6, 12, 12, 4, 1.5f);
                    Circulo(g, Cor(76, 158, 240), 19, 18.5f, 4);
                    return;
                case "kicad":
                    FundoTile(g, Cor(46, 72, 148), Cor(30, 48, 108));
                    Texto(g, "Ki", 10f, true, Color.White, new RectangleF(2, 4, 24, 20));
                    Circulo(g, Cor(255, 130, 46), 21, 7.5f, 2.2f);
                    return;
                case "cura":
                    FundoTile(g, Cor(22, 114, 232), Cor(14, 80, 184));
                    Texto(g, "C", 12.5f, true, Color.White, new RectangleF(2, 3, 24, 22));
                    return;

                // ---- Jogos ----
                case "steam":
                    FundoCirculo(g, Cor(27, 62, 108), Cor(16, 34, 62));
                    Linha(g, Color.White, 2.6f, 6, 18, 13, 18);
                    Linha(g, Color.White, 2.6f, 13, 18, 18, 11.5f);
                    Circulo(g, Color.White, 18, 11.5f, 3.6f);
                    Circulo(g, Cor(27, 62, 108), 18, 11.5f, 1.7f);
                    Circulo(g, Color.White, 12.5f, 18, 2.4f);
                    return;
                case "epicgames":
                    FundoTile(g, Cor(44, 46, 52), Cor(20, 22, 26));
                    Poligono(g, Color.White, 7, 5, 21, 5, 21, 18, 14, 23, 7, 18);
                    Texto(g, "E", 10f, true, Cor(24, 26, 30), new RectangleF(6, 5, 16, 15));
                    return;
                case "gog":
                    FundoTile(g, Cor(126, 46, 186), Cor(86, 26, 138));
                    Texto(g, "GOG", 6.2f, true, Color.White, new RectangleF(1, 5, 26, 18));
                    return;
                case "googleplaygames":
                    FundoTile(g, Cor(250, 252, 254), Cor(214, 222, 230));
                    Poligono(g, Cor(40, 150, 90), 9, 6, 22, 14, 9, 22);
                    Circulo(g, Color.White, 13, 14, 2.4f);
                    return;
                case "bluestacks":
                    FundoTile(g, Cor(36, 92, 200), Cor(18, 40, 110));
                    Poligono(g, Cor(120, 210, 120), 14, 5, 23, 10, 14, 15, 5, 10);
                    Poligono(g, Cor(250, 200, 70), 5, 14, 14, 19, 23, 14, 14, 24);
                    return;
                case "playnite":
                    FundoTile(g, Cor(236, 98, 42), Cor(178, 56, 24));
                    Poligono(g, Color.White, 10, 7, 21, 14, 10, 21);
                    return;

                // ---- Jogos gratuitos: ladrilhos proprios com a sigla (sem logotipos) ----
                case "roblox": Jogo(g, "RBX", Cor(120, 126, 138), Cor(44, 48, 58)); return;
                case "freefire": Jogo(g, "FF", Cor(255, 150, 30), Cor(150, 40, 20)); return;
                case "minecraft": Jogo(g, "MC", Cor(110, 170, 70), Cor(92, 64, 40)); return;
                case "fortnite": Jogo(g, "FN", Cor(120, 90, 230), Cor(40, 110, 220)); return;
                case "fallguys": Jogo(g, "FG", Cor(255, 120, 190), Cor(90, 150, 240)); return;
                case "rocketleague": Jogo(g, "RL", Cor(40, 130, 230), Cor(16, 44, 110)); return;
                case "subwaysurfers": Jogo(g, "SUB", Cor(250, 180, 30), Cor(30, 120, 190)); return;
                case "talkingtom2": Jogo(g, "TOM", Cor(150, 156, 170), Cor(80, 160, 90)); return;
                case "hillclimb": Jogo(g, "HCR", Cor(220, 60, 50), Cor(90, 130, 50)); return;
                case "clashroyale": Jogo(g, "CR", Cor(60, 120, 230), Cor(130, 40, 60)); return;
                case "clashofclans": Jogo(g, "CoC", Cor(240, 180, 60), Cor(120, 70, 30)); return;
                case "brawlstars": Jogo(g, "BS", Cor(250, 200, 40), Cor(190, 40, 120)); return;
                case "cookierun": Jogo(g, "CK", Cor(210, 140, 80), Cor(130, 70, 40)); return;
                case "fruitninja": Jogo(g, "FJ", Cor(230, 60, 60), Cor(90, 160, 50)); return;
                case "jetpackjoyride": Jogo(g, "JJ", Cor(240, 150, 50), Cor(90, 90, 110)); return;
                case "pokemontcglive": Jogo(g, "TCG", Cor(60, 110, 210), Cor(210, 170, 40)); return;
                case "supertux": Jogo(g, "STX", Cor(70, 150, 220), Cor(30, 60, 110)); return;
                case "luanti": Jogo(g, "LU", Cor(80, 170, 110), Cor(50, 90, 130)); return;
                case "lol": Jogo(g, "LoL", Cor(196, 152, 62), Cor(20, 52, 78)); return;
                case "valorant": Jogo(g, "VAL", Cor(255, 82, 92), Cor(150, 24, 42)); return;
                case "dota2": Jogo(g, "D2", Cor(196, 58, 38), Cor(92, 20, 16)); return;
                case "tf2": Jogo(g, "TF2", Cor(206, 112, 46), Cor(122, 58, 24)); return;
                case "brawlhalla": Jogo(g, "BH", Cor(66, 140, 230), Cor(28, 66, 150)); return;
                case "stumbleguys": Jogo(g, "SG", Cor(255, 190, 48), Cor(232, 112, 24)); return;
                case "albion": Jogo(g, "AO", Cor(168, 116, 62), Cor(86, 52, 26)); return;
                case "osu": Jogo(g, "osu", Cor(255, 120, 184), Cor(206, 56, 132)); return;
                case "supertuxkart": Jogo(g, "STK", Cor(70, 170, 92), Cor(26, 104, 58)); return;
                case "openttd": Jogo(g, "TTD", Cor(92, 130, 168), Cor(44, 72, 104)); return;
                case "cs2": Jogo(g, "CS2", Cor(240, 170, 52), Cor(52, 60, 82)); return;
                case "apex": Jogo(g, "APX", Cor(218, 54, 44), Cor(112, 18, 18)); return;
                case "overwatch": Jogo(g, "OW", Cor(250, 156, 40), Cor(72, 78, 92)); return;
                case "warframe": Jogo(g, "WF", Cor(84, 152, 176), Cor(24, 52, 72)); return;
                case "warthunder": Jogo(g, "WT", Cor(182, 46, 40), Cor(58, 60, 56)); return;
                case "pubg": Jogo(g, "PUB", Cor(242, 170, 30), Cor(142, 84, 12)); return;
                case "warzone": Jogo(g, "WZ", Cor(108, 150, 84), Cor(34, 48, 34)); return;
                case "deltaforce": Jogo(g, "DF", Cor(42, 190, 140), Cor(14, 70, 62)); return;
                case "pathofexile": Jogo(g, "PoE", Cor(142, 96, 52), Cor(42, 28, 20)); return;
                case "trackmania": Jogo(g, "TM", Cor(30, 190, 120), Cor(16, 92, 168)); return;
                case "marvelrivals": Jogo(g, "MR", Cor(250, 204, 40), Cor(190, 36, 48)); return;
                case "thefinals": Jogo(g, "TF", Cor(238, 40, 72), Cor(118, 12, 48)); return;
                case "haloinfinite": Jogo(g, "HI", Cor(92, 168, 120), Cor(26, 66, 92)); return;
                case "firstdescendant": Jogo(g, "TFD", Cor(82, 120, 220), Cor(30, 30, 92)); return;
                case "wutheringwaves": Jogo(g, "WW", Cor(120, 132, 150), Cor(28, 34, 46)); return;
                case "infinitynikki": Jogo(g, "IN", Cor(246, 160, 206), Cor(156, 92, 190)); return;
                case "wherewindsmeet": Jogo(g, "WWM", Cor(190, 164, 110), Cor(56, 72, 66)); return;
                case "skate": Jogo(g, "sk8", Cor(70, 200, 226), Cor(24, 96, 150)); return;
                case "lostark": Jogo(g, "LA", Cor(90, 150, 214), Cor(120, 84, 34)); return;
                case "throneandliberty": Jogo(g, "T&L", Cor(150, 120, 214), Cor(58, 36, 112)); return;

                // ---- Seguranca ----
                case "malwarebytes":
                    FundoTile(g, Cor(22, 108, 232), Cor(14, 74, 178));
                    Poligono(g, Color.White, 6.5f, 20, 6.5f, 8, 11, 8, 14, 13.5f, 17, 8, 21.5f, 8, 21.5f, 20, 18.2f, 20, 18.2f, 13, 14, 18.5f, 9.8f, 13, 9.8f, 20);
                    return;
                case "adwcleaner":
                    FundoTile(g, Cor(18, 148, 216), Cor(12, 102, 168));
                    Poligono(g, Color.White, 14, 5, 21, 8.5f, 20, 17.5f, 14, 22.5f, 8, 17.5f, 7, 8.5f);
                    Linha(g, Cor(18, 148, 216), 2.2f, 10.5f, 14, 13, 16.5f);
                    Linha(g, Cor(18, 148, 216), 2.2f, 13, 16.5f, 18, 11);
                    return;
                case "bitdefender":
                    FundoTile(g, Cor(218, 36, 36), Cor(166, 20, 20));
                    Texto(g, "B", 12f, true, Color.White, new RectangleF(2, 3, 24, 22));
                    return;
                case "bitwarden":
                    FundoTile(g, Cor(23, 93, 220), Cor(16, 66, 172));
                    Poligono(g, Color.White, 14, 5.5f, 20.5f, 8, 19.8f, 16.5f, 14, 22.2f, 8.2f, 16.5f, 7.5f, 8);
                    Poligono(g, Cor(23, 93, 220), 14, 7.5f, 18.5f, 9.3f, 18, 15.8f, 14, 20);
                    return;
                case "keepassxc":
                    FundoCirculo(g, Cor(98, 176, 66), Cor(62, 128, 38));
                    Circulo(g, Color.White, 14, 10.5f, 3.8f);
                    Circulo(g, Cor(80, 152, 52), 14, 10.5f, 1.6f);
                    Retangulo(g, Color.White, 12.6f, 13.5f, 2.8f, 8.5f, 1);
                    Retangulo(g, Color.White, 15, 17.5f, 3, 2, 0.5f);
                    return;
                case "veracrypt":
                    FundoTile(g, Cor(22, 142, 176), Cor(14, 96, 132));
                    Texto(g, "VC", 8.5f, true, Color.White, new RectangleF(2, 4, 24, 20));
                    return;

                // ---- IA ----
                case "chatgpt":
                    FundoTile(g, Cor(16, 163, 127), Cor(12, 124, 96));
                    using (var pen = new Pen(Color.White, 1.8f))
                    {
                        g.DrawEllipse(pen, 8.5f, 6, 11, 11);
                        g.DrawEllipse(pen, 6, 10.5f, 11, 11);
                        g.DrawEllipse(pen, 11, 10.5f, 11, 11);
                    }
                    return;
                case "claude":
                    FundoTile(g, Cor(217, 119, 87), Cor(186, 88, 56));
                    for (int i = 0; i < 8; i++)
                    {
                        double ang = i * Math.PI / 4.0;
                        Linha(g, Color.White, 2f, 14, 14,
                            14 + (float)(Math.Cos(ang) * 8.2), 14 + (float)(Math.Sin(ang) * 8.2));
                    }
                    return;
                case "ollama":
                    FundoCirculo(g, Color.White, Cor(226, 230, 236));
                    Circulo(g, Cor(28, 30, 36), 14, 16, 5.5f);
                    Retangulo(g, Cor(28, 30, 36), 10.2f, 7.5f, 2.5f, 6, 1.2f);
                    Retangulo(g, Cor(28, 30, 36), 15.3f, 7.5f, 2.5f, 6, 1.2f);
                    Circulo(g, Color.White, 12.2f, 15.2f, 1.2f);
                    Circulo(g, Color.White, 15.8f, 15.2f, 1.2f);
                    return;
                case "lmstudio":
                    FundoTile(g, Cor(102, 76, 224), Cor(66, 46, 176));
                    Texto(g, "LM", 8.5f, true, Color.White, new RectangleF(2, 4, 24, 20));
                    return;

                // ---- Suporte e redes ----
                case "teamviewer":
                    FundoTile(g, Cor(16, 116, 218), Cor(10, 82, 174));
                    Circulo(g, Color.White, 14, 14, 8.2f);
                    Poligono(g, Cor(16, 116, 218), 7.8f, 14, 12, 10.5f, 12, 12.7f, 16, 12.7f, 16, 10.5f, 20.2f, 14, 16, 17.5f, 16, 15.3f, 12, 15.3f, 12, 17.5f);
                    return;
                case "anydesk":
                    FundoTile(g, Cor(239, 68, 59), Cor(196, 38, 32));
                    Poligono(g, Color.White, 11.5f, 7.5f, 17.5f, 14, 11.5f, 20.5f, 5.5f, 14);
                    using (var pen = new Pen(Color.White, 2f))
                    {
                        g.DrawLine(pen, 15.5f, 8.5f, 21.5f, 14);
                        g.DrawLine(pen, 21.5f, 14, 15.5f, 19.5f);
                    }
                    return;
                case "winscp":
                    FundoTile(g, Cor(36, 128, 204), Cor(22, 86, 156));
                    Retangulo(g, Cor(255, 208, 76), 5.5f, 7, 9, 6.5f, 1.5f);
                    Retangulo(g, Cor(112, 224, 142), 13.5f, 14.5f, 9, 6.5f, 1.5f);
                    Linha(g, Color.White, 1.8f, 15, 10, 21, 10);
                    Linha(g, Color.White, 1.8f, 7, 18, 12.5f, 18);
                    return;
                case "putty":
                    FundoTile(g, Cor(42, 78, 140), Cor(26, 52, 102));
                    Retangulo(g, Color.White, 5.5f, 6.5f, 9.5f, 7.5f, 1.2f);
                    Retangulo(g, Color.White, 13, 14, 9.5f, 7.5f, 1.2f);
                    Linha(g, Cor(255, 208, 46), 2.2f, 16, 8, 11.5f, 19);
                    return;
                case "wireshark":
                    FundoTile(g, Cor(24, 128, 212), Cor(14, 88, 166));
                    Poligono(g, Color.White, 8, 20, 13, 8, 20, 12, 16.5f, 15.5f, 20, 20);
                    return;

                // ---- Diagnostico ----
                case "cpuz":
                    FundoTile(g, Cor(114, 62, 198), Cor(78, 36, 150));
                    Retangulo(g, Color.White, 8, 8, 12, 12, 2);
                    Texto(g, "Z", 8f, true, Cor(92, 44, 168), new RectangleF(8, 8, 12, 12));
                    return;
                case "hwinfo":
                    FundoTile(g, Cor(24, 98, 168), Cor(16, 62, 118));
                    Texto(g, "HW", 7.5f, true, Cor(126, 232, 168), new RectangleF(2, 4, 24, 20));
                    return;
                case "crystaldiskinfo":
                    FundoTile(g, Cor(36, 162, 218), Cor(20, 112, 168));
                    Circulo(g, Color.White, 14, 14, 7.8f);
                    Circulo(g, Cor(36, 162, 218), 14, 14, 2.5f);
                    Linha(g, Cor(36, 162, 218), 1.8f, 14, 14, 19.5f, 18);
                    return;
                case "windirstat":
                    FundoTile(g, Cor(34, 38, 46), Cor(22, 24, 30));
                    Retangulo(g, Cor(232, 68, 68), 5.5f, 5.5f, 9.5f, 10, 1.5f);
                    Retangulo(g, Cor(68, 186, 88), 16.2f, 5.5f, 6.3f, 10, 1.5f);
                    Retangulo(g, Cor(68, 142, 238), 5.5f, 16.8f, 6.5f, 5.7f, 1.5f);
                    Retangulo(g, Cor(245, 196, 52), 13.2f, 16.8f, 9.3f, 5.7f, 1.5f);
                    return;

                // ---- Acessibilidade ----
                case "nvda":
                    FundoTile(g, Cor(114, 52, 166), Cor(78, 30, 124));
                    Texto(g, "NV", 7.8f, true, Color.White, new RectangleF(2, 4, 24, 20));
                    return;
                case "balabolka":
                    FundoTile(g, Cor(46, 152, 108), Cor(28, 108, 76));
                    Retangulo(g, Color.White, 6, 7.5f, 16, 11, 3.5f);
                    Poligono(g, Color.White, 9, 18, 8, 22, 13, 18);
                    Linha(g, Cor(46, 152, 108), 1.6f, 9.5f, 12, 18.5f, 12);
                    Linha(g, Cor(46, 152, 108), 1.6f, 9.5f, 15, 15.5f, 15);
                    return;

                // ---- Utilitarios ----
                case "powertoys":
                    FundoTile(g, Cor(38, 44, 56), Cor(24, 28, 38));
                    Retangulo(g, Cor(242, 80, 34), 6, 6, 7.2f, 7.2f, 1.2f);
                    Retangulo(g, Cor(127, 186, 0), 14.8f, 6, 7.2f, 7.2f, 1.2f);
                    Retangulo(g, Cor(0, 164, 239), 6, 14.8f, 7.2f, 7.2f, 1.2f);
                    Retangulo(g, Cor(255, 185, 0), 14.8f, 14.8f, 7.2f, 7.2f, 1.2f);
                    return;
                case "everything":
                    FundoTile(g, Cor(242, 134, 28), Cor(198, 92, 14));
                    using (var pen = new Pen(Color.White, 2.3f))
                    {
                        g.DrawEllipse(pen, 7.5f, 7, 10, 10);
                        g.DrawLine(pen, 16, 15.5f, 21.5f, 21);
                    }
                    return;
                case "rufus":
                    FundoTile(g, Cor(32, 66, 138), Cor(18, 42, 98));
                    Retangulo(g, Cor(210, 220, 236), 10, 5.5f, 8, 5, 1);
                    Retangulo(g, Color.White, 8, 10.5f, 12, 12, 2);
                    Circulo(g, Cor(245, 136, 26), 14, 16.5f, 2.2f);
                    return;
                case "sharex":
                    FundoTile(g, Cor(28, 126, 198), Cor(18, 86, 152));
                    using (var pen = new Pen(Color.White, 2.2f))
                    {
                        g.DrawRectangle(pen, 7, 7, 14, 14);
                        g.DrawLine(pen, 7, 14, 21, 14);
                        g.DrawLine(pen, 14, 7, 14, 21);
                    }
                    return;
                case "localsend":
                    FundoCirculo(g, Cor(26, 178, 166), Cor(16, 132, 124));
                    Circulo(g, Color.White, 14, 14, 2.2f);
                    using (var pen = new Pen(Color.White, 1.8f))
                    {
                        g.DrawEllipse(pen, 9.2f, 9.2f, 9.6f, 9.6f);
                        g.DrawEllipse(pen, 5.8f, 5.8f, 16.4f, 16.4f);
                    }
                    return;

                // ---- TraceDraw e pacote Craft da ArtCraft ----
                case "tracedraw":
                    FundoTile(g, Cor(24, 146, 188), Cor(16, 98, 140));
                    Poligono(g, Color.White, 14, 6, 20.5f, 17, 14, 14.5f, 7.5f, 17);
                    Circulo(g, Cor(255, 162, 46), 14, 20.5f, 2.2f);
                    return;
                case "artcraft":
                    FundoTile(g, Cor(236, 98, 52), Cor(152, 46, 196));
                    Estrela(g, Color.White, 14, 14, 8.5f, 3.6f);
                    return;
                case "craftlauncher":
                    FundoTile(g, Cor(240, 126, 36), Cor(186, 76, 18));
                    Retangulo(g, Color.White, 6.5f, 6.5f, 6.2f, 6.2f, 1.5f);
                    Retangulo(g, Color.White, 15.3f, 6.5f, 6.2f, 6.2f, 1.5f);
                    Retangulo(g, Color.White, 6.5f, 15.3f, 6.2f, 6.2f, 1.5f);
                    Retangulo(g, Cor(255, 220, 130), 15.3f, 15.3f, 6.2f, 6.2f, 1.5f);
                    return;
                case "craftanything":
                    FundoTile(g, Cor(126, 72, 232), Cor(72, 42, 178));
                    Circulo(g, Color.White, 14, 14, 6.5f);
                    Circulo(g, Cor(126, 72, 232), 14, 14, 3f);
                    return;
                case "photocraft":
                    FundoTile(g, Cor(32, 114, 212), Cor(20, 74, 162));
                    Retangulo(g, Color.White, 6, 9.5f, 16, 11.5f, 2.2f);
                    Circulo(g, Cor(32, 114, 212), 14, 15.2f, 3.8f);
                    Retangulo(g, Color.White, 10.5f, 7, 7, 3, 1);
                    return;
                case "lightcraft":
                    FundoTile(g, Cor(58, 162, 214), Cor(32, 112, 164));
                    Linha(g, Color.White, 2f, 7, 10, 21, 10);
                    Linha(g, Color.White, 2f, 7, 14.5f, 21, 14.5f);
                    Linha(g, Color.White, 2f, 7, 19, 21, 19);
                    Circulo(g, Cor(255, 210, 70), 11, 10, 2.2f);
                    Circulo(g, Cor(255, 210, 70), 17.5f, 14.5f, 2.2f);
                    Circulo(g, Cor(255, 210, 70), 13, 19, 2.2f);
                    return;
                case "vectorcraft":
                    FundoTile(g, Cor(236, 118, 32), Cor(188, 76, 16));
                    using (var pen = new Pen(Color.White, 2f))
                        g.DrawBezier(pen, 7, 20, 9, 8, 19, 20, 21, 8);
                    Circulo(g, Color.White, 7, 20, 2.1f);
                    Circulo(g, Color.White, 21, 8, 2.1f);
                    return;
                case "designcraft":
                    FundoTile(g, Cor(214, 52, 126), Cor(158, 28, 88));
                    Retangulo(g, Color.White, 6, 6, 7, 16, 1.5f);
                    Retangulo(g, Color.White, 15, 6, 7, 7, 1.5f);
                    Retangulo(g, Cor(255, 205, 228), 15, 15, 7, 7, 1.5f);
                    return;
                case "figcraft":
                    FundoTile(g, Cor(162, 82, 242), Cor(114, 46, 196));
                    Circulo(g, Color.White, 11, 9.5f, 3);
                    Circulo(g, Cor(130, 232, 255), 17, 9.5f, 3);
                    Circulo(g, Cor(126, 236, 152), 11, 15.5f, 3);
                    Circulo(g, Cor(255, 178, 92), 17, 15.5f, 3);
                    Circulo(g, Color.White, 11, 21, 2.5f);
                    return;
                case "wordcraft":
                    FundoTile(g, Cor(36, 102, 204), Cor(22, 68, 156));
                    Texto(g, "W", 10.5f, true, Color.White, new RectangleF(2, 4, 24, 20));
                    return;
                case "gridcraft":
                    FundoTile(g, Cor(36, 156, 86), Cor(22, 114, 60));
                    using (var pen = new Pen(Color.White, 1.6f))
                    {
                        g.DrawRectangle(pen, 6.5f, 6.5f, 15, 15);
                        g.DrawLine(pen, 6.5f, 11.5f, 21.5f, 11.5f);
                        g.DrawLine(pen, 6.5f, 16.5f, 21.5f, 16.5f);
                        g.DrawLine(pen, 14, 6.5f, 14, 21.5f);
                    }
                    return;
                case "deckcraft":
                    FundoTile(g, Cor(226, 98, 42), Cor(176, 62, 22));
                    Retangulo(g, Color.White, 5.5f, 7.5f, 17, 11.5f, 2);
                    Linha(g, Color.White, 2f, 14, 19, 14, 22.5f);
                    Linha(g, Color.White, 2f, 10, 22.5f, 18, 22.5f);
                    return;
                case "pdfcraft":
                    FundoTile(g, Cor(204, 42, 42), Cor(152, 24, 24));
                    Texto(g, "PDF", 6.5f, true, Color.White, new RectangleF(1, 5, 26, 18));
                    return;
                case "filmcraft":
                    FundoTile(g, Cor(126, 66, 196), Cor(86, 38, 148));
                    Retangulo(g, Color.White, 5.5f, 7.5f, 17, 13, 2);
                    Poligono(g, Cor(116, 56, 186), 11.5f, 10.5f, 18, 14, 11.5f, 17.5f);
                    return;
                case "effectcraft":
                    FundoTile(g, Cor(92, 66, 218), Cor(54, 38, 162));
                    Estrela(g, Cor(152, 226, 255), 12.5f, 13, 7, 2.8f);
                    Estrela(g, Color.White, 19.5f, 18.5f, 3.8f, 1.5f);
                    return;
                case "anicraft":
                    FundoTile(g, Cor(232, 82, 118), Cor(178, 46, 82));
                    Circulo(g, Cor(255, 195, 210), 10, 14, 4.5f);
                    Circulo(g, Cor(255, 225, 232), 14, 14, 4.8f);
                    Circulo(g, Color.White, 18, 14, 5f);
                    return;
                case "soundcraft":
                    FundoTile(g, Cor(26, 152, 138), Cor(16, 108, 98));
                    Linha(g, Color.White, 2.2f, 7.5f, 12, 7.5f, 17);
                    Linha(g, Color.White, 2.2f, 11.8f, 7.5f, 11.8f, 20.5f);
                    Linha(g, Color.White, 2.2f, 16.2f, 10, 16.2f, 18.5f);
                    Linha(g, Color.White, 2.2f, 20.5f, 8.5f, 20.5f, 19.5f);
                    return;
                case "cadcraft":
                    FundoTile(g, Cor(34, 118, 186), Cor(20, 78, 136));
                    Poligono(g, Color.White, 14, 5.5f, 21.5f, 10, 14, 14.5f, 6.5f, 10);
                    Poligono(g, Cor(170, 220, 255), 6.5f, 11, 13.5f, 15.2f, 13.5f, 22.5f, 6.5f, 18.2f);
                    Poligono(g, Cor(120, 196, 248), 21.5f, 11, 14.5f, 15.2f, 14.5f, 22.5f, 21.5f, 18.2f);
                    return;
                case "materialcraft":
                    FundoTile(g, Cor(198, 108, 42), Cor(142, 68, 22));
                    Circulo(g, Cor(255, 222, 170), 14, 14, 7.5f);
                    Circulo(g, Color.White, 11.5f, 11.5f, 2.4f);
                    return;
                case "texturecraft":
                    FundoTile(g, Cor(62, 142, 104), Cor(38, 98, 70));
                    Retangulo(g, Color.White, 6.5f, 6.5f, 7, 7, 1);
                    Retangulo(g, Cor(165, 232, 198), 14.5f, 6.5f, 7, 7, 1);
                    Retangulo(g, Cor(165, 232, 198), 6.5f, 14.5f, 7, 7, 1);
                    Retangulo(g, Color.White, 14.5f, 14.5f, 7, 7, 1);
                    return;

                default:
                    // Fallback deterministico colorido caso um app novo seja adicionado ao catalogo.
                    int h = Math.Abs(k.GetHashCode());
                    Color c1 = Color.FromArgb(255, 70 + (h % 130), 80 + ((h / 7) % 120), 90 + ((h / 19) % 130));
                    Color c2 = Color.FromArgb(255, c1.R * 2 / 3, c1.G * 2 / 3, c1.B * 2 / 3);
                    FundoTile(g, c1, c2);
                    string ini = k.Length >= 2 ? k.Substring(0, 2).ToUpperInvariant() : "?";
                    Texto(g, ini, 8.5f, true, Color.White, new RectangleF(2, 4, 24, 20));
                    return;
            }
        }

        static void DesenharChrome(Graphics g)
        {
            var r = new RectangleF(2, 2, 24, 24);
            using (var b = new SolidBrush(Cor(234, 67, 53))) g.FillPie(b, r.X, r.Y, r.Width, r.Height, 210, 120);
            using (var b = new SolidBrush(Cor(251, 188, 5))) g.FillPie(b, r.X, r.Y, r.Width, r.Height, 330, 120);
            using (var b = new SolidBrush(Cor(52, 168, 83))) g.FillPie(b, r.X, r.Y, r.Width, r.Height, 90, 120);
            Circulo(g, Color.White, 14, 14, 6.2f);
            Circulo(g, Cor(66, 133, 244), 14, 14, 4.6f);
        }

        static void DesenharFirefox(Graphics g)
        {
            FundoCirculo(g, Cor(255, 148, 22), Cor(222, 44, 62));
            Circulo(g, Cor(92, 62, 198), 14.5f, 14.5f, 6.4f);
            using (var pen = new Pen(Cor(255, 208, 56), 3f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen, 5, 5, 18, 18, 30, 220);
            }
        }

        static void DesenharEdge(Graphics g)
        {
            FundoCirculo(g, Cor(36, 198, 178), Cor(18, 108, 212));
            using (var pen = new Pen(Color.White, 3.2f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawArc(pen, 6.5f, 6.5f, 15, 15, 150, 250);
            }
            Circulo(g, Cor(30, 136, 229), 15.5f, 15.5f, 3.4f);
        }

        static void Jogo(Graphics g, string sigla, Color topo, Color baseCor)
        {
            FundoTile(g, topo, baseCor);
            // Controle estilizado na base identifica a familia de jogos.
            Retangulo(g, Color.FromArgb(150, 0, 0, 0), 7, 18.5f, 14, 5, 2.5f);
            Circulo(g, Color.White, 10.5f, 21, 1.1f);
            Circulo(g, Color.White, 17.5f, 21, 1.1f);
            Texto(g, sigla, sigla.Length > 2 ? 7f : 8.5f, true, Color.White, new RectangleF(0, 3, 28, 16));
        }

        static Color Cor(int r, int g, int b) { return Color.FromArgb(255, r, g, b); }

        static void FundoTile(Graphics g, Color topo, Color baseCor)
        {
            var r = new RectangleF(1.5f, 1.5f, 25, 25);
            using (GraphicsPath path = RetanguloArredondado(r, 6))
            using (var br = new LinearGradientBrush(r, topo, baseCor, 90f))
            {
                g.FillPath(br, path);
                using (var pen = new Pen(Color.FromArgb(55, 255, 255, 255), 0.9f))
                    g.DrawPath(pen, path);
            }
        }

        static void FundoCirculo(Graphics g, Color topo, Color baseCor)
        {
            var r = new RectangleF(1.5f, 1.5f, 25, 25);
            using (var br = new LinearGradientBrush(r, topo, baseCor, 90f))
                g.FillEllipse(br, r);
            using (var pen = new Pen(Color.FromArgb(50, 255, 255, 255), 0.9f))
                g.DrawEllipse(pen, r);
        }

        static void Retangulo(Graphics g, Color cor, float x, float y, float w, float h, float raio)
        {
            using (GraphicsPath path = RetanguloArredondado(new RectangleF(x, y, w, h), raio))
            using (var b = new SolidBrush(cor))
                g.FillPath(b, path);
        }

        static void Circulo(Graphics g, Color cor, float cx, float cy, float raio)
        {
            using (var b = new SolidBrush(cor))
                g.FillEllipse(b, cx - raio, cy - raio, raio * 2, raio * 2);
        }

        static void Linha(Graphics g, Color cor, float espessura, float x1, float y1, float x2, float y2)
        {
            using (var pen = new Pen(cor, espessura))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, x1, y1, x2, y2);
            }
        }

        static void Poligono(Graphics g, Color cor, params float[] coords)
        {
            var pts = new PointF[coords.Length / 2];
            for (int i = 0; i < pts.Length; i++)
                pts[i] = new PointF(coords[i * 2], coords[i * 2 + 1]);
            using (var b = new SolidBrush(cor))
                g.FillPolygon(b, pts);
        }

        static void Estrela(Graphics g, Color cor, float cx, float cy, float rExt, float rInt)
        {
            var pts = new PointF[10];
            for (int i = 0; i < 10; i++)
            {
                double ang = -Math.PI / 2.0 + i * Math.PI / 5.0;
                float r = (i % 2 == 0) ? rExt : rInt;
                pts[i] = new PointF(cx + (float)(Math.Cos(ang) * r), cy + (float)(Math.Sin(ang) * r));
            }
            using (var b = new SolidBrush(cor))
                g.FillPolygon(b, pts);
        }

        static void Texto(Graphics g, string texto, float tam, bool negrito, Color cor, RectangleF area)
        {
            using (var fonte = new Font("Segoe UI", tam, negrito ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point))
            using (var br = new SolidBrush(cor))
            using (var sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(texto, fonte, br, area, sf);
            }
        }

        static GraphicsPath RetanguloArredondado(RectangleF r, float raio)
        {
            var path = new GraphicsPath();
            float d = Math.Min(raio * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.1f)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
