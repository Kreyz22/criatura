// La criatura, píxel a píxel. Mide 18 x 15 celdas y todo se dibuja con rectángulos.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace CriaturaApp
{
    public enum Animo { Normal, Piensa, Escribe, Lee, Busca, Ejecuta, Web, Agente, Otra, Permiso, Feliz, Triste, Duerme }

    public class Pose
    {
        public Animo Animo;
        public double Tiempo;          // segundos, mueve todas las animaciones
        public int MiraX, MiraY;       // -1, 0, 1
        public bool Parpadea, Camina, EnElAire;
        public double Hundida;         // 0 = de pie, 1 = escondida del todo
        public double Estira = 1;      // 1 = normal, menos = aplastada al caer
    }

    public class Particula
    {
        public double X, Y, VX, VY, Vida, Total;
        public string Letra;
        public Brush Color;
    }

    public static class Colores
    {
        public static readonly Brush Tinta = Crear("#1F1917"), Linea = Crear("#4A3A33"), Crema = Crear("#F6ECE4"),
            Suave = Crear("#A8978D"), Piel = Crear("#E07A52"), PielLuz = Crear("#F0966F"), PielSombra = Crear("#B85A38"),
            Ojo = Crear("#2A1512"), Ambar = Crear("#FFC857"), Verde = Crear("#7BD88F"), Azul = Crear("#8AB4FF"),
            Rojo = Crear("#FF5D5D"), Gris = Crear("#4C566A"), GrisLuz = Crear("#7A869E"), Noche = Crear("#20252F"),
            Papel = Crear("#FFF6E5"), Rubor = Crear("#F7A48B"), Apagado = Crear("#8C6A4A");

        public static Brush Crear(string hex)
        {
            SolidColorBrush b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        // El color de la antena dice qué está pasando.
        public static Brush Antena(Animo a)
        {
            switch (a)
            {
                case Animo.Piensa: return Azul;
                case Animo.Permiso: case Animo.Triste: return Rojo;
                case Animo.Feliz: return Verde;
                case Animo.Duerme: case Animo.Normal: return Apagado;
                default: return Ambar;
            }
        }
    }

    public static class Dibujo
    {
        public const int COLUMNAS = 18, FILAS = 15;

        // pies: punto central del suelo. p: tamaño de cada celda.
        public static void Criatura(DrawingContext dc, Pose pose, Point pies, double p)
        {
            double t = pose.Tiempo;
            bool trabaja = pose.Animo >= Animo.Escribe && pose.Animo <= Animo.Otra;
            double rebote = 0;
            if (pose.Animo == Animo.Feliz || pose.Animo == Animo.Permiso) rebote = Math.Abs(Math.Sin(t * 7)) * 2;
            else if (pose.Camina) rebote = Paso(t, 9) ? 0.5 : 0;
            else if (pose.Animo == Animo.Escribe) rebote = Paso(t, 6) ? 0.25 : 0;
            else rebote = Math.Sin(t * 2) > 0.3 ? 0.25 : 0; // respira

            double x0 = pies.X - COLUMNAS * p / 2;
            double y0 = pies.Y - FILAS * p + pose.Hundida * FILAS * p;
            dc.PushTransform(new ScaleTransform(2 - pose.Estira, pose.Estira, pies.X, pies.Y));

            Action<double, double, double, double, Brush> c = delegate(double x, double y, double w, double h, Brush b)
            {
                dc.DrawRectangle(b, null, new Rect(Math.Round(x0 + x * p), Math.Round(y0 + y * p), w * p, h * p));
            };
            double b0 = -rebote; // el cuerpo sube; las patas se quedan en el suelo

            Patas(c, pose, t, rebote);
            Antena(c, pose, t, b0);
            Cuerpo(c, b0);
            Brazos(c, pose, t, b0);
            Cara(c, pose, t, b0);
            if (trabaja && !pose.Camina) Objeto(c, pose.Animo, t, b0);
            if (pose.Animo == Animo.Agente) Ayudantes(c, t);
            dc.Pop();
        }

        static bool Paso(double t, double veces) { return ((int)(t * veces)) % 2 == 0; }

        static void Patas(Action<double, double, double, double, Brush> c, Pose pose, double t, double rebote)
        {
            double[] xs = { 4, 6, 11, 13 };
            bool salta = pose.Animo == Animo.Feliz || pose.Animo == Animo.Permiso;
            for (int i = 0; i < 4; i++)
            {
                bool encogida = pose.EnElAire || (pose.Camina && Paso(t, 9) == (i % 2 == 0));
                double alto = encogida ? 1 : salta ? 2 : 2 + rebote;
                c(xs[i], 13 - rebote, 1, alto, Colores.PielSombra);
            }
        }

        static void Antena(Action<double, double, double, double, Brush> c, Pose pose, double t, double b0)
        {
            double vaiven = pose.Camina || pose.EnElAire ? Math.Sin(t * 12) * 0.6 : Math.Sin(t * 1.7) * 0.35;
            c(8.5 + vaiven * 0.3, 4 + b0, 1, 1, Colores.PielSombra);
            c(8.5 + vaiven * 0.7, 2.6 + b0, 1, 1.5, Colores.PielSombra);

            Brush luz = Colores.Antena(pose.Animo);
            bool encendida = pose.Animo != Animo.Normal && pose.Animo != Animo.Duerme;
            if (encendida)
            {
                double pulso = 0.5 + 0.5 * Math.Sin(t * (pose.Animo == Animo.Permiso ? 12 : 5));
                Brush halo = luz.Clone();
                halo.Opacity = 0.12 + 0.22 * pulso;
                c(7 + vaiven, -0.4 + b0, 4, 4, halo);
                c(7.5 + vaiven, -0.9 + b0, 3, 5, halo);
            }
            c(8 + vaiven, 0.6 + b0, 2, 2, luz);
            c(8 + vaiven, 0.6 + b0, 1, 1, encendida ? Colores.Crema : Colores.PielSombra);
        }

        static void Cuerpo(Action<double, double, double, double, Brush> c, double b0)
        {
            // orejas
            c(3, 3 + b0, 1, 2, Colores.Piel);
            c(4, 4 + b0, 1, 1, Colores.Piel);
            c(14, 3 + b0, 1, 2, Colores.Piel);
            c(13, 4 + b0, 1, 1, Colores.Piel);
            // cuerpo con luz arriba y sombra abajo
            c(3, 5 + b0, 12, 8, Colores.Piel);
            c(3, 5 + b0, 12, 1, Colores.PielLuz);
            c(3, 12 + b0, 12, 1, Colores.PielSombra);
            c(14, 6 + b0, 1, 6, Colores.PielSombra);
            c(6, 10 + b0, 6, 2, Colores.PielLuz);
        }

        static void Brazos(Action<double, double, double, double, Brush> c, Pose pose, double t, double b0)
        {
            double izq = 8, der = 8;
            if (pose.Animo == Animo.Feliz || pose.Animo == Animo.Permiso) { izq = Paso(t, 7) ? 5 : 6; der = Paso(t, 7) ? 6 : 5; }
            else if (pose.EnElAire) { izq = 6; der = 6; }
            else if (pose.Camina) { izq = Paso(t, 9) ? 8 : 9; der = Paso(t, 9) ? 9 : 8; }
            else if (pose.Animo == Animo.Escribe) { izq = Paso(t, 11) ? 9.5 : 10.5; der = Paso(t, 11) ? 10.5 : 9.5; }
            else if (pose.Animo == Animo.Piensa) der = 9.5;
            else if (pose.Animo >= Animo.Lee && pose.Animo <= Animo.Otra) { izq = 10; der = 10; }
            c(1, izq + b0, 2, 2, Colores.Piel);
            c(15, der + b0, 2, 2, Colores.PielSombra);
        }

        static void Cara(Action<double, double, double, double, Brush> c, Pose pose, double t, double b0)
        {
            double mx = pose.MiraX, my = pose.MiraY * 0.5;
            switch (pose.Animo)
            {
                case Animo.Escribe: my = 0.5; mx = Paso(t, 1.5) ? -0.5 : 0.5; break;
                case Animo.Lee: my = 0.5; mx = Math.Sin(t * 2.5); break;
                case Animo.Piensa: my = -0.5; mx = 0.5; break;
                case Animo.Busca: case Animo.Web: mx = Math.Sin(t * 1.8); break;
            }

            foreach (double x in new double[] { 6, 11 })
            {
                if (pose.Animo == Animo.Feliz)
                {
                    c(x - 1, 8 + b0, 1, 1, Colores.Ojo);
                    c(x, 7 + b0, 1, 1, Colores.Ojo);
                    c(x + 1, 8 + b0, 1, 1, Colores.Ojo);
                }
                else if (pose.Animo == Animo.Duerme) c(x - 0.5, 8.4 + b0, 2, 0.6, Colores.Ojo);
                else if (pose.Parpadea) c(x + mx, 8 + b0 + my, 1, 0.6, Colores.Ojo);
                else if (pose.Animo == Animo.Permiso)
                {
                    c(x - 0.5, 6.5 + b0, 2, 2.5, Colores.Ojo);
                    c(x - 0.5, 6.5 + b0, 1, 1, Colores.Crema);
                }
                else c(x + mx, 7 + b0 + my, 1, 2, Colores.Ojo);
            }

            if (pose.Animo == Animo.Feliz)
            {
                c(4, 9 + b0, 1, 1, Colores.Rubor);
                c(13, 9 + b0, 1, 1, Colores.Rubor);
                c(8, 9 + b0, 2, 1, Colores.Ojo);
            }
            else if (pose.Animo == Animo.Permiso) c(8.5, 9.5 + b0, 1, 1, Colores.Ojo);
            else if (pose.Animo == Animo.Triste)
            {
                c(8, 9.5 + b0, 2, 0.6, Colores.Ojo);
                c(12, 9 + b0 + (t * 3 % 3), 0.8, 1, Colores.Azul);
            }
        }

        static void Objeto(Action<double, double, double, double, Brush> c, Animo a, double t, double b0)
        {
            if (a == Animo.Escribe || a == Animo.Otra || a == Animo.Agente)
            {
                c(5, 9.5, 8, 4, Colores.Gris);
                c(5, 9.5, 8, 0.6, Colores.GrisLuz);
                c(8.5, 11, 1, 1, Paso(t, 3) ? Colores.Ambar : Colores.GrisLuz);
                c(4, 13.5, 10, 1, Colores.GrisLuz);
            }
            else if (a == Animo.Lee)
            {
                c(4.5, 9.5, 9, 4.6, Colores.Papel);
                c(8.8, 9.5, 0.4, 4.6, Colores.Suave);
                for (int i = 0; i < 3; i++)
                {
                    c(5.3, 10.4 + i * 1.1, i == 2 ? 2 : 3, 0.4, Colores.Suave);
                    c(9.8, 10.4 + i * 1.1, i == 1 ? 2 : 3, 0.4, Colores.Suave);
                }
            }
            else if (a == Animo.Ejecuta)
            {
                c(4, 9.5, 10, 4.6, Colores.GrisLuz);
                c(4.5, 10, 9, 3.6, Colores.Noche);
                c(5.3, 10.6, 0.8, 0.8, Colores.Verde);
                c(6.1, 11.4, 0.8, 0.8, Colores.Verde);
                c(5.3, 12.2, 0.8, 0.8, Colores.Verde);
                if (Paso(t, 2.5)) c(7.8, 12.2, 2, 0.8, Colores.Verde);
            }
            else if (a == Animo.Busca || a == Animo.Web)
            {
                double x = 9.5 + Math.Sin(t * 1.8), y = 5.5 + b0;
                c(x + 1, y, 3, 1, Colores.GrisLuz);
                c(x + 1, y + 4, 3, 1, Colores.GrisLuz);
                c(x, y + 1, 1, 3, Colores.GrisLuz);
                c(x + 4, y + 1, 1, 3, Colores.GrisLuz);
                c(x + 4.5, y + 4.5, 1.2, 1.2, Colores.Gris);
                c(x + 5.5, y + 5.5, 1.2, 1.8, Colores.Gris);
            }
        }

        // Dos crías que ayudan cuando Claude reparte trabajo entre subagentes.
        static void Ayudantes(Action<double, double, double, double, Brush> c, double t)
        {
            foreach (double lado in new double[] { -5.5, 19 })
            {
                double salto = Math.Abs(Math.Sin(t * 6 + lado)) * 1.2;
                c(lado, 11 - salto, 4.5, 3, Colores.Piel);
                c(lado, 11 - salto, 4.5, 0.5, Colores.PielLuz);
                c(lado + 1, 12 - salto, 0.5, 1, Colores.Ojo);
                c(lado + 3, 12 - salto, 0.5, 1, Colores.Ojo);
                c(lado + 0.5, 14 - salto, 0.5, 1, Colores.PielSombra);
                c(lado + 3.5, 14 - salto, 0.5, 1, Colores.PielSombra);
            }
        }

        // ------------------------------------------------------------ globo de texto

        static readonly Typeface Letra = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        static readonly Typeface LetraCodigo = new Typeface(new FontFamily("Cascadia Mono, Consolas"),
            FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

        public static FormattedText Escribir(string texto, double tam, Brush color, bool codigo, double maximo)
        {
#pragma warning disable 618
            FormattedText f = new FormattedText(texto, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                codigo ? LetraCodigo : Letra, tam, color);
#pragma warning restore 618
            if (maximo > 0)
            {
                f.MaxTextWidth = maximo;
                f.MaxLineCount = 3;
                f.Trimming = TextTrimming.CharacterEllipsis;
            }
            return f;
        }

        // Dibuja el globo con la punta en "punta" y devuelve el rectángulo que ocupa.
        public static Rect Globo(DrawingContext dc, string texto, Point punta, Rect limites, Brush borde)
        {
            FormattedText f = Escribir(texto, 13, Colores.Crema, false, Math.Min(230, limites.Width - 24));
            double w = Math.Ceiling(f.WidthIncludingTrailingWhitespace) + 24, h = Math.Ceiling(f.Height) + 16;
            double x = Math.Max(limites.Left, Math.Min(limites.Right - w, punta.X - w / 2));
            Rect r = new Rect(Math.Round(x), Math.Round(punta.Y - 8 - h), w, h);
            double px = Math.Round(Math.Max(r.Left + 12, Math.Min(r.Right - 20, punta.X - 4)));

            Escalonado(dc, r, 4, borde);
            dc.DrawRectangle(borde, null, new Rect(px - 2, r.Bottom - 2, 12, 6));
            dc.DrawRectangle(borde, null, new Rect(px + 1, r.Bottom + 4, 6, 4));
            Escalonado(dc, new Rect(r.X + 2, r.Y + 2, r.Width - 4, r.Height - 4), 4, Colores.Tinta);
            dc.DrawRectangle(Colores.Tinta, null, new Rect(px, r.Bottom - 4, 8, 6));
            dc.DrawText(f, new Point(r.X + 12, r.Y + 8));
            return r;
        }

        // Rectángulo con las esquinas en escalón, como si también fuera de píxeles.
        public static void Escalonado(DrawingContext dc, Rect r, double e, Brush b)
        {
            dc.DrawRectangle(b, null, new Rect(r.X + e, r.Y, r.Width - 2 * e, r.Height));
            dc.DrawRectangle(b, null, new Rect(r.X, r.Y + e, r.Width, r.Height - 2 * e));
        }

        public static void Particulas(DrawingContext dc, List<Particula> lista)
        {
            foreach (Particula q in lista)
            {
                dc.PushOpacity(Math.Max(0, Math.Min(1, q.Vida / q.Total * 1.6)));
                if (q.Letra == null) dc.DrawRectangle(q.Color, null, new Rect(Math.Round(q.X), Math.Round(q.Y), 5, 5));
                else dc.DrawText(Escribir(q.Letra, 13, q.Color, true, 0), new Point(q.X, q.Y));
                dc.Pop();
            }
        }
    }
}
