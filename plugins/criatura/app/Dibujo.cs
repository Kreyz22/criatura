// La criatura y sus amigos, píxel a píxel. Miden 18 x 15 celdas y todo se dibuja con rectángulos.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace CriaturaApp
{
    public enum Animo { Normal, Piensa, Escribe, Lee, Busca, Ejecuta, Web, Agente, Otra, Permiso, Feliz, Triste, Duerme }

    // Lo que hace un momento por gusto, encima de su ánimo: el ánimo cuenta qué hace Claude.
    public enum Gesto { Ninguno, Saluda, Caricia, Baila, Bosteza, Mariposa, Pompas, Come, Mareada, Choca, Encarga, Anima }

    public enum Especie { Criatura, Lupa, Tecla, Chispa }

    public class Pose
    {
        public Animo Animo;
        public Gesto Gesto;
        public double GestoT;          // segundos desde que empezó el gesto
        public int Lado = 1;           // hacia dónde choca o entrega: 1 derecha, -1 izquierda
        public Especie Especie;
        public bool Lazo;              // distingue a dos amigos iguales
        public bool ConAmigos;         // ya hay amigos de verdad: no hacen falta las crías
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
        public string[] Forma;         // dibujo de píxeles; si no hay, es un cuadrito
        public Brush Color;
    }

    public class Paleta
    {
        public readonly Brush Piel, Luz, Sombra, Rubor;
        public Paleta(string piel, string luz, string sombra, string rubor)
        {
            Piel = Colores.Crear(piel);
            Luz = Colores.Crear(luz);
            Sombra = Colores.Crear(sombra);
            Rubor = Colores.Crear(rubor);
        }
    }

    public static class Colores
    {
        public static readonly Brush Tinta = Crear("#1F1917"), Linea = Crear("#4A3A33"), Crema = Crear("#F6ECE4"),
            Suave = Crear("#A8978D"), Piel = Crear("#E07A52"), PielLuz = Crear("#F0966F"), PielSombra = Crear("#B85A38"),
            Ojo = Crear("#2A1512"), Ambar = Crear("#FFC857"), Verde = Crear("#7BD88F"), Azul = Crear("#8AB4FF"),
            Rojo = Crear("#FF5D5D"), Gris = Crear("#4C566A"), GrisLuz = Crear("#7A869E"), Noche = Crear("#20252F"),
            Papel = Crear("#FFF6E5"), Rubor = Crear("#F7A48B"), Apagado = Crear("#8C6A4A"),
            Rosa = Crear("#FF9EB5"), Tallo = Crear("#4F8A5B"), Masa = Crear("#D9A25F"), Chocolate = Crear("#6B4226"),
            Pompa = Crear("#CFE6FF"), PompaClara = Crear("#33CFE6FF");

        static readonly Paleta[] paletas =
        {
            new Paleta("#E07A52", "#F0966F", "#B85A38", "#F7A48B"),
            new Paleta("#7FB2E5", "#A8D0F5", "#5583B5", "#F2B0C8"),
            new Paleta("#A98BE0", "#C6AEF2", "#7A5DB5", "#F4AFCB"),
            new Paleta("#7CC98F", "#A6E3B4", "#4F9763", "#F5B8A8"),
        };
        public static Paleta De(Especie e) { return paletas[(int)e]; }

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

        public static readonly string[] CORAZON = { ".x.x.", "xxxxx", "xxxxx", ".xxx.", "..x.." };
        public static readonly string[] NOTA = { "..xx.", "..x.x", "..x..", "xxx..", "xxx.." };
        public static readonly string[] ESTRELLA = { "..x..", "..x..", "xxxxx", "..x..", "..x.." };
        public static readonly string[] BURBUJA = { ".xxx.", "x...x", "x.x.x", "x...x", ".xxx." };
        public static readonly string[] LISTO = { "....x", "...xx", "x.xx.", "xxx..", ".x..." };

        public static double Duracion(Gesto g)
        {
            switch (g)
            {
                case Gesto.Saluda: return 1.6;
                case Gesto.Caricia: return 1.2;
                case Gesto.Baila: return 4.2;
                case Gesto.Bosteza: return 2.4;
                case Gesto.Mariposa: return 6.4;
                case Gesto.Pompas: return 4;
                case Gesto.Come: return 3;
                case Gesto.Mareada: return 2.8;
                case Gesto.Choca: return 0.9;
                case Gesto.Encarga: return 1.3;
                case Gesto.Anima: return 2.8;
                default: return 0;
            }
        }

        // pies: punto central del suelo. p: tamaño de cada celda.
        public static void Criatura(DrawingContext dc, Pose pose, Point pies, double p)
        {
            double t = pose.Tiempo;
            bool trabaja = pose.Animo >= Animo.Escribe && pose.Animo <= Animo.Otra;
            Paleta piel = Colores.De(pose.Especie);
            double rebote = Rebote(pose, t);

            double x0 = pies.X - COLUMNAS * p / 2;
            double y0 = pies.Y - FILAS * p + pose.Hundida * FILAS * p;
            double ladeo = 0;
            dc.PushTransform(new ScaleTransform(2 - pose.Estira, pose.Estira, pies.X, pies.Y));

            Action<double, double, double, double, Brush> c = delegate(double x, double y, double w, double h, Brush b)
            {
                dc.DrawRectangle(b, null, new Rect(Math.Round(x0 + (x + ladeo) * p), Math.Round(y0 + y * p), w * p, h * p));
            };
            double b0 = -rebote; // el cuerpo sube; las patas se quedan en el suelo

            Patas(c, pose, t, rebote, piel);
            if (pose.Gesto == Gesto.Baila) ladeo = Math.Sin(t * 6) * 1.1;
            else if (pose.Gesto == Gesto.Mareada) ladeo = Math.Sin(t * 7) * 0.8;
            else if (pose.Gesto == Gesto.Caricia) ladeo = Math.Sin(t * 5) * 0.35;

            if (pose.Especie == Especie.Criatura) Antena(c, pose, t, b0);
            Cuerpo(c, b0, pose.Especie, piel);
            Adornos(c, pose, t, b0, piel);
            Brazos(c, pose, t, b0, piel);
            Cara(c, pose, t, b0, piel);
            bool libre = pose.Gesto == Gesto.Ninguno || pose.Gesto == Gesto.Caricia;
            if (trabaja && !pose.Camina && libre) Objeto(c, pose.Animo, t, b0);
            Utileria(c, pose, t, b0);
            ladeo = 0;
            if (pose.Animo == Animo.Agente && !pose.ConAmigos && pose.Especie == Especie.Criatura) Ayudantes(c, t);
            dc.Pop();
        }

        static bool Paso(double t, double veces) { return ((int)(t * veces)) % 2 == 0; }

        static bool Brinca(Pose pose)
        {
            return pose.Gesto == Gesto.Anima || pose.Gesto == Gesto.Baila || pose.Gesto == Gesto.Choca
                || (pose.Gesto == Gesto.Ninguno && (pose.Animo == Animo.Feliz || pose.Animo == Animo.Permiso));
        }

        static double Rebote(Pose pose, double t)
        {
            if (pose.Gesto == Gesto.Baila) return Math.Abs(Math.Sin(t * 6));
            if (pose.Gesto == Gesto.Choca) return Math.Sin(Math.PI * Math.Min(1, pose.GestoT / 0.5)) * 2;
            if (pose.Gesto == Gesto.Come) return Paso(t, 5) ? 0.25 : 0;
            if (Brinca(pose)) return Math.Abs(Math.Sin(t * 7)) * 2;
            if (pose.Camina) return Paso(t, 9) ? 0.5 : 0;
            if (pose.Animo == Animo.Escribe) return Paso(t, 6) ? 0.25 : 0;
            return Math.Sin(t * 2) > 0.3 ? 0.25 : 0; // respira
        }

        static void Patas(Action<double, double, double, double, Brush> c, Pose pose, double t, double rebote, Paleta piel)
        {
            double[] xs = { 4, 6, 11, 13 };
            bool salta = Brinca(pose);
            for (int i = 0; i < 4; i++)
            {
                bool encogida = pose.EnElAire || (pose.Camina && Paso(t, 9) == (i % 2 == 0));
                double alto = encogida ? 1 : salta ? 2 : 2 + rebote;
                c(xs[i], 13 - rebote, 1, alto, piel.Sombra);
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

        static void Cuerpo(Action<double, double, double, double, Brush> c, double b0, Especie quien, Paleta piel)
        {
            if (quien == Especie.Lupa || quien == Especie.Chispa)
            {
                // más redondos que la criatura
                c(4, 5 + b0, 10, 8, piel.Piel);
                c(3, 6 + b0, 12, 6, piel.Piel);
                c(4, 5 + b0, 10, 1, piel.Luz);
                c(4, 12 + b0, 10, 1, piel.Sombra);
                c(14, 7 + b0, 1, 5, piel.Sombra);
                c(6, 10 + b0, 6, 2, piel.Luz);
                return;
            }
            if (quien == Especie.Criatura)
            {
                // orejas
                c(3, 3 + b0, 1, 2, piel.Piel);
                c(4, 4 + b0, 1, 1, piel.Piel);
                c(14, 3 + b0, 1, 2, piel.Piel);
                c(13, 4 + b0, 1, 1, piel.Piel);
            }
            // cuerpo con luz arriba y sombra abajo
            c(3, 5 + b0, 12, 8, piel.Piel);
            c(3, 5 + b0, 12, 1, piel.Luz);
            c(3, 12 + b0, 12, 1, piel.Sombra);
            c(14, 6 + b0, 1, 6, piel.Sombra);
            c(6, 10 + b0, 6, 2, piel.Luz);
        }

        // Lo que distingue a cada amigo: orejas largas, auriculares o un brote que florece.
        static void Adornos(Action<double, double, double, double, Brush> c, Pose pose, double t, double b0, Paleta piel)
        {
            double v = pose.Camina || pose.EnElAire ? Math.Sin(t * 12) * 0.6 : Math.Sin(t * 1.5) * 0.35;
            bool contento = pose.Animo == Animo.Feliz || pose.Gesto == Gesto.Caricia || pose.Gesto == Gesto.Baila || pose.Gesto == Gesto.Choca;
            if (pose.Especie == Especie.Lupa)
            {
                c(5, 2 + b0, 2, 3, piel.Piel);
                c(5 + v * 0.6, -1 + b0, 2, 3, piel.Piel);
                c(5.5 + v * 0.3, 0 + b0, 1, 4, piel.Rubor);
                c(11, 1 + b0, 2, 4, piel.Piel);
                c(11.5, 2 + b0, 1, 2.5, piel.Rubor);
                if (contento || pose.Animo == Animo.Busca) c(11 + v * 0.6, -1 + b0, 2, 2, piel.Piel); // la levanta al buscar
                else c(12 + v * 0.4, 0.5 + b0, 3, 1.5, piel.Sombra);
            }
            else if (pose.Especie == Especie.Tecla)
            {
                c(8 + v * 0.4, 2 + b0, 1, 2, piel.Piel);
                c(9.2 + v * 0.7, 1.3 + b0, 1, 2.6, piel.Luz);
                c(4, 3.7 + b0, 10, 1.1, Colores.GrisLuz);
                c(3, 4.6 + b0, 1.2, 1.6, Colores.GrisLuz);
                c(13.8, 4.6 + b0, 1.2, 1.6, Colores.GrisLuz);
                c(2, 5.8 + b0, 1.6, 3.4, Colores.Ambar);
                c(14.4, 5.8 + b0, 1.6, 3.4, Colores.Ambar);
            }
            else if (pose.Especie == Especie.Chispa)
            {
                c(8.6, 2.4 + b0, 0.8, 2.6, Colores.Tallo);
                c(5.6 + v, 1.6 + b0, 3, 1.3, piel.Luz);
                c(6.2 + v, 2.9 + b0, 2, 0.6, piel.Piel);
                c(9.4 + v, 1 + b0, 3, 1.3, piel.Luz);
                c(9.8 + v, 2.3 + b0, 2, 0.6, piel.Piel);
                if (contento)
                {
                    c(7.5 + v, -1 + b0, 3, 1, Colores.Rosa);
                    c(7.5 + v, 1 + b0, 3, 1, Colores.Rosa);
                    c(7.5 + v, -1 + b0, 1, 3, Colores.Rosa);
                    c(9.5 + v, -1 + b0, 1, 3, Colores.Rosa);
                    c(8.5 + v, 0 + b0, 1, 1, Colores.Ambar);
                }
            }
            if (!pose.Lazo) return;
            c(11.6, 4.2 + b0, 1.2, 1.8, Colores.Rojo);
            c(13.6, 4.2 + b0, 1.2, 1.8, Colores.Rojo);
            c(12.7, 4.7 + b0, 1, 0.9, Colores.Crema);
        }

        static void Brazos(Action<double, double, double, double, Brush> c, Pose pose, double t, double b0, Paleta piel)
        {
            double izq = 8, der = 8, fueraIzq = 0, fueraDer = 0, largoIzq = 2, largoDer = 2;
            bool compas = Paso(t, 7);
            switch (pose.Gesto)
            {
                case Gesto.Saluda: der = 4; fueraDer = Paso(t, 6) ? 0 : 0.8; break;
                case Gesto.Caricia: izq = 9.5; der = 9.5; fueraIzq = 0.5; fueraDer = -0.5; break;
                case Gesto.Baila: izq = Paso(t, 3) ? 5 : 9; der = Paso(t, 3) ? 9 : 5; break;
                case Gesto.Bosteza: izq = der = pose.GestoT > 0.3 && pose.GestoT < 1.9 ? 4 : 8; break;
                case Gesto.Come: izq = 9.8; der = 9.8; fueraIzq = 4; fueraDer = -4; break;
                case Gesto.Mareada: izq = 10; der = 10; break;
                case Gesto.Anima: izq = compas ? 4 : 6; der = compas ? 6 : 4; break;
                case Gesto.Pompas: der = 6; break;
                case Gesto.Choca: case Gesto.Encarga:
                    double alto = pose.Gesto == Gesto.Choca ? 4 : 7;
                    if (pose.Lado > 0) { der = alto; largoDer = 3; } else { izq = alto; fueraIzq = -1; largoIzq = 3; }
                    break;
                default:
                    if (pose.Animo == Animo.Feliz || pose.Animo == Animo.Permiso) { izq = compas ? 5 : 6; der = compas ? 6 : 5; }
                    else if (pose.EnElAire) { izq = 6; der = 6; }
                    else if (pose.Camina) { izq = Paso(t, 9) ? 8 : 9; der = Paso(t, 9) ? 9 : 8; }
                    else if (pose.Animo == Animo.Escribe) { izq = Paso(t, 11) ? 9.5 : 10.5; der = Paso(t, 11) ? 10.5 : 9.5; }
                    else if (pose.Animo == Animo.Piensa) der = 9.5;
                    else if (pose.Animo >= Animo.Lee && pose.Animo <= Animo.Otra) { izq = 10; der = 10; }
                    break;
            }
            if (pose.Especie == Especie.Lupa || pose.Especie == Especie.Chispa) { izq = Math.Max(5, izq); der = Math.Max(5, der); } // sin esquina donde apoyarla
            c(1 + fueraIzq, izq + b0, largoIzq, 2, pose.Gesto == Gesto.Come ? piel.Sombra : piel.Piel);
            c(15 + fueraDer, der + b0, largoDer, 2, piel.Sombra);
        }

        static void OjosFelices(Action<double, double, double, double, Brush> c, double b0)
        {
            foreach (double x in new double[] { 6, 11 })
            {
                c(x - 1, 8 + b0, 1, 1, Colores.Ojo);
                c(x, 7 + b0, 1, 1, Colores.Ojo);
                c(x + 1, 8 + b0, 1, 1, Colores.Ojo);
            }
        }

        static void Mejillas(Action<double, double, double, double, Brush> c, double b0, Paleta piel)
        {
            c(4, 9 + b0, 1, 1, piel.Rubor);
            c(13, 9 + b0, 1, 1, piel.Rubor);
        }

        static void Cara(Action<double, double, double, double, Brush> c, Pose pose, double t, double b0, Paleta piel)
        {
            if (pose.Especie != Especie.Criatura) Mejillas(c, b0, piel); // los amigos siempre van sonrojados
            double mx = pose.MiraX, my = pose.MiraY * 0.5;
            switch (pose.Gesto)
            {
                case Gesto.Caricia:
                    OjosFelices(c, b0);
                    Mejillas(c, b0, piel);
                    c(8, 9.2 + b0, 0.7, 0.7, Colores.Ojo);
                    c(9.3, 9.2 + b0, 0.7, 0.7, Colores.Ojo);
                    c(8.6, 9.7 + b0, 0.8, 0.7, Colores.Ojo);
                    return;
                case Gesto.Baila: case Gesto.Anima: case Gesto.Choca:
                    OjosFelices(c, b0);
                    Mejillas(c, b0, piel);
                    c(8, 9 + b0, 2, 1.2, Colores.Ojo);
                    return;
                case Gesto.Bosteza:
                    double abre = Math.Sin(Math.PI * Math.Min(1, pose.GestoT / 2.2));
                    foreach (double x in new double[] { 6, 11 }) c(x - 0.5, 8 + b0, 2, 0.6, Colores.Ojo);
                    c(9 - 0.5 - abre, 9.4 - abre * 0.4 + b0, 1 + abre * 2, 0.5 + abre * 2.2, Colores.Ojo);
                    if (abre > 0.6) { c(8.2, 10.8 + b0, 1.6, 0.6, Colores.Rosa); c(12.6, 8.8 + b0, 0.7, 0.9, Colores.Azul); }
                    return;
                case Gesto.Mareada:
                    double giro = Paso(t, 5) ? 0.8 : 0;
                    foreach (double x in new double[] { 6, 11 })
                    {
                        c(x, 7.5 + b0, 0.75, 0.75, Colores.Ojo);
                        c(x - 0.8, 6.7 + giro + b0, 0.75, 0.75, Colores.Ojo);
                        c(x + 0.8, 8.3 - giro + b0, 0.75, 0.75, Colores.Ojo);
                        c(x + 0.8 - giro, 6.7 + b0, 0.75, 0.75, Colores.Ojo);
                        c(x - 0.8 + giro, 8.3 + b0, 0.75, 0.75, Colores.Ojo);
                    }
                    c(8, 9.8 + b0, 0.8, 0.6, Colores.Ojo);
                    c(8.8, 9.5 + b0, 0.8, 0.6, Colores.Ojo);
                    return;
                case Gesto.Come:
                    OjosFelices(c, b0);
                    Mejillas(c, b0, piel);
                    return;
                case Gesto.Pompas:
                    foreach (double x in new double[] { 6, 11 }) c(x + 0.5, 7 + b0, 1, 2, Colores.Ojo);
                    c(8.6, 9.3 + b0, 1, 1, Colores.Ojo);
                    return;
                case Gesto.Mariposa:
                    Point vuelo = Vuelo(pose.GestoT);
                    mx = Math.Max(-1, Math.Min(1, (vuelo.X - 8.5) / 4));
                    foreach (double x in new double[] { 6, 11 }) c(x + mx, 6.5 + b0, 1, 2, Colores.Ojo);
                    c(8.5, 9.2 + b0, 1, 0.7, Colores.Ojo);
                    return;
                case Gesto.Saluda:
                    foreach (double x in new double[] { 6, 11 })
                    {
                        if (pose.Parpadea) c(x, 8 + b0, 1, 0.6, Colores.Ojo);
                        else c(x, 7 + b0, 1, 2, Colores.Ojo);
                    }
                    Mejillas(c, b0, piel);
                    c(8, 9.2 + b0, 2, 0.9, Colores.Ojo);
                    return;
            }

            switch (pose.Animo)
            {
                case Animo.Escribe: my = 0.5; mx = Paso(t, 1.5) ? -0.5 : 0.5; break;
                case Animo.Lee: my = 0.5; mx = Math.Sin(t * 2.5); break;
                case Animo.Piensa: my = -0.5; mx = 0.5; break;
                case Animo.Busca: case Animo.Web: mx = Math.Sin(t * 1.8); break;
            }

            foreach (double x in new double[] { 6, 11 })
            {
                if (pose.Animo == Animo.Feliz) continue;
                if (pose.Animo == Animo.Duerme) c(x - 0.5, 8.4 + b0, 2, 0.6, Colores.Ojo);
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
                OjosFelices(c, b0);
                Mejillas(c, b0, piel);
                c(8, 9 + b0, 2, 1, Colores.Ojo);
            }
            else if (pose.Animo == Animo.Permiso) c(8.5, 9.5 + b0, 1, 1, Colores.Ojo);
            else if (pose.Animo == Animo.Triste)
            {
                c(8, 9.5 + b0, 2, 0.6, Colores.Ojo);
                c(12, 9 + b0 + (t * 3 % 3), 0.8, 1, Colores.Azul);
            }
        }

        // La mariposa llega por la derecha, se posa en la antena y se va por la izquierda.
        static Point Vuelo(double g)
        {
            if (g < 1.6)
            {
                double k = g / 1.6;
                return new Point(22 - 13.5 * k, 6 - 8 * k + Math.Sin(k * 9) * 1.6);
            }
            if (g < 4.6) return new Point(8.5, -2);
            double f = Math.Min(1, (g - 4.6) / 1.8);
            return new Point(8.5 - 15 * f, -2 + 5 * f + Math.Sin(f * 9) * 1.6);
        }

        // Lo que aparece con cada gesto: una galleta, un encargo, pompones…
        static void Utileria(Action<double, double, double, double, Brush> c, Pose pose, double t, double b0)
        {
            double g = pose.GestoT;
            if (pose.Gesto == Gesto.Come)
            {
                int queda = 12 - (int)(g / 2.5 * 12);
                for (int i = 0; i < 12; i++)
                    if (11 - i < queda) c(7 + i % 4, 9.3 + i / 4 + b0, 1, 1, i == 1 || i == 6 || i == 11 ? Colores.Chocolate : Colores.Masa);
            }
            else if (pose.Gesto == Gesto.Encarga)
            {
                double x = pose.Lado > 0 ? 17.2 : -2.2;
                c(x, 5.4 + b0, 3, 3.8, Colores.Papel);
                for (int i = 0; i < 3; i++) c(x + 0.5, 6 + i + b0, i == 2 ? 1.2 : 2, 0.4, Colores.Suave);
            }
            else if (pose.Gesto == Gesto.Anima)
            {
                bool compas = Paso(t, 7);
                foreach (bool derecha in new bool[] { false, true })
                {
                    double x = derecha ? 15 : 0, y = (derecha == compas ? 6 : 4) - 2.4 + b0;
                    c(x, y + 0.5, 3, 2, Colores.Ambar);
                    c(x + 0.5, y, 2, 3, Colores.Ambar);
                    c(x + (compas ? 0.5 : 1.5), y + 0.5, 1, 1, Colores.Crema);
                }
            }
            else if (pose.Gesto == Gesto.Pompas)
            {
                c(16, 3.4 + b0, 0.6, 3, Colores.GrisLuz);
                c(15.2, 1.2 + b0, 2.2, 0.6, Colores.Rosa);
                c(15.2, 3 + b0, 2.2, 0.6, Colores.Rosa);
                c(14.8, 1.6 + b0, 0.6, 1.6, Colores.Rosa);
                c(17.2, 1.6 + b0, 0.6, 1.6, Colores.Rosa);
            }
            else if (pose.Gesto == Gesto.Mareada)
            {
                for (int i = 0; i < 3; i++)
                {
                    double a = t * 5 + i * Math.PI * 2 / 3, x = 8.5 + Math.Cos(a) * 6, y = 2.4 + Math.Sin(a) * 1.3;
                    c(x - 0.5, y, 1.5, 0.5, Colores.Ambar);
                    c(x, y - 0.5, 0.5, 1.5, Colores.Ambar);
                }
            }
            else if (pose.Gesto == Gesto.Mariposa)
            {
                Point v = Vuelo(g);
                double ala = Paso(t, g > 1.6 && g < 4.6 ? 3 : 10) ? 1.6 : 0.8;
                c(v.X + 0.2, v.Y, 0.5, 2, Colores.Noche);
                c(v.X + 0.2 - ala, v.Y - 0.3, ala, 1.3, Colores.Ambar);
                c(v.X + 0.7, v.Y - 0.3, ala, 1.3, Colores.Ambar);
                c(v.X + 0.2 - ala * 0.7, v.Y + 1, ala * 0.7, 0.9, Colores.Rosa);
                c(v.X + 0.7, v.Y + 1, ala * 0.7, 0.9, Colores.Rosa);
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

        public static void Forma(DrawingContext dc, string[] filas, double x, double y, double lado, Brush color)
        {
            for (int f = 0; f < filas.Length; f++)
                for (int k = 0; k < filas[f].Length; k++)
                    if (filas[f][k] == 'x') dc.DrawRectangle(color, null, new Rect(Math.Round(x) + k * lado, Math.Round(y) + f * lado, lado, lado));
        }

        public static void Particulas(DrawingContext dc, List<Particula> lista)
        {
            foreach (Particula q in lista)
            {
                dc.PushOpacity(Math.Max(0, Math.Min(1, q.Vida / q.Total * 1.6)));
                if (q.Forma == BURBUJA) dc.DrawRectangle(Colores.PompaClara, null, new Rect(Math.Round(q.X), Math.Round(q.Y), 15, 15));
                if (q.Forma != null) Forma(dc, q.Forma, q.X, q.Y, 3, q.Color);
                else if (q.Letra == null) dc.DrawRectangle(q.Color, null, new Rect(Math.Round(q.X), Math.Round(q.Y), 5, 5));
                else dc.DrawText(Escribir(q.Letra, 13, q.Color, true, 0), new Point(q.X, q.Y));
                dc.Pop();
            }
        }
    }

    // Lo que salta alrededor de cada uno: símbolos, zetas, confeti, corazones, notas, pompas…
    public static class Chispas
    {
        static readonly string[] SIMBOLOS = { "{ }", ";", "</>", "=>", "( )", "+", "//" };
        static readonly Brush[] FIESTA = { Colores.Ambar, Colores.Verde, Colores.Azul, Colores.PielLuz };

        // cx y cabeza: centro y parte de arriba del personaje. espera: segundos hasta la próxima.
        public static Particula Soltar(Pose pose, Random azar, double cx, double cabeza, double p, out double espera)
        {
            espera = 0.05;
            if (pose.Hundida > 0.5) return null;
            Particula q = new Particula { X = cx + azar.Next(-34, 28) * p / 4, Y = cabeza + 22 * p / 4, Vida = 1.1, Total = 1.1 };
            switch (pose.Gesto)
            {
                case Gesto.Caricia:
                    espera = 0.3;
                    return Con(q, Dibujo.CORAZON, Colores.Rosa, azar.Next(-10, 11), -36, 1.2);
                case Gesto.Baila:
                    espera = 0.4;
                    return Con(q, Dibujo.NOTA, FIESTA[azar.Next(FIESTA.Length)], azar.Next(-22, 23), -42, 1.3);
                case Gesto.Pompas:
                    espera = 0.32;
                    q.X = cx + 24 * p / 4;
                    q.Y = cabeza + 4;
                    return pose.GestoT < 0.5 ? null : Con(q, Dibujo.BURBUJA, Colores.Pompa, azar.Next(-26, 44), -azar.Next(12, 34), 3.2);
                case Gesto.Come:
                    espera = 0.14;
                    q.Y = cabeza + 40 * p / 4;
                    q.Color = Colores.Masa;
                    q.VX = azar.Next(-34, 35);
                    q.VY = 26;
                    q.Vida = q.Total = 0.5;
                    return pose.GestoT > 2.4 ? null : q;
                case Gesto.Choca:
                    espera = 0.1;
                    q.X = cx + pose.Lado * 33 * p / 4 - 7;
                    q.Y = cabeza + 8;
                    return pose.GestoT > 0.45 ? null : Con(q, Dibujo.ESTRELLA, Colores.Ambar, azar.Next(-60, 61), -azar.Next(10, 70), 0.6);
                case Gesto.Ninguno: break;
                default: return null;
            }

            if (pose.Animo == Animo.Escribe)
            {
                espera = 0.22;
                q.Letra = SIMBOLOS[azar.Next(SIMBOLOS.Length)];
                q.Color = azar.Next(2) == 0 ? Colores.Ambar : Colores.Crema;
                q.VX = azar.Next(-14, 15);
                q.VY = -46;
                return q;
            }
            if (pose.Animo == Animo.Duerme)
            {
                espera = 1.6;
                q.Letra = "z";
                q.Color = Colores.Crema;
                q.X = cx + 26;
                q.VX = 8;
                q.VY = -16;
                q.Vida = q.Total = 2;
                return q;
            }
            if (pose.Animo == Animo.Feliz)
            {
                espera = 0.07;
                q.Color = FIESTA[azar.Next(FIESTA.Length)];
                q.VX = azar.Next(-60, 61);
                q.VY = -azar.Next(30, 90);
                return q;
            }
            return null;
        }

        static Particula Con(Particula q, string[] forma, Brush color, double vx, double vy, double vida)
        {
            q.Forma = forma;
            q.Color = color;
            q.VX = vx;
            q.VY = vy;
            q.Vida = q.Total = vida;
            return q;
        }

        public static void Mover(List<Particula> lista, double dt)
        {
            for (int i = lista.Count - 1; i >= 0; i--)
            {
                Particula q = lista[i];
                q.X += q.VX * dt;
                q.Y += q.VY * dt;
                q.Vida -= dt;
                if (q.Vida <= 0) lista.RemoveAt(i);
            }
        }
    }
}
