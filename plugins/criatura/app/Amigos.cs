// Los amigos: cada ayudante (subagente) de Claude llega a la pantalla como un amigo con su tarea.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace CriaturaApp
{
    // Reconoce un vaivén del ratón: caricias si pasa por encima, sacudidas si la llevan agarrada.
    public class Vaiven
    {
        const double PAUSA = 0.6;
        readonly double minimo;
        readonly int vueltasMinimas;
        double ultimoX, recorrido, ultima = double.MinValue;
        int lado, vueltas;

        public Vaiven(double recorridoMinimo, int cuantasVueltas) { minimo = recorridoMinimo; vueltasMinimas = cuantasVueltas; }

        public bool Mover(double x, double ahora)
        {
            if (ahora - ultima > PAUSA) { vueltas = 0; recorrido = 0; lado = 0; ultimoX = x; }
            ultima = ahora;
            int hacia = Math.Sign(x - ultimoX);
            if (hacia == 0) return vueltas >= vueltasMinimas;
            if (hacia != lado)
            {
                if (recorrido >= minimo) vueltas++;
                recorrido = 0;
                lado = hacia;
            }
            recorrido += Math.Abs(x - ultimoX);
            ultimoX = x;
            return vueltas >= vueltasMinimas;
        }
    }

    // Un subagente que trabaja ahora mismo. Solo datos: su dibujo es un Amigo.
    public class Ayudante
    {
        public string Id = "", Sesion = "", Tipo = "", Tarea = "";
        public Especie Especie;
        public bool Lazo, SinSitio;                 // SinSitio: ya están los seis en pantalla
        public Evento Paso;                         // lo último que hizo
        public DateTime Ultimo, Duda = DateTime.MaxValue;

        public string Nombre { get { return SinSitio ? Textos.Di("Otro amigo", "Another friend") : Pandilla.NombreDe(Especie, Lazo); } }
    }

    public class Pandilla
    {
        const double SEGUNDOS_SIN_NOTICIAS = 600, SEGUNDOS_DE_DUDA = 20, SEGUNDOS_TRAS_DESPEDIRSE = 3;
        const double CERCA = 66, HUECO = 58;
        const int MAX_ENCARGOS = 20, MAX_DESPEDIDOS = 60;
        static readonly Especie[] ESPECIES = { Especie.Lupa, Especie.Tecla, Especie.Chispa };

        public readonly List<Ayudante> Ayudantes = new List<Ayudante>();
        public readonly Random Azar = new Random();
        readonly Cuerpo jefa;
        readonly List<Amigo> amigos = new List<Amigo>();
        readonly List<Evento> encargos = new List<Evento>();   // tareas pedidas que aún no tienen amigo
        readonly Dictionary<string, DateTime> despedidos = new Dictionary<string, DateTime>();
        readonly HashSet<string> conAyuda = new HashSet<string>();
        Amigo voz;

        public Pandilla(Cuerpo duena) { jefa = duena; }

        public bool Hay { get { return amigos.Count > 0; } }
        public bool Hablando { get { return voz != null; } }
        public int TrabajandoEn(string sesion) { return Ayudantes.Count(a => a.Sesion == sesion); }
        // ¿Alguien ayudó desde la última vez que se preguntó por esta sesión?
        public bool Ayudaron(string sesion) { return conAyuda.Remove(sesion); }

        public static string NombreDe(Especie e, bool lazo)
        {
            switch (e)
            {
                case Especie.Lupa: return lazo ? "Lupi" : "Lupa";
                case Especie.Chispa: return lazo ? "Chispi" : "Chispa";
                default: return lazo ? "Tecli" : "Tecla";
            }
        }

        public Ayudante Buscar(string id) { return id == "" ? null : Ayudantes.FirstOrDefault(a => a.Id == id); }

        // ------------------------------------------------------------ quién hace qué

        public void Atender(Evento e)
        {
            if (e.Agente == "") { AtenderPrincipal(e); return; }
            if (e.Tipo == "vuelve") { Despedir(e.Agente, e); return; }

            DateTime adios;
            bool recien = despedidos.TryGetValue(e.Agente, out adios) && (e.Hora - adios).TotalSeconds < SEGUNDOS_TRAS_DESPEDIRSE;
            if (recien && e.Tipo != "llega") return; // un aviso que llegó tarde

            bool encarga = e.Categoria == "agente";
            Ayudante a = Buscar(e.Agente) ?? Nuevo(e, encarga ? "" : e.Oficio);
            a.Ultimo = e.Hora;
            a.Duda = DateTime.MaxValue;
            if (e.Tipo == "usa" || e.Tipo == "hizo" || e.Tipo == "fallo") a.Paso = e;
            if (encarga) AtenderEncargo(e); // un ayudante también puede pedir ayuda
        }

        void AtenderPrincipal(Evento e)
        {
            if (e.Tipo == "fin")
            {
                foreach (Ayudante a in Ayudantes.Where(k => k.Sesion == e.Sesion).ToList()) Despedir(a.Id, null);
                encargos.RemoveAll(k => k.Sesion == e.Sesion);
                conAyuda.Remove(e.Sesion);
            }
            else if (e.Tipo == "interrumpe")
            {
                // Quizá los pararon con la tarea: si no dan señales pronto, se van.
                foreach (Ayudante a in Ayudantes.Where(k => k.Sesion == e.Sesion)) a.Duda = e.Hora;
                encargos.RemoveAll(k => k.Sesion == e.Sesion);
            }
            else if (e.Categoria == "agente") AtenderEncargo(e);
        }

        // Los avisos llegan sin orden fijo: a veces primero la tarea y a veces primero el ayudante.
        void AtenderEncargo(Evento e)
        {
            if (e.Tipo == "usa")
            {
                Ayudante libre = Ayudantes.FirstOrDefault(a => a.Sesion == e.Sesion && a.Tarea == "" && a.Tipo == e.Oficio);
                if (libre != null) { libre.Tarea = e.Detalle; return; }
                encargos.Add(e);
                if (encargos.Count > MAX_ENCARGOS) encargos.RemoveAt(0);
                return;
            }
            if (e.Tipo != "hizo" && e.Tipo != "fallo") return;
            encargos.Remove(encargos.FirstOrDefault(k => k.Sesion == e.Sesion && k.Detalle == e.Detalle));
            Ayudante suyo = Buscar(e.Creado);
            if (suyo != null && e.Detalle != "") suyo.Tarea = e.Detalle;
            if (e.Acabado) Despedir(e.Creado, null);
        }

        Ayudante Nuevo(Evento e, string tipo)
        {
            Ayudante a = new Ayudante { Id = e.Agente, Sesion = e.Sesion, Tipo = tipo };
            Evento encargo = encargos.FirstOrDefault(k => k.Sesion == e.Sesion && k.Oficio == tipo)
                ?? encargos.FirstOrDefault(k => k.Sesion == e.Sesion);
            if (encargo != null) { a.Tarea = encargo.Detalle; encargos.Remove(encargo); }
            Vestir(a);
            Ayudantes.Add(a);
            conAyuda.Add(a.Sesion);
            return a;
        }

        // Cada amigo tiene su oficio. Si ya está ocupado viene su doble con lazo, o el que esté libre.
        void Vestir(Ayudante a)
        {
            Especie suya = EspecieDe(a.Tipo);
            bool propio = a.Tipo.StartsWith("criatura:", StringComparison.Ordinal);
            var libres = new bool[] { false, true }
                .SelectMany(lazo => ESPECIES.Select(e => new { Especie = e, Lazo = lazo }))
                .Where(o => !Ayudantes.Any(k => !k.SinSitio && k.Especie == o.Especie && k.Lazo == o.Lazo))
                .OrderBy(o => o.Especie == suya && (propio || !o.Lazo) ? 0 : 1)
                .ToList();
            a.SinSitio = libres.Count == 0;
            a.Especie = a.SinSitio ? suya : libres[0].Especie;
            a.Lazo = !a.SinSitio && libres[0].Lazo;
        }

        static Especie EspecieDe(string tipo)
        {
            string t = tipo.ToLowerInvariant();
            Func<string[], bool> tiene = delegate(string[] partes) { return partes.Any(p => t.Contains(p)); };
            if (tiene(new string[] { "lupa", "explor", "plan", "search", "research", "review", "guide", "fetch" })) return Especie.Lupa;
            if (tiene(new string[] { "chispa", "test", "verif", "build", "run", "check" })) return Especie.Chispa;
            return Especie.Tecla;
        }

        void Despedir(string id, Evento aviso)
        {
            Ayudante a = Buscar(id);
            if (a == null) return;
            if (aviso != null) { aviso.Detalle = a.Tarea; aviso.Quien = a.Nombre; }
            Ayudantes.Remove(a);
            if (despedidos.Count > MAX_DESPEDIDOS) despedidos.Clear();
            despedidos[id] = aviso == null ? DateTime.Now : aviso.Hora;
            Amigo figura = amigos.FirstOrDefault(k => k.Tarea == a);
            if (figura != null) figura.Terminar();
        }

        // ------------------------------------------------------------ en pantalla

        public void Vivir(double ahora, double dt)
        {
            foreach (Ayudante a in Ayudantes.ToList())
            {
                bool perdido = (DateTime.Now - a.Ultimo).TotalSeconds > SEGUNDOS_SIN_NOTICIAS;
                bool parado = a.Duda != DateTime.MaxValue && (DateTime.Now - a.Duda).TotalSeconds > SEGUNDOS_DE_DUDA;
                if (perdido || parado) { Despedir(a.Id, null); continue; }
                if (!a.SinSitio && !amigos.Any(k => k.Tarea == a)) Traer(a.Especie, a.Lazo).Empezar(a);
            }
            if (amigos.Count == 0) return;

            Colocar();
            foreach (Amigo a in amigos) a.Vivir(ahora, dt);
            foreach (Amigo a in amigos.Where(k => k.Lejos).ToList())
            {
                if (voz == a) voz = null;
                amigos.Remove(a);
                a.Close();
            }

            // Hablan de uno en uno, para que los globos no se tapen.
            if (voz != null && !voz.Habla) voz = null;
            if (voz != null) return;
            Amigo siguiente = amigos.FirstOrDefault(k => k.QuiereHablar);
            if (siguiente != null && jefa.CedePalabra()) DarVoz(siguiente);
        }

        public void DarVoz(Amigo a)
        {
            if (voz != null && voz != a) voz.Callar();
            voz = a;
            a.Hablar();
        }

        Amigo Traer(Especie e, bool lazo)
        {
            Amigo a = amigos.FirstOrDefault(k => k.Especie == e && k.Lazo == lazo);
            if (a != null) return a;
            a = new Amigo(this, jefa, e, lazo, amigos.Count(k => k.Llegando));
            amigos.Add(a);
            return a;
        }

        // Se ponen a los lados de la criatura; los que no caben ahí esperan en el suelo.
        void Colocar()
        {
            List<Amigo> grupo = amigos.Where(k => !k.SeVa).ToList();
            Rect piso = jefa.Piso, suelo = SystemParameters.WorkArea;
            int n = 0;
            foreach (double px in Sitios(jefa.Destino, piso.Left - 20, piso.Right + 20))
            {
                if (n == grupo.Count) return;
                grupo[n++].Sitio = new Point(px, piso.Top);
            }
            foreach (double px in Sitios(jefa.Destino, suelo.Left + 30, suelo.Right - 30))
            {
                if (n == grupo.Count) return;
                grupo[n++].Sitio = new Point(px, suelo.Bottom);
            }
        }

        static IEnumerable<double> Sitios(double centro, double izquierda, double derecha)
        {
            for (int k = 0; k < 60; k++)
            {
                double px = centro + (k % 2 == 0 ? 1 : -1) * (CERCA + k / 2 * HUECO);
                if (px >= izquierda && px <= derecha) yield return px;
            }
        }

        // ------------------------------------------------------------ jugar

        public void Visitar() { foreach (Especie e in ESPECIES) Traer(e, false).Visitar(); }

        public void Fiesta() { foreach (Amigo a in amigos) a.Bailar(); }

        public void Encima() { foreach (Amigo a in amigos) Ventanas.Encima(a); }

        public void Mostrar(Visibility v) { foreach (Amigo a in amigos) a.Visibility = v; }
    }

    // Un amigo en pantalla: llega corriendo, trabaja en lo suyo, lo celebra y se va.
    public class Amigo : Window
    {
        enum Momento { Llega, Trabaja, Celebra, Espera, SeVa }

        const double ANCHO = 240, ALTO = 140, CELDA = 3, ALTURA = Dibujo.FILAS * CELDA;
        const double ANDAR = 130, CORRER = 380, SALTO = 0.55, DESDE_LEJOS = 50;
        const double SITIO_PARA_GLOBO = 64;
        const double SEGUNDOS_VISITA = 16, SEGUNDOS_ESPERA = 25;

        public readonly Especie Especie;
        public readonly bool Lazo;
        public Ayudante Tarea { get; private set; }
        public Point Sitio;
        public bool Lejos { get; private set; }

        readonly Pandilla casa;
        readonly Cuerpo jefa;
        readonly Lienzo lienzo = new Lienzo();
        readonly Pose pose = new Pose();
        readonly List<Particula> particulas = new List<Particula>();
        readonly Vaiven caricias = new Vaiven(10, 3);
        Momento momento = Momento.Llega;
        Animo animo = Animo.Normal;
        double x, y, ahora, hasta, gestoDesde, sigGesto, sigParticula, sigParpadeo, finParpadeo, aplastadoHasta;
        bool salta, andando, acabo;
        double saltoDesde;
        Point salto0, salto1;
        Evento visto;
        double vistoDesde;
        string globo = "", dicha = "";
        double globoSegundos, globoHasta = -1;

        static Rect Area { get { return SystemParameters.WorkArea; } }
        public double X { get { return x; } }
        public double Y { get { return y; } }
        public bool SeVa { get { return momento == Momento.SeVa; } }
        public bool Llegando { get { return momento == Momento.Llega; } }
        public bool QuiereHablar { get { return globo != "" && globoHasta < 0 && momento != Momento.Llega; } }
        public bool Habla { get { return globoHasta > ahora; } }
        string Nombre { get { return Pandilla.NombreDe(Especie, Lazo); } }

        public Amigo(Pandilla pandilla, Cuerpo duena, Especie especie, bool lazo, int enFila)
        {
            casa = pandilla;
            jefa = duena;
            Especie = especie;
            Lazo = lazo;
            pose.Especie = especie;
            pose.Lazo = lazo;
            Title = Nombre;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            Width = ANCHO;
            Height = ALTO;
            Cursor = Cursors.Hand;
            Content = lienzo;
            lienzo.Pintar = Pintar;
            x = Area.Right + DESDE_LEJOS + enFila * 60;
            y = Area.Bottom;
            Sitio = new Point(x, y);
            Left = x - ANCHO / 2;
            Top = y - ALTO;
            MouseLeftButtonUp += delegate { Tocar(); };
            MouseRightButtonUp += delegate { jefa.AbrirMenu(this); };
            MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!caricias.Mover(e.GetPosition(this).X, ahora)) return;
                if (pose.Gesto == Gesto.Caricia) gestoDesde = ahora;
                else Hacer(Gesto.Caricia, 1);
            };
            Show();
            Ventanas.SinFoco(this);
        }

        // ------------------------------------------------------------ lo que le pasa

        public void Empezar(Ayudante a)
        {
            Tarea = a;
            acabo = false;
            dicha = "";
            visto = null;
            momento = Momento.Llega;
        }

        public void Visitar()
        {
            if (Tarea != null) return;
            if (momento == Momento.Espera) Esperar(SEGUNDOS_VISITA);
            else momento = Momento.Llega;
        }

        public void Terminar()
        {
            if (momento == Momento.Llega) acabo = true; // primero llega y luego lo celebra
            else Celebrar();
        }

        void Celebrar()
        {
            Tarea = null;
            acabo = false;
            momento = Momento.Celebra;
            animo = Animo.Feliz;
            hasta = ahora + 2;
            Decir(Textos.Di("¡Listo!", "Done!"), 1.6);
            if (jefa.Chocar(this)) Hacer(Gesto.Choca, jefa.CentroX > x ? 1 : -1);
        }

        void Esperar(double segundos)
        {
            Tarea = null;
            momento = Momento.Espera;
            animo = Animo.Normal;
            hasta = ahora + segundos;
            sigGesto = ahora + 2 + casa.Azar.NextDouble() * 3;
        }

        public void Bailar()
        {
            if (momento != Momento.Espera && momento != Momento.Celebra) return;
            Esperar(Dibujo.Duracion(Gesto.Baila) + 0.2);
            Hacer(Gesto.Baila, 1);
        }

        void Tocar()
        {
            Hacer(Gesto.Caricia, 1);
            Decir(Tarea == null ? Textos.Di("¡Hola! Soy ", "Hi! I'm ") + Nombre + "."
                : Nombre + ": " + (Tarea.Tarea == "" ? Textos.Di("ayudando", "helping") : Tarea.Tarea), 3);
            casa.DarVoz(this);
        }

        void Hacer(Gesto g, int lado)
        {
            pose.Gesto = g;
            pose.Lado = lado;
            gestoDesde = ahora;
            sigParticula = 0;
        }

        void Decir(string texto, double segundos)
        {
            globo = texto;
            globoSegundos = segundos;
            globoHasta = -1;
        }

        public void Hablar() { globoHasta = ahora + globoSegundos; }
        public void Callar() { globo = ""; globoHasta = -1; }

        // ------------------------------------------------------------ cada instante

        public void Vivir(double t, double dt)
        {
            ahora = t;
            if (globoHasta >= 0 && ahora > globoHasta) Callar();
            Moverse(dt);
            Actuar();
            Gesticular(dt);
            Ventanas.Mover(this, x - ANCHO / 2, y - ALTO);
            lienzo.InvalidateVisual();
        }

        void Actuar()
        {
            bool quieto = !salta && !andando;
            if (momento == Momento.Llega && quieto) Llegar();
            else if (momento == Momento.Trabaja)
            {
                animo = AnimoDeTarea();
                if (Tarea.Tarea != "" && Tarea.Tarea != dicha)
                {
                    dicha = Tarea.Tarea;
                    Decir(dicha, 3);
                }
            }
            else if (momento == Momento.Celebra && ahora > hasta) Esperar(SEGUNDOS_ESPERA);
            else if (momento == Momento.Espera && pose.Gesto == Gesto.Ninguno)
            {
                if (ahora > hasta) { momento = Momento.SeVa; Decir(Textos.Di("¡Hasta luego!", "See you!"), 1.5); }
                else if (ahora > sigGesto && quieto)
                {
                    sigGesto = ahora + 4 + casa.Azar.NextDouble() * 5;
                    Gesto[] ocio = { Gesto.Saluda, Gesto.Baila, Gesto.Bosteza, Gesto.Anima };
                    Hacer(casa.Ayudantes.Count > 0 ? Gesto.Anima : ocio[casa.Azar.Next(ocio.Length)], 1);
                }
            }
            else if (momento == Momento.SeVa && x >= Area.Right + DESDE_LEJOS - 5) Lejos = true;
        }

        void Llegar()
        {
            if (Tarea == null)
            {
                Esperar(SEGUNDOS_VISITA);
                Hacer(Gesto.Saluda, 1);
                Decir(Textos.Di("¡Hola! Soy ", "Hi! I'm ") + Nombre + ".", 1.8);
                return;
            }
            if (acabo) { Celebrar(); return; }
            momento = Momento.Trabaja;
            jefa.Encargar(this);
            Hacer(Gesto.Saluda, 1);
            if (Tarea.Tarea == "") Decir(Textos.Di("¡Yo te ayudo!", "I'll help!"), 2);
        }

        Animo AnimoDeTarea()
        {
            if (jefa.EsperaPermiso(Tarea)) return Animo.Permiso;
            Evento p = Tarea.Paso;
            if (p == null) return Animo.Lee; // todavía está leyendo su encargo
            if (p != visto) { visto = p; vistoDesde = ahora; }
            if (p.Tipo == "fallo") return ahora - vistoDesde < 2.5 ? Animo.Triste : Animo.Piensa;
            if (p.Tipo == "hizo" && ahora - vistoDesde > 2.2) return Animo.Piensa;
            return Cuerpo.AnimoDe(p.Categoria);
        }

        // ------------------------------------------------------------ moverse

        void Moverse(double dt)
        {
            pose.Camina = false;
            if (salta)
            {
                double k = Math.Min(1, (ahora - saltoDesde) / SALTO);
                x = salto0.X + (salto1.X - salto0.X) * k;
                y = salto0.Y + (salto1.Y - salto0.Y) * k - 4 * 60 * k * (1 - k);
                pose.MiraX = Math.Sign(salto1.X - salto0.X);
                if (k >= 1) { salta = false; aplastadoHasta = ahora + 0.14; }
                return;
            }

            Point meta = SeVa ? new Point(Area.Right + DESDE_LEJOS, Area.Bottom) : Sitio;
            double falta = meta.X - x, sube = meta.Y - y;
            bool enElSuelo = Math.Abs(y - Area.Bottom) < 3;
            if (Math.Abs(sube) > 40 && (!enElSuelo || Math.Abs(falta) < 130)) { Saltar(meta); return; }
            if (Math.Abs(sube) <= 40) y = meta.Y; // están moviendo la ventana que pisa

            // Ya en su sitio no corrige cada paso de la criatura, solo cuando se aleja.
            double margen = andando || momento == Momento.Llega || SeVa ? 3 : 26;
            andando = Math.Abs(falta) > margen;
            if (!andando) return;
            bool corre = Math.Abs(falta) > 160 || SeVa;
            x += Math.Sign(falta) * Math.Min(Math.Abs(falta), (corre ? CORRER : ANDAR) * dt);
            pose.Camina = true;
            pose.MiraX = Math.Sign(falta);
        }

        void Saltar(Point meta)
        {
            salta = true;
            andando = false;
            saltoDesde = ahora;
            salto0 = new Point(x, y);
            // Al irse baja casi en vertical y luego corre; si no, cae justo en su sitio.
            salto1 = SeVa ? new Point(x + 40, meta.Y) : meta;
        }

        // ------------------------------------------------------------ gestos

        void Gesticular(double dt)
        {
            pose.Animo = animo;
            pose.Tiempo = ahora + (int)Especie * 0.37 + (Lazo ? 0.2 : 0); // que no se muevan todos a la vez
            pose.EnElAire = salta;
            pose.Estira = ahora < aplastadoHasta ? 0.8 : salta ? 1.08 : 1;
            pose.GestoT = ahora - gestoDesde;
            if (pose.Gesto != Gesto.Ninguno && (salta || andando || animo == Animo.Permiso || pose.GestoT > Dibujo.Duracion(pose.Gesto)))
                pose.Gesto = Gesto.Ninguno;

            if (ahora > sigParpadeo)
            {
                finParpadeo = ahora + 0.13;
                sigParpadeo = ahora + 2 + casa.Azar.NextDouble() * 4;
            }
            pose.Parpadea = ahora < finParpadeo;
            if (!andando && !salta && animo == Animo.Normal) pose.MiraX = Math.Sign(jefa.CentroX - x);

            if (ahora > sigParticula)
            {
                double espera;
                Particula q = Chispas.Soltar(pose, casa.Azar, ANCHO / 2, ALTO - ALTURA, CELDA, out espera);
                sigParticula = ahora + espera;
                if (q != null) particulas.Add(q);
            }
            Chispas.Mover(particulas, dt);
        }

        void Pintar(DrawingContext dc)
        {
            Dibujo.Particulas(dc, particulas);
            Dibujo.Criatura(dc, pose, new Point(ANCHO / 2, ALTO), CELDA);
            double cabeza = ALTO - ALTURA - 8;
            if (!Habla || y - ALTO + cabeza - Area.Top < SITIO_PARA_GLOBO) return;
            double izq = Math.Max(2, Area.Left + 6 - (x - ANCHO / 2));
            double der = Math.Min(ANCHO - 2, Area.Right - 6 - (x - ANCHO / 2));
            Dibujo.Globo(dc, globo, new Point(ANCHO / 2, cabeza), new Rect(izq, 0, Math.Max(60, der - izq), ALTO), Colores.De(Especie).Piel);
        }
    }
}
