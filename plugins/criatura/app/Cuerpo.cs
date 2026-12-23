// El comportamiento: cómo se mueve, cuándo se esconde y cómo reacciona a Claude.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace CriaturaApp
{
    public static class Programa
    {
        public static void Iniciar(string carpeta, bool llamar)
        {
            bool primera;
            string nombre = "Criatura-" + Almacen.Casa.ToLowerInvariant().Replace('\\', '/').GetHashCode().ToString("x");
            using (Mutex unica = new Mutex(true, nombre, out primera))
            {
                if (!primera) return;
                Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
                {
                    Almacen.AnotarError(e.Exception);
                    e.Handled = true;
                };
                Cuerpo cuerpo = new Cuerpo(carpeta);
                app.Startup += delegate { cuerpo.Nacer(llamar); };
                app.Exit += delegate { cuerpo.Datos.Apagar(); };
                app.Run();
            }
        }
    }

    public enum Suelo { Pantalla, Codigo, Panel }

    // La superficie donde se pinta todo: criatura, globo y partículas.
    public class Lienzo : FrameworkElement
    {
        public Action<DrawingContext> Pintar;
        public Lienzo() { RenderOptions.SetEdgeMode(this, EdgeMode.Aliased); }
        protected override void OnRender(DrawingContext dc) { if (Pintar != null) Pintar(dc); }
    }

    public class Cuerpo : Window
    {
        const double ANCHO = 520, ALTO = 210, CELDA = 4;
        const double ALTURA = Dibujo.FILAS * CELDA;
        const double ASOMADA = 0.38, TIMIDA = 0.74, FUERA_DE_VISTA = 1.0;
        const double ANDAR = 70, CORRER = 430, GRAVEDAD = 2600;
        const double SITIO_PARA_GLOBO = 64;
        const double SEGUNDOS_HASTA_ESCONDERSE = 25, SEGUNDOS_HASTA_DORMIR = 240, SEGUNDOS_TRABAJO_MAXIMO = 600;
        const double SEGUNDOS_PARA_AVISAR = 1.5, REBOTE = 0.6;

        public readonly Almacen Datos = new Almacen();
        public readonly List<Sesion> Sesiones = new List<Sesion>();
        public readonly List<Evento> Actividad = new List<Evento>();
        public Animo Animo = Animo.Normal;
        public readonly Pandilla Pandilla;

        readonly string carpeta;
        readonly Lienzo lienzo = new Lienzo();
        readonly DispatcherTimer ritmo = new DispatcherTimer(DispatcherPriority.Render);
        readonly Stopwatch reloj = Stopwatch.StartNew();
        readonly Random azar = new Random();
        readonly List<Particula> particulas = new List<Particula>();
        readonly Pose pose = new Pose();
        readonly HashSet<string> proyectosAbiertos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Panel panel;
        Tirador tirador;

        // posición: X es el centro de la criatura e Y el suelo que pisa
        double x, y, velX, velY, hundida = 1, hundidaMeta = 1, destinoX;
        Suelo suelo = Suelo.Pantalla, destinoSuelo = Suelo.Pantalla;
        bool corre, enElAire, agarrada, movida, oculta, apartada, cae;
        double saltoInicio, saltoDuracion, saltoX0, saltoY0, saltoX1;
        Point agarre;
        Rect code = Rect.Empty;

        // ritmo interno
        double ahora, anterior, sigDecision, sigEventos, sigVigilancia, sigLatido, sigParpadeo, finParpadeo, sigParticula;
        double animoHasta = double.MaxValue, ultimaNoticia, aplastadaHasta;
        readonly Dictionary<string, double> permisos = new Dictionary<string, double>(); // quién espera y desde cuándo
        string globo = "", archivoGlobo = "", proyectoGlobo = "";
        int lineaGlobo;
        double globoDesde, globoHasta;
        Rect zonaGlobo = Rect.Empty;

        // juegos
        double gestoDesde;
        readonly Vaiven caricias = new Vaiven(12, 3), sacudidas = new Vaiven(30, 4);
        bool mareo, lanzada;

        public Cuerpo(string carpetaApp)
        {
            carpeta = carpetaApp;
            Pandilla = new Pandilla(this);
            Title = "Criatura";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            Width = ANCHO;
            Height = ALTO;
            Content = lienzo;
            lienzo.Pintar = Pintar;
            MouseLeftButtonDown += Agarrar;
            MouseMove += Arrastrar;
            MouseLeftButtonUp += Soltar;
            MouseRightButtonUp += delegate { AbrirMenu(this); };
        }

        static Rect Area { get { return SystemParameters.WorkArea; } }
        public bool PanelAbierto { get { return panel.IsVisible; } }
        bool Trabaja { get { return Animo == Animo.Piensa || (Animo >= Animo.Escribe && Animo <= Animo.Otra); } }
        public double CentroX { get { return x; } }
        public double Destino { get { return destinoX; } }
        // El suelo donde está o al que va, para que sus amigos se pongan al lado.
        public Rect Piso { get { Rect r; if (!Superficie(destinoSuelo, out r)) Superficie(Suelo.Pantalla, out r); return r; } }

        // ------------------------------------------------------------ nacer y morir

        public void Nacer(bool llamar)
        {
            x = destinoX = Area.Right - 260;
            y = Area.Bottom;
            Left = x - ANCHO / 2;
            Top = y - ALTO;
            Show();
            Ventanas.MedirEscala(this);
            Ventanas.SinFoco(this);

            panel = Panel.Cargar(this, carpeta);
            tirador = new Tirador(this);
            tirador.Show();
            Ventanas.SinFoco(tirador);
            if (Ventanas.RegistrarAtajo(this))
                HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(AlAtajo);

            foreach (Evento e in Datos.LeerHistoria())
                if ((DateTime.Now - e.Hora).TotalHours < 12) Recordar(e);
            Datos.Latir();

            hundidaMeta = 0;
            Hablar(Textos.Di("¡Hola! Aquí estoy.", "Hi! Here I am."), 4);
            sigDecision = 5;
            if (llamar) Llamar();
            ritmo.Interval = TimeSpan.FromMilliseconds(33);
            ritmo.Tick += Vivir;
            ritmo.Start();
        }

        IntPtr AlAtajo(IntPtr v, int mensaje, IntPtr w, IntPtr l, ref bool hecho)
        {
            if (mensaje == Ventanas.MENSAJE_ATAJO) { Alternar(); hecho = true; }
            return IntPtr.Zero;
        }

        public void Cerrar() { Application.Current.Shutdown(); }

        // ------------------------------------------------------------ cada instante

        void Vivir(object s, EventArgs e)
        {
            anterior = ahora;
            ahora = reloj.Elapsed.TotalSeconds;
            double dt = Math.Min(0.1, ahora - anterior);

            if (ahora > sigEventos)
            {
                sigEventos = ahora + 0.15;
                foreach (Evento ev in Datos.LeerNuevos()) { Recordar(ev); Reaccionar(ev); }
            }
            if (ahora > sigVigilancia) { sigVigilancia = ahora + 0.4; Vigilar(); }
            if (ahora > sigLatido) { sigLatido = ahora + 10; Datos.Latir(); }
            if (apartada) return;

            ActualizarAnimo();
            Decidir();
            Moverse(dt);
            Gesticular(dt);
            Pandilla.Vivir(ahora, dt);
            Ventanas.Mover(this, x - ANCHO / 2, y - ALTO);
            lienzo.InvalidateVisual();
            bool tranquila = !enElAire && !agarrada && particulas.Count == 0 && !Trabaja && !Pandilla.Hay && pose.Gesto == Gesto.Ninguno && Math.Abs(hundida - hundidaMeta) < 0.01 && !pose.Camina;
            ritmo.Interval = TimeSpan.FromMilliseconds(tranquila ? 66 : 33);
        }

        void Vigilar()
        {
            bool aparte = Ventanas.PantallaCompleta();
            if (aparte != apartada)
            {
                apartada = aparte;
                Visibility = aparte ? Visibility.Hidden : Visibility.Visible;
                tirador.Visibility = Visibility;
                Pandilla.Mostrar(Visibility);
            }
            if (apartada) return;

            code = Ventanas.BuscarCode(proyectoGlobo == "" ? "" : new Sesion { Proyecto = proyectoGlobo }.Nombre);
            Ventanas.Encima(this);
            Ventanas.Encima(tirador);
            Pandilla.Encima();
            tirador.Actualizar(Animo, Datos.CuantasPendientes());
        }

        void ActualizarAnimo()
        {
            // Muchas peticiones se aprueban solas: solo avisa si sigue esperando.
            string quien = permisos.Keys.FirstOrDefault(k => ahora - permisos[k] > SEGUNDOS_PARA_AVISAR);
            if (quien != null && Animo != Animo.Permiso)
            {
                Salir();
                Sentir(Animo.Permiso, double.MaxValue);
                Ayudante a = Pandilla.Buscar(quien.Substring(quien.IndexOf('/') + 1));
                Hablar(a == null ? Textos.Di("¡Necesito tu permiso para seguir!", "I need your permission to continue!")
                    : a.Nombre + Textos.Di(" necesita tu permiso para seguir.", " needs your permission to continue."), 3600);
            }
            // Si una sesión se cerró de golpe, no se queda trabajando para siempre.
            foreach (Sesion q in Sesiones)
                if ((DateTime.Now - q.Ultimo).TotalSeconds > SEGUNDOS_TRABAJO_MAXIMO) q.Estado = EstadoSesion.EnPausa;
            if (Trabaja && animoHasta == double.MaxValue && Sesiones.All(q => q.Estado == EstadoSesion.EnPausa)) animoHasta = ahora;
            if (ahora > animoHasta)
                Sentir(Sesiones.Any(q => q.Estado == EstadoSesion.Trabaja) ? Animo.Piensa : Animo.Normal, double.MaxValue);
        }

        void Sentir(Animo a, double segundos)
        {
            if (Animo != a) sigDecision = Math.Min(sigDecision, ahora + 0.3);
            Animo = a;
            animoHasta = segundos == double.MaxValue ? segundos : ahora + segundos;
        }

        // ------------------------------------------------------------ gestos por gusto

        public void Hacer(Gesto g, int lado)
        {
            pose.Gesto = g;
            pose.GestoT = 0;
            pose.Lado = lado;
            gestoDesde = ahora;
            sigParticula = 0;
            if (!enElAire) { destinoX = x; destinoSuelo = suelo; } // se queda quieta mientras tanto
            sigDecision = Math.Max(sigDecision, ahora + Dibujo.Duracion(g) + 0.4);
        }

        void Jugar(Gesto g, string frase)
        {
            ultimaNoticia = ahora;
            Salir();
            Hacer(g, 1);
            if (frase != "") Hablar(frase, 3);
        }

        void AlAcabar(Gesto g)
        {
            if (g != Gesto.Come) return;
            Hacer(Gesto.Caricia, 1);
            Hablar(Textos.Di("¡Qué rica! Gracias.", "Yum! Thank you."), 3);
        }

        // ------------------------------------------------------------ con sus amigos

        bool AlLado(Amigo a, double distancia)
        {
            return !enElAire && !agarrada && !oculta && !pose.Camina && Math.Abs(a.X - x) < distancia && Math.Abs(a.Y - y) < 4;
        }

        // Le entrega su parte del trabajo al amigo que acaba de llegar.
        public void Encargar(Amigo a) { if (AlLado(a, 220) && Animo != Animo.Permiso) Hacer(Gesto.Encarga, a.X > x ? 1 : -1); }

        public bool Chocar(Amigo a)
        {
            if (!AlLado(a, 90) || Animo == Animo.Permiso) return false;
            Hacer(Gesto.Choca, a.X > x ? 1 : -1);
            return true;
        }

        // Los globos salen de uno en uno: deja hablar a un amigo si ella ya tuvo su momento.
        public bool CedePalabra()
        {
            if (Animo == Animo.Permiso) return false;
            if (ahora < globoHasta && ahora - globoDesde < 1.4) return false;
            globoHasta = Math.Min(globoHasta, ahora);
            return true;
        }

        static string Clave(string sesion, string agente) { return sesion + "/" + agente; }

        public bool EsperaPermiso(Ayudante a)
        {
            double desde;
            return permisos.TryGetValue(Clave(a.Sesion, a.Id), out desde) && ahora - desde > SEGUNDOS_PARA_AVISAR;
        }

        // ------------------------------------------------------------ decidir

        bool Superficie(Suelo cual, out Rect r)
        {
            r = Rect.Empty;
            if (cual == Suelo.Pantalla) r = new Rect(Area.Left + 50, Area.Bottom, Area.Width - 100, 0);
            else if (cual == Suelo.Panel && panel.IsVisible) r = new Rect(panel.Left + 50, panel.Top, panel.ActualWidth - 100, 0);
            // Con VS Code maximizado no cabe encima: se queda en el suelo.
            else if (cual == Suelo.Codigo && !code.IsEmpty && code.Top > Area.Top + ALTURA + 8 && code.Width > 200)
                r = new Rect(code.Left + 60, code.Top, code.Width - 120, 0);
            return !r.IsEmpty;
        }

        void Ir(Suelo cual, double donde, bool corriendo)
        {
            Rect r;
            if (!Superficie(cual, out r)) { cual = Suelo.Pantalla; Superficie(cual, out r); }
            destinoSuelo = cual;
            destinoX = Math.Max(r.Left, Math.Min(r.Right, donde));
            corre = corriendo;
        }

        void Decidir()
        {
            if (enElAire || agarrada || ahora < sigDecision) return;
            if (pose.Gesto != Gesto.Ninguno && !panel.IsVisible && Animo != Animo.Permiso) return;
            Rect r;

            if (panel.IsVisible)
            {
                if (suelo != Suelo.Panel) Ir(Suelo.Panel, panel.Left + panel.ActualWidth * 0.3, true);
                sigDecision = ahora + 1;
                return;
            }
            if (Trabaja || Animo == Animo.Permiso)
            {
                Salir();
                Suelo donde = Superficie(Suelo.Codigo, out r) ? Suelo.Codigo : Suelo.Pantalla;
                if (donde == Suelo.Pantalla) Superficie(donde, out r);
                double centro = suelo == donde ? x : Math.Max(r.Left, Math.Min(r.Right, donde == Suelo.Codigo ? r.Left + r.Width * 0.6 : x));
                int paseo = Pandilla.Hay ? 0 : 70; // con amigos al lado no se pasea: los haría correr detrás
                Ir(donde, centro + azar.Next(-paseo, paseo + 1), suelo != donde);
                sigDecision = ahora + azar.Next(4, 9);
                return;
            }
            if (Animo == Animo.Feliz || Animo == Animo.Triste) { sigDecision = ahora + 1; return; }

            if (Pandilla.Hay)
            {
                // Espera con ellos: los anima si trabajan y juega si están de visita.
                ultimaNoticia = ahora;
                Salir();
                if (azar.Next(3) == 0) Hacer(Pandilla.Ayudantes.Count > 0 ? Gesto.Anima : Gesto.Pompas, 1);
                sigDecision = ahora + azar.Next(4, 9);
                return;
            }

            double quieta = ahora - ultimaNoticia;
            if (oculta) { VidaEscondida(quieta); return; }
            if (quieta > SEGUNDOS_HASTA_ESCONDERSE && ahora > globoHasta) { Esconderse(); return; }

            Superficie(suelo, out r);
            int suerte = azar.Next(10);
            sigDecision = ahora + azar.Next(3, 8);
            if (suerte < 6) Ir(suelo, x + azar.Next(-260, 261), false);
            else if (suerte < 7) pose.MiraX = azar.Next(-1, 2);
            else Hacer(OCIO[azar.Next(OCIO.Length)], 1);
        }

        static readonly Gesto[] OCIO = { Gesto.Mariposa, Gesto.Baila, Gesto.Bosteza, Gesto.Pompas, Gesto.Saluda };
        static readonly Gesto[] OCIO_ASOMADA = { Gesto.Mariposa, Gesto.Bosteza, Gesto.Saluda };

        void VidaEscondida(double quieta)
        {
            if (hundidaMeta >= FUERA_DE_VISTA)
            {
                // Estaba bajo el borde: vuelve a asomarse un poco más allá.
                Rect r;
                Superficie(suelo, out r);
                x = Math.Max(r.Left, Math.Min(r.Right, x + azar.Next(-320, 321)));
                destinoX = x;
                hundidaMeta = ASOMADA;
                sigDecision = ahora + azar.Next(8, 20);
                if (azar.Next(3) == 0) Hacer(OCIO_ASOMADA[azar.Next(OCIO_ASOMADA.Length)], 1);
            }
            else if (quieta > SEGUNDOS_HASTA_DORMIR)
            {
                if (Animo == Animo.Normal) Sentir(Animo.Duerme, double.MaxValue);
                hundidaMeta = ASOMADA;
                sigDecision = ahora + 30;
            }
            else
            {
                hundidaMeta = FUERA_DE_VISTA;
                sigDecision = ahora + 1.2 + azar.NextDouble() * 2;
            }
        }

        public void Esconderse()
        {
            oculta = true;
            destinoX = x;
            destinoSuelo = suelo;
            hundidaMeta = ASOMADA;
            sigDecision = ahora + azar.Next(8, 18);
        }

        void Salir()
        {
            oculta = false;
            hundidaMeta = 0;
            if (Animo != Animo.Duerme) return;
            Sentir(Animo.Normal, double.MaxValue);
            Hacer(Gesto.Bosteza, 1); // recién levantada
        }

        // ------------------------------------------------------------ llamar

        public void Alternar() { if (panel.IsVisible) panel.Ocultar(); else Llamar(); }

        public void Llamar()
        {
            ultimaNoticia = ahora;
            Salir();
            globoHasta = 0;
            panel.Abrir(tirador.Top + tirador.Height / 2);
            sigDecision = 0;
        }

        public void AlCerrarPanel()
        {
            ultimaNoticia = ahora;
            sigDecision = ahora + 2;
        }

        public void Hablar(string texto, double segundos)
        {
            globo = texto;
            archivoGlobo = "";
            globoDesde = ahora;
            globoHasta = ahora + segundos;
        }

        // ------------------------------------------------------------ moverse

        void Moverse(double dt)
        {
            pose.Camina = false;
            if (agarrada) { pose.EnElAire = true; return; }

            Rect r;
            if (enElAire) { Volar(dt); return; }
            if (!Superficie(suelo, out r)) { Caer(0); return; } // cerraron o minimizaron la ventana
            if (Math.Abs(r.Top - y) > 60 && suelo != Suelo.Pantalla) { Caer(0); return; }
            y = r.Top;
            x = Math.Max(r.Left, Math.Min(r.Right, x));

            // esconderse o asomarse; tímida si el ratón se acerca
            double meta = hundidaMeta;
            if (oculta && meta < TIMIDA)
            {
                Point raton = Ventanas.Raton();
                if (Math.Abs(raton.X - x) < 90 && Math.Abs(raton.Y - (y - 20)) < 90) meta = TIMIDA;
            }
            hundida += (meta - hundida) * Math.Min(1, dt * 9);
            if (oculta) return;

            double falta = destinoX - x;
            if (destinoSuelo != suelo)
            {
                Rect otra;
                if (!Superficie(destinoSuelo, out otra)) { destinoSuelo = suelo; return; }
                bool lejos = Math.Abs(falta) > 300 && destinoX > r.Left && destinoX < r.Right;
                if (!lejos) { Saltar(); return; }
            }
            if (Math.Abs(falta) < 3) return;
            double paso = Math.Min(Math.Abs(falta), (corre ? CORRER : ANDAR) * dt);
            x += Math.Sign(falta) * paso;
            pose.Camina = true;
            pose.MiraX = Math.Sign(falta);
        }

        void Saltar()
        {
            Rect meta;
            Superficie(destinoSuelo, out meta);
            enElAire = true;
            cae = false;
            saltoInicio = ahora;
            saltoX0 = x;
            saltoY0 = y;
            saltoX1 = destinoX;
            double distancia = Math.Sqrt(Math.Pow(saltoX1 - x, 2) + Math.Pow(meta.Top - y, 2));
            saltoDuracion = Math.Max(0.45, Math.Min(1.0, distancia / 900));
            hundida = 0;
        }

        void Caer(double impulsoX)
        {
            enElAire = true;
            cae = true;
            velX = impulsoX;
            velY = 0;
            hundida = 0;
            hundidaMeta = 0;
        }

        void Volar(double dt)
        {
            pose.EnElAire = true;
            Rect r;
            if (cae)
            {
                double antes = y;
                velY += GRAVEDAD * dt;
                y += velY * dt;
                x += velX * dt;
                if (x < Area.Left + 40 || x > Area.Right - 40)
                {
                    x = Math.Max(Area.Left + 40, Math.Min(Area.Right - 40, x));
                    if (Math.Abs(velX) > 200) mareo = true; // rebotó contra el borde
                    velX = -velX * REBOTE;
                }
                foreach (Suelo candidato in new Suelo[] { Suelo.Panel, Suelo.Codigo, Suelo.Pantalla })
                {
                    if (!Superficie(candidato, out r) || x < r.Left - 40 || x > r.Right + 40) continue;
                    bool cruza = antes <= r.Top + 1 && y >= r.Top;
                    if (cruza || (candidato == Suelo.Pantalla && y >= r.Top)) { Aterrizar(candidato, r.Top); return; }
                }
                return;
            }

            if (!Superficie(destinoSuelo, out r)) { Caer(0); return; }
            double k = Math.Min(1, (ahora - saltoInicio) / saltoDuracion);
            double altura = 70 + Math.Abs(r.Top - saltoY0) * 0.15;
            x = saltoX0 + (saltoX1 - saltoX0) * k;
            y = saltoY0 + (r.Top - saltoY0) * k - altura * 4 * k * (1 - k);
            pose.MiraX = Math.Sign(saltoX1 - saltoX0);
            if (k >= 1) Aterrizar(destinoSuelo, r.Top);
        }

        void Aterrizar(Suelo donde, double altura)
        {
            enElAire = false;
            pose.EnElAire = false;
            suelo = donde;
            destinoSuelo = donde;
            destinoX = x;
            y = altura;
            aplastadaHasta = ahora + 0.14;
            sigDecision = Math.Max(sigDecision, ahora + 0.6);
            if (mareo)
            {
                Hacer(Gesto.Mareada, 1);
                Hablar(Textos.Di("Uy… todo me da vueltas.", "Whoa… everything is spinning."), 2.6);
            }
            else if (lanzada) Hablar(Textos.Di("¡Yupi! ¡Otra vez!", "Wheee! Again!"), 2.5);
            mareo = lanzada = false;
        }

        // ------------------------------------------------------------ gestos

        void Gesticular(double dt)
        {
            pose.GestoT = ahora - gestoDesde;
            if (pose.Gesto != Gesto.Ninguno)
            {
                bool seCorta = enElAire || agarrada || (pose.Gesto != Gesto.Caricia && (pose.Camina || Animo == Animo.Permiso));
                Gesto g = pose.Gesto;
                if (seCorta || pose.GestoT > Dibujo.Duracion(g)) pose.Gesto = Gesto.Ninguno;
                if (!seCorta && pose.Gesto == Gesto.Ninguno) AlAcabar(g);
            }
            pose.ConAmigos = Pandilla.Hay;
            pose.Animo = Animo;
            pose.Tiempo = ahora;
            pose.Hundida = hundida;
            pose.EnElAire = enElAire || agarrada;
            pose.Estira = ahora < aplastadaHasta ? 0.8 : enElAire && !cae ? 1.08 : 1;

            if (ahora > sigParpadeo)
            {
                finParpadeo = ahora + 0.13;
                sigParpadeo = ahora + 2 + azar.NextDouble() * 4;
            }
            pose.Parpadea = ahora < finParpadeo;

            if (!pose.Camina && !enElAire && Animo == Animo.Normal)
            {
                Point raton = Ventanas.Raton(); // sigue el ratón con la mirada
                double dx = raton.X - x, dy = raton.Y - (y - ALTURA / 2);
                pose.MiraX = Math.Abs(dx) < 40 ? 0 : Math.Sign(dx);
                pose.MiraY = Math.Abs(dy) < 60 ? 0 : Math.Sign(dy);
            }

            if (ahora > sigParticula)
            {
                double espera;
                Particula q = Chispas.Soltar(pose, azar, ANCHO / 2, ALTO - ALTURA, CELDA, out espera);
                sigParticula = ahora + espera;
                if (q != null) particulas.Add(q);
            }
            Chispas.Mover(particulas, dt);
        }

        void Pintar(DrawingContext dc)
        {
            Point pies = new Point(ANCHO / 2, ALTO);
            Dibujo.Particulas(dc, particulas);
            Dibujo.Criatura(dc, pose, pies, CELDA);

            zonaGlobo = Rect.Empty;
            if (ahora > globoHasta || globo == "" || panel == null || panel.IsVisible) return;
            if (Pandilla.Hablando && Animo != Animo.Permiso) return;
            // El globo se corre hacia dentro si la criatura está junto al borde de la pantalla.
            double izq = Math.Max(4, Area.Left + 6 - (x - ANCHO / 2));
            double der = Math.Min(ANCHO - 4, Area.Right - 6 - (x - ANCHO / 2));
            double cabeza = ALTO - ALTURA + hundida * ALTURA - 4;
            Point punta = new Point(ANCHO / 2, cabeza);
            if (y - ALTO + cabeza - Area.Top < SITIO_PARA_GLOBO)
            {
                // Arriba no cabe: habla hacia el lado que tenga más sitio.
                double lado = CELDA * Dibujo.COLUMNAS / 2 + 10;
                if (der - punta.X > punta.X - izq) { izq = punta.X + lado; punta.X = izq + 24; }
                else { der = punta.X - lado; punta.X = der - 24; }
                punta.Y = ALTO - 6;
            }
            zonaGlobo = Dibujo.Globo(dc, globo, punta, new Rect(izq, 0, Math.Max(60, der - izq), ALTO), Colores.Antena(Animo));
        }

        // ------------------------------------------------------------ ratón

        void Agarrar(object s, MouseButtonEventArgs e)
        {
            Point p = e.GetPosition(this);
            if (zonaGlobo.Contains(p))
            {
                if (archivoGlobo != "") VerEnCode(proyectoGlobo, archivoGlobo, lineaGlobo);
                globoHasta = 0;
                return;
            }
            Particula pompa = particulas.FirstOrDefault(q => q.Forma == Dibujo.BURBUJA && new Rect(q.X - 4, q.Y - 4, 23, 23).Contains(p));
            if (pompa != null) { Explotar(pompa); return; }
            Point raton = Ventanas.Raton();
            agarre = new Point(raton.X - x, raton.Y - y);
            agarrada = true;
            movida = false;
            CaptureMouse();
        }

        void Explotar(Particula pompa)
        {
            particulas.Remove(pompa);
            for (int i = 0; i < 6; i++)
                particulas.Add(new Particula { X = pompa.X + 5, Y = pompa.Y + 5, VX = azar.Next(-70, 71), VY = azar.Next(-70, 71), Vida = 0.4, Total = 0.4, Color = Colores.Pompa });
        }

        void Acariciar(double donde)
        {
            if (oculta || enElAire || !caricias.Mover(donde, ahora)) return;
            ultimaNoticia = ahora;
            if (pose.Gesto == Gesto.Caricia) { gestoDesde = ahora; return; }
            Hacer(Gesto.Caricia, 1);
            if (ahora > globoHasta) Hablar("Prrr…", 1.6);
        }

        void Arrastrar(object s, MouseEventArgs e)
        {
            Cursor = Cursors.Hand;
            if (!agarrada) { Acariciar(e.GetPosition(this).X); return; }
            Point raton = Ventanas.Raton();
            double nx = raton.X - agarre.X, ny = raton.Y - agarre.Y;
            if (!movida && Math.Abs(nx - x) + Math.Abs(ny - y) < 5) return;
            movida = true;
            Salir();
            hundida = 0;
            if (sacudidas.Mover(raton.X, ahora)) mareo = true;
            velX = (nx - x) * 12;
            x = nx;
            y = ny;
        }

        void Soltar(object s, MouseButtonEventArgs e)
        {
            if (!agarrada) return;
            agarrada = false;
            ReleaseMouseCapture();
            pose.EnElAire = false;
            ultimaNoticia = ahora;
            if (movida)
            {
                lanzada = Math.Abs(velX) > 350;
                Caer(Math.Max(-900, Math.Min(900, velX)));
            }
            else Alternar();
        }

        ContextMenu CrearMenu(UIElement origen, out Action<string, bool, Action> opcion)
        {
            ContextMenu menu = new ContextMenu { Style = (Style)panel.FindResource("Menu"), PlacementTarget = origen };
            opcion = delegate(string texto, bool marcada, Action accion)
            {
                MenuItem m = new MenuItem { Header = texto, Style = (Style)panel.FindResource("OpcionMenu"), IsChecked = marcada };
                m.Click += delegate { accion(); };
                menu.Items.Add(m);
            };
            return menu;
        }

        void AbrirJuegos(UIElement origen)
        {
            Action<string, bool, Action> opcion;
            ContextMenu menu = CrearMenu(origen, out opcion);
            opcion(Textos.Di("Darle una galleta", "Give it a cookie"), false, delegate { Jugar(Gesto.Come, ""); });
            opcion(Textos.Di("Hacer pompas de jabón", "Blow bubbles"), false, delegate { Jugar(Gesto.Pompas, Textos.Di("¡Explótalas con un clic!", "Pop them with a click!")); });
            opcion(Textos.Di("Que baile", "Dance"), false, delegate { Jugar(Gesto.Baila, ""); Pandilla.Fiesta(); });
            opcion(Textos.Di("Que vengan sus amigos", "Invite its friends"), false, delegate { Jugar(Gesto.Saluda, Textos.Di("¡Vengan, amigos!", "Come over, friends!")); Pandilla.Visitar(); });
            menu.IsOpen = true;
        }

        public void CambiarReparto()
        {
            bool reparte = !Datos.Opcion("repartir", false);
            Datos.Guardar("repartir", reparte);
            if (reparte) { Jugar(Gesto.Saluda, Textos.Di("¡Mis amigos me ayudarán con tus pedidos!", "My friends will help with your requests!")); Pandilla.Visitar(); }
            else Hablar(Textos.Di("Vale, trabajo sola.", "OK, I'll work alone."), 3);
            if (panel.IsVisible) panel.Refrescar();
        }

        public void AbrirMenu(UIElement origen)
        {
            Action<string, bool, Action> opcion;
            ContextMenu menu = CrearMenu(origen, out opcion);
            opcion(Textos.Di("Contarle una idea", "Tell it an idea"), false, Llamar);
            // El segundo menú se abre cuando este termina de cerrarse.
            opcion(Textos.Di("Jugar con ella…", "Play…"), false, delegate { Dispatcher.BeginInvoke(new Action(delegate { AbrirJuegos(origen); })); });
            opcion(Textos.Di("Repartir el trabajo con sus amigos", "Share the work with its friends"), Datos.Opcion("repartir", false), CambiarReparto);
            opcion(Textos.Di("Que se esconda", "Go hide"), false, delegate { panel.Ocultar(); globoHasta = 0; Esconderse(); });
            if (!Datos.ExtensionInstalada())
                opcion(Textos.Di("Conectar con VS Code", "Connect to VS Code"), false, ConectarCode);
            bool abre = Datos.Opcion("abrirVSCode", false), sola = Datos.Opcion("abrirSola", true);
            opcion(Textos.Di("Abrir VS Code cuando Claude escriba", "Open VS Code when Claude writes"), abre,
                delegate { Datos.Guardar("abrirVSCode", !abre); });
            opcion(Textos.Di("Aparecer al abrir Claude", "Appear when Claude opens"), sola,
                delegate { Datos.Guardar("abrirSola", !sola); });
            opcion(Textos.Di("Cerrar la criatura", "Close the creature"), false, Cerrar);
            menu.IsOpen = true;
        }

        // ------------------------------------------------------------ VS Code

        public void VerEnCode(string proyecto, string archivo, int linea)
        {
            // Si el proyecto ya está abierto basta el archivo; así no se crea otra ventana.
            bool abierto = Datos.AbiertoEnCode(archivo);
            bool dentro = archivo.StartsWith(proyecto, StringComparison.OrdinalIgnoreCase);
            if (!Ventanas.AbrirEnCode(abierto || !dentro ? "" : proyecto, archivo, linea))
                Hablar(Textos.Di("No encuentro VS Code en este equipo.", "I can't find VS Code on this computer."), 5);
        }

        void ConectarCode()
        {
            Hablar(Textos.Di("Conectando con VS Code…", "Connecting to VS Code…"), 60);
            string guion = System.IO.Path.GetFullPath(System.IO.Path.Combine(carpeta, "..", "scripts", "vscode.mjs"));
            Process p = new Process();
            p.StartInfo = new ProcessStartInfo("node", "\"" + guion + "\"") { UseShellExecute = false, CreateNoWindow = true };
            p.EnableRaisingEvents = true;
            p.Exited += delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    Hablar(p.ExitCode == 0
                        ? Textos.Di("¡Conectada! Recarga VS Code y verás dónde escribo.", "Connected! Reload VS Code to see where I write.")
                        : Textos.Di("No pude conectar. Revisa que VS Code esté instalado.", "Couldn't connect. Check that VS Code is installed."), 10);
                    p.Dispose();
                }));
            };
            p.Start();
        }

        // ------------------------------------------------------------ escuchar a Claude

        void Recordar(Evento e)
        {
            if (e.Sesion == "") return;
            Ayudante quien = Pandilla.Buscar(e.Agente);
            Pandilla.Atender(e);
            if (e.Quien == "" && e.Agente != "")
            {
                quien = quien ?? Pandilla.Buscar(e.Agente);
                if (quien != null) e.Quien = quien.Nombre;
            }

            Sesion q = Sesiones.FirstOrDefault(k => k.Id == e.Sesion);
            if (e.Tipo == "fin") { if (q != null) Sesiones.Remove(q); return; }
            if (q == null) { q = new Sesion { Id = e.Sesion }; Sesiones.Add(q); }
            if (e.Proyecto != "" && (q.Proyecto == "" || e.Tipo == "sesion")) q.Proyecto = e.Proyecto;
            q.Ultimo = e.Hora;
            Situar(q, e);

            bool acabo = e.Tipo == "vuelve" ? e.Quien != "" : e.Tipo == "termina" && Pandilla.TrabajandoEn(e.Sesion) == 0;
            if (e.Tipo == "hizo" || e.Tipo == "fallo" || e.Tipo == "idea" || acabo)
            {
                Actividad.Insert(0, e);
                if (Actividad.Count > 40) Actividad.RemoveAt(40);
            }
        }

        // Lo que hace un ayudante no cambia el estado de la conversación, salvo si pide permiso.
        static void Situar(Sesion q, Evento e)
        {
            bool enPausa = e.Tipo == "termina" || e.Tipo == "interrumpe" || e.Tipo == "error" || e.Tipo == "sesion";
            EstadoSesion nuevo = enPausa ? EstadoSesion.EnPausa : EstadoSesion.Trabaja;
            bool pedia = q.Estado == EstadoSesion.PidePermiso;
            if (e.Tipo == "permiso")
            {
                if (!pedia) q.EstadoPrevio = q.Estado;
                q.Estado = EstadoSesion.PidePermiso;
                q.PermisoDe = e.Agente;
            }
            else if (e.Agente != "") { if (pedia && q.PermisoDe == e.Agente) q.Estado = q.EstadoPrevio; }
            else if (pedia && q.PermisoDe != "" && e.Tipo != "interrumpe") q.EstadoPrevio = nuevo;
            else q.Estado = nuevo;
        }

        void ResolverPermiso(Evento e)
        {
            if (e.Tipo == "permiso")
            {
                permisos[Clave(e.Sesion, e.Agente)] = ahora;
                return;
            }
            permisos.Remove(Clave(e.Sesion, e.Agente));
            if (e.Tipo == "interrumpe" || e.Tipo == "fin")
                foreach (string k in permisos.Keys.Where(k => k.StartsWith(e.Sesion + "/", StringComparison.Ordinal)).ToList()) permisos.Remove(k);
            if (permisos.Count > 0 || Animo != Animo.Permiso) return;
            globoHasta = 0;
            Sentir(Sesiones.Any(q => q.Estado == EstadoSesion.Trabaja) ? Animo.Piensa : Animo.Normal, double.MaxValue);
        }

        void Reaccionar(Evento e)
        {
            ultimaNoticia = ahora;
            ResolverPermiso(e);
            if (e.Proyecto != "") proyectoGlobo = ProyectoDe(e);
            if (e.Agente != "")
            {
                // De mostrar lo que hace un ayudante se encarga su amigo.
                if (e.Tipo == "hizo" && e.Categoria == "escribe") AbrirProyecto(e);
                if (panel.IsVisible) panel.Refrescar();
                return;
            }
            // Mientras un amigo espera permiso, ese aviso no se tapa con cada paso de los demás.
            if (Animo == Animo.Permiso && (e.Tipo == "usa" || e.Tipo == "hizo" || e.Tipo == "fallo")) return;

            switch (e.Tipo)
            {
                case "llamar": Llamar(); break;
                case "dormir": Cerrar(); return;
                case "sesion":
                    Salir();
                    Hablar(Textos.Di("¡Hola! Vamos con ", "Hi! Let's work on ") + new Sesion { Proyecto = e.Proyecto }.Nombre + ".", 4);
                    break;
                case "integridad":
                    Salir();
                    Sentir(Animo.Triste, 12);
                    Hablar(Textos.Di("Alguien cambió mis archivos. Si no fuiste tú, reinstálame.", "Someone changed my files. If it wasn't you, reinstall me."), 12);
                    break;
                case "piensa":
                    if (Pandilla.TrabajandoEn(e.Sesion) == 0) Pandilla.Ayudaron(e.Sesion); // pedido nuevo, cuenta nueva
                    Sentir(Animo.Piensa, double.MaxValue);
                    Hablar(Textos.Di("Déjame pensar…", "Let me think…"), 3);
                    break;
                case "usa":
                    Sentir(AnimoDe(e.Categoria), double.MaxValue);
                    Contar(e);
                    break;
                case "hizo":
                    if (e.Categoria == "escribe") MostrarCodigo(e);
                    Sentir(AnimoDe(e.Categoria), 2.2);
                    break;
                case "fallo":
                    Sentir(Animo.Triste, 2.5);
                    Hablar(Textos.Di("Eso no salió. Lo reviso.", "That didn't work. Checking."), 3);
                    break;
                case "idea":
                    Sentir(Animo.Piensa, double.MaxValue);
                    Hablar(Textos.Di("¡Idea recibida! Me pongo con ella.", "Got your idea! On it."), 5);
                    break;
                case "termina": Terminar(e); break;
                case "interrumpe":
                    Sentir(Animo.Normal, double.MaxValue);
                    Hablar(Textos.Di("Vale, me detengo.", "OK, stopping."), 3);
                    break;
                case "error":
                    Sentir(Animo.Triste, 6);
                    Hablar(Textos.Di("Me quedé a medias por un error. Míralo en Claude.", "An error stopped me. Check Claude."), 8);
                    break;
            }
            if (panel.IsVisible) panel.Refrescar();
        }

        void Terminar(Evento e)
        {
            if (Pandilla.TrabajandoEn(e.Sesion) > 0)
            {
                // Claude hace una pausa, pero sus ayudantes siguen: todavía no está listo.
                Sentir(Animo.Normal, double.MaxValue);
                Hacer(Gesto.Anima, 1);
                Hablar(Textos.Di("Mis amigos siguen con lo suyo. Los espero.", "My friends are still at it. I'll wait."), 5);
                return;
            }
            bool entreTodos = Pandilla.Ayudaron(e.Sesion);
            Sentir(Animo.Feliz, entreTodos ? 5 : 4);
            Hablar(entreTodos ? Textos.Di("¡Listo! Lo hicimos entre todos.", "Done! We did it together.") : Textos.Di("¡Listo! Ya terminé.", "Done!"), 5);
            if (!entreTodos) return;
            Hacer(Gesto.Baila, 1);
            Pandilla.Fiesta();
        }

        string ProyectoDe(Evento e)
        {
            Sesion q = Sesiones.FirstOrDefault(k => k.Id == e.Sesion);
            return q == null ? e.Proyecto : q.Proyecto;
        }

        public static Animo AnimoDe(string categoria)
        {
            switch (categoria)
            {
                case "escribe": return Animo.Escribe;
                case "lee": return Animo.Lee;
                case "busca": return Animo.Busca;
                case "ejecuta": return Animo.Ejecuta;
                case "web": return Animo.Web;
                case "agente": return Animo.Agente;
                default: return Animo.Otra;
            }
        }

        public static string Frase(Evento e)
        {
            switch (e.Categoria)
            {
                case "escribe": return Textos.Di("Escribiendo en ", "Writing ") + e.NombreArchivo;
                case "lee": return Textos.Di("Leyendo ", "Reading ") + (e.NombreArchivo == "" ? Textos.Di("un archivo", "a file") : e.NombreArchivo);
                case "busca": return Textos.Di("Buscando en el proyecto", "Searching the project");
                case "ejecuta": return e.Detalle == "" ? Textos.Di("Ejecutando un comando", "Running a command") : e.Detalle;
                case "web": return Textos.Di("Consultando la web", "Checking the web");
                case "agente": return e.Detalle == "" ? Textos.Di("Le pido ayuda a un amigo", "Asking a friend for help") : Textos.Di("Para un amigo: ", "For a friend: ") + e.Detalle;
                default: return Textos.Di("Usando una herramienta", "Using a tool");
            }
        }

        void Contar(Evento e)
        {
            Hablar(Frase(e), 4);
            if (e.Categoria != "escribe" && e.Categoria != "lee") return;
            archivoGlobo = e.Archivo;
            lineaGlobo = Math.Max(1, e.Linea);
        }

        void MostrarCodigo(Evento e)
        {
            Contar(e);
            AbrirProyecto(e);
        }

        void AbrirProyecto(Evento e)
        {
            string proyecto = ProyectoDe(e);
            if (!Datos.Opcion("abrirVSCode", false) || proyecto == "" || Datos.AbiertoEnCode(e.Archivo)) return;
            // Una vez por proyecto: si la persona cierra VS Code, no se le vuelve a abrir.
            if (e.Archivo.StartsWith(proyecto, StringComparison.OrdinalIgnoreCase) && proyectosAbiertos.Add(proyecto))
                VerEnCode(proyecto, e.Archivo, e.Linea);
        }
    }
}
