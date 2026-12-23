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
    // El arranque de la aplicación. Criatura.ps1 compila estos archivos y llama a Iniciar.
    public static class Programa
    {
        // Abre la criatura y no vuelve hasta que se cierra. Recibe la carpeta del programa y si debe abrir
        // el panel nada más nacer.
        public static void Iniciar(string carpeta, bool llamar)
        {
            // Un candado con nombre evita que haya dos criaturas a la vez. El nombre sale de la carpeta de
            // datos, así que otra carpeta distinta (la de las pruebas, por ejemplo) puede tener la suya.
            bool primera;
            string nombre = "Criatura-" + Almacen.Casa.ToLowerInvariant().Replace('\\', '/').GetHashCode().ToString("x");
            using (Mutex unica = new Mutex(true, nombre, out primera))
            {
                if (!primera) return;
                // La aplicación solo termina cuando se le pide, aunque se cierre alguna de sus ventanas.
                Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                // Un fallo inesperado se anota en errores.log y la criatura sigue viva.
                app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
                {
                    Almacen.AnotarError(e.Exception);
                    e.Handled = true;
                };
                // Crea la ventana y la une al arranque y al cierre. Al salir se borra el archivo que dice
                // que está despierta.
                Cuerpo cuerpo = new Cuerpo(carpeta);
                app.Startup += delegate { cuerpo.Nacer(llamar); };
                app.Exit += delegate { cuerpo.Datos.Apagar(); };
                app.Run();
            }
        }
    }

    // Los sitios que puede pisar: el suelo de la pantalla, el borde de VS Code y el del panel.
    public enum Suelo { Pantalla, Codigo, Panel }

    // La superficie donde se pinta todo: criatura, globo y partículas.
    public class Lienzo : FrameworkElement
    {
        // Quien usa el lienzo pone aquí su función de dibujo.
        public Action<DrawingContext> Pintar;
        // Apaga el suavizado de bordes para que los píxeles se vean nítidos.
        public Lienzo() { RenderOptions.SetEdgeMode(this, EdgeMode.Aliased); }
        // Windows llama aquí cada vez que hay que repintar, y el dibujo lo hace la función de arriba.
        protected override void OnRender(DrawingContext dc) { if (Pintar != null) Pintar(dc); }
    }

    // La ventana de la criatura: su ánimo, sus movimientos, lo que dice y lo que la persona hace con ella.
    public class Cuerpo : Window
    {
        // Medidas: el tamaño de la ventana, el de cada píxel del dibujo y la altura de la criatura.
        const double ANCHO = 520, ALTO = 210, CELDA = 4;
        const double ALTURA = Dibujo.FILAS * CELDA;
        // Cuánto se hunde tras el borde: asomada, tímida (con el ratón cerca) o fuera de la vista. 0 es de
        // pie y 1 es escondida del todo.
        const double ASOMADA = 0.38, TIMIDA = 0.74, FUERA_DE_VISTA = 1.0;
        // Velocidades al andar y al correr, en unidades por segundo, y la fuerza con la que cae.
        const double ANDAR = 70, CORRER = 430, GRAVEDAD = 2600;
        // Espacio que necesita encima de la cabeza para que quepa el globo.
        const double SITIO_PARA_GLOBO = 64;
        // Segundos sin novedades hasta esconderse y hasta dormir, y los que puede callar una sesión antes de
        // darla por parada.
        const double SEGUNDOS_HASTA_ESCONDERSE = 25, SEGUNDOS_HASTA_DORMIR = 240, SEGUNDOS_TRABAJO_MAXIMO = 600;
        const double SEGUNDOS_PERMISO_MAXIMO = 1800; // media hora esperando un permiso sin noticias
        // Segundos que espera antes de avisar de un permiso, y la parte de velocidad que conserva al rebotar
        // en el borde.
        const double SEGUNDOS_PARA_AVISAR = 1.5, REBOTE = 0.6;

        // Lo que comparte con el panel, los amigos y el tirador: los datos guardados, las sesiones abiertas,
        // la actividad reciente, su ánimo y su pandilla.
        public readonly Almacen Datos = new Almacen();
        public readonly List<Sesion> Sesiones = new List<Sesion>();
        public readonly List<Evento> Actividad = new List<Evento>();
        public Animo Animo = Animo.Normal;
        public readonly Pandilla Pandilla;

        // Piezas internas: la carpeta del programa, el lienzo, el temporizador que lo mueve todo, el reloj,
        // el azar, las partículas y la postura que se dibuja.
        readonly string carpeta;
        readonly Lienzo lienzo = new Lienzo();
        readonly DispatcherTimer ritmo = new DispatcherTimer(DispatcherPriority.Render);
        readonly Stopwatch reloj = Stopwatch.StartNew();
        readonly Random azar = new Random();
        readonly List<Particula> particulas = new List<Particula>();
        readonly Pose pose = new Pose();
        // Proyectos que ya abrió en VS Code, para no abrirlos otra vez.
        readonly HashSet<string> proyectosAbiertos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // El panel de ideas y el tirador, que es la pestaña del borde de la pantalla. Se crean en Nacer.
        Panel panel;
        Tirador tirador;

        // posición: X es el centro de la criatura e Y el suelo que pisa. La velocidad se usa al caer, y
        // hundida (cuánto se mete tras el borde) se acerca poco a poco a hundidaMeta
        double x, y, velX, velY, hundida = 1, hundidaMeta = 1, destinoX;
        // Dónde está parada y a qué sitio quiere ir.
        Suelo suelo = Suelo.Pantalla, destinoSuelo = Suelo.Pantalla;
        // Lo que le pasa ahora: corre, está en el aire, la llevan con el ratón, está escondida, se apartó
        // por una pantalla completa o cae.
        bool corre, enElAire, agarrada, movida, oculta, apartada, cae;
        // El salto en curso: cuándo empezó, cuánto dura y entre qué puntos va.
        double saltoInicio, saltoDuracion, saltoX0, saltoY0, saltoX1;
        // Distancia entre el ratón y la criatura al agarrarla, para que no dé un tirón.
        Point agarre;
        // El sitio que ocupa la ventana de VS Code. Está vacío si no se ve.
        Rect code = Rect.Empty;

        // ritmo interno: la hora actual y cuándo toca cada tarea, en segundos desde que se abrió
        double ahora, anterior, sigDecision, sigEventos, sigVigilancia, sigLatido, sigParpadeo, finParpadeo, sigParticula;
        // Hasta cuándo dura el ánimo, cuándo llegó la última novedad y hasta cuándo se ve aplastada.
        double animoHasta = double.MaxValue, ultimaNoticia, aplastadaHasta;
        readonly Dictionary<string, double> permisos = new Dictionary<string, double>(); // quién espera y desde cuándo
        string avisado = ""; // de quién es el permiso que se está anunciando
        // El globo de texto: qué dice, qué archivo abre si se pulsa, cuándo empieza y termina, y dónde quedó
        // dibujado.
        string globo = "", archivoGlobo = "", proyectoGlobo = "";
        int lineaGlobo;
        double globoDesde, globoHasta;
        Rect zonaGlobo = Rect.Empty;

        // juegos: cuándo empezó el gesto, los detectores de caricias y sacudidas, y si se mareó o la
        // lanzaron
        double gestoDesde;
        readonly Vaiven caricias = new Vaiven(12, 3), sacudidas = new Vaiven(30, 4);
        bool mareo, lanzada;

        // Prepara la ventana y conecta el ratón. Todavía no se ve: de mostrarla se encarga Nacer.
        public Cuerpo(string carpetaApp)
        {
            carpeta = carpetaApp;
            Pandilla = new Pandilla(this);
            // Ventana transparente y sin marco, siempre encima de las demás y fuera de la barra de tareas.
            // Al aparecer no le quita el teclado a lo que la persona esté usando.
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
            // El lienzo dibuja con Pintar. El botón izquierdo la agarra o la llama; el derecho abre su menú.
            Content = lienzo;
            lienzo.Pintar = Pintar;
            MouseLeftButtonDown += Agarrar;
            MouseMove += Arrastrar;
            MouseLeftButtonUp += Soltar;
            MouseRightButtonUp += delegate { AbrirMenu(this); };
        }

        // La parte de la pantalla que deja libre la barra de tareas.
        static Rect Area { get { return SystemParameters.WorkArea; } }
        // Dice si el panel de ideas está abierto. Lo consultan las pruebas.
        public bool PanelAbierto { get { return panel.IsVisible; } }
        // Dice si su ánimo es de trabajo: pensar o usar una herramienta.
        bool Trabaja { get { return Animo == Animo.Piensa || (Animo >= Animo.Escribe && Animo <= Animo.Otra); } }
        // Dónde está y adónde va, para que los amigos la miren y se coloquen a su lado.
        public double CentroX { get { return x; } }
        public double Destino { get { return destinoX; } }
        // El suelo donde está o al que va, para que sus amigos se pongan al lado.
        public Rect Piso { get { Rect r; if (!Superficie(destinoSuelo, out r)) Superficie(Suelo.Pantalla, out r); return r; } }

        // ------------------------------------------------------------ nacer y morir

        // Su primera aparición: se coloca, crea el panel y la pestaña, recuerda lo reciente y pone en marcha
        // el temporizador. Con "llamar" abre además el panel.
        public void Nacer(bool llamar)
        {
            // Empieza abajo a la derecha. SinFoco evita que un clic en ella le quite el teclado a otra
            // ventana.
            x = destinoX = Area.Right - 260;
            y = Area.Bottom;
            Left = x - ANCHO / 2;
            Top = y - ALTO;
            Show();
            Ventanas.MedirEscala(this);
            Ventanas.SinFoco(this);

            // Carga el panel sin abrirlo, muestra la pestaña y registra el atajo Ctrl + Alt + C.
            panel = Panel.Cargar(this, carpeta);
            tirador = new Tirador(this);
            tirador.Show();
            Ventanas.SinFoco(tirador);
            if (Ventanas.RegistrarAtajo(this))
                HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(AlAtajo);

            // Recuerda las últimas 12 horas sin reaccionar a ellas, para saber qué conversaciones había.
            // Latir deja escrito que está despierta.
            foreach (Evento e in Datos.LeerHistoria())
                if ((DateTime.Now - e.Hora).TotalHours < 12) Recordar(e);
            Datos.Latir();

            // Sube desde detrás del borde, saluda y, si la llamaron, abre el panel.
            hundidaMeta = 0;
            Hablar(Textos.Di("¡Hola! Aquí estoy.", "Hi! Here I am."), 4);
            sigDecision = 5;
            if (llamar) Llamar();
            // A partir de aquí, Vivir se repite hasta 30 veces por segundo.
            ritmo.Interval = TimeSpan.FromMilliseconds(33);
            ritmo.Tick += Vivir;
            ritmo.Start();
        }

        // Recibe los mensajes que Windows manda a la ventana. Si es el del atajo de teclado, abre o cierra
        // el panel.
        IntPtr AlAtajo(IntPtr v, int mensaje, IntPtr w, IntPtr l, ref bool hecho)
        {
            if (mensaje == Ventanas.MENSAJE_ATAJO) { Alternar(); hecho = true; }
            return IntPtr.Zero;
        }

        // Cierra la aplicación entera, con todas sus ventanas.
        public void Cerrar() { Application.Current.Shutdown(); }

        // ------------------------------------------------------------ cada instante

        // El corazón de la criatura: el temporizador lo llama sin parar. Lee las novedades, decide, se mueve
        // y se dibuja.
        void Vivir(object s, EventArgs e)
        {
            // dt son los segundos desde la vez anterior. Se limita a una décima para que no dé un salto
            // enorme si el equipo se atascó.
            anterior = ahora;
            ahora = reloj.Elapsed.TotalSeconds;
            double dt = Math.Min(0.1, ahora - anterior);

            // Lo que no hace falta en cada instante va a su propio ritmo: leer eventos cada 0,15 segundos,
            // vigilar las ventanas cada 0,4 y dar señal de vida cada 10.
            if (ahora > sigEventos)
            {
                sigEventos = ahora + 0.15;
                foreach (Evento ev in Datos.LeerNuevos()) { Recordar(ev); Reaccionar(ev); }
            }
            if (ahora > sigVigilancia) { sigVigilancia = ahora + 0.4; Vigilar(); }
            if (ahora > sigLatido) { sigLatido = ahora + 10; Datos.Latir(); }
            // Apartada por una pantalla completa no se mueve ni se dibuja, pero sigue enterándose de los
            // eventos.
            if (apartada) return;

            // Un instante de vida, en orden: ánimo, decisión, movimiento, gesto y amigos. Después coloca la
            // ventana y pide que se repinte.
            ActualizarAnimo();
            Decidir();
            Moverse(dt);
            Gesticular(dt);
            Pandilla.Vivir(ahora, dt);
            Ventanas.Mover(this, x - ANCHO / 2, y - ALTO);
            lienzo.InvalidateVisual();
            // Si no hay nada que animar, va a la mitad de velocidad para gastar menos.
            bool tranquila = !enElAire && !agarrada && particulas.Count == 0 && !Trabaja && !Pandilla.Hay && pose.Gesto == Gesto.Ninguno && Math.Abs(hundida - hundidaMeta) < 0.01 && !pose.Camina;
            ritmo.Interval = TimeSpan.FromMilliseconds(tranquila ? 66 : 33);
        }

        // Mira cómo está el escritorio: si algo ocupa la pantalla completa y dónde está VS Code.
        void Vigilar()
        {
            // Desaparece junto con la pestaña y los amigos mientras haya un juego o un vídeo a pantalla
            // completa, y vuelve cuando termina.
            bool aparte = Ventanas.PantallaCompleta();
            if (aparte != apartada)
            {
                apartada = aparte;
                Visibility = aparte ? Visibility.Hidden : Visibility.Visible;
                tirador.Visibility = Visibility;
                Pandilla.Mostrar(Visibility);
            }
            if (apartada) return;

            // Busca la ventana de VS Code, mejor si es la del proyecto actual, y se mantiene por encima de
            // las demás ventanas. La pestaña recibe el ánimo y cuántas ideas hay pendientes.
            code = Ventanas.BuscarCode(proyectoGlobo == "" ? "" : new Sesion { Proyecto = proyectoGlobo }.Nombre);
            Ventanas.Encima(this);
            Ventanas.Encima(tirador);
            Pandilla.Encima();
            tirador.Actualizar(Animo, Datos.CuantasPendientes());
        }

        // Los cambios de ánimo que dependen del tiempo: avisar de un permiso, dar por paradas las sesiones
        // mudas y terminar los ánimos que caducan.
        void ActualizarAnimo()
        {
            // Si Claude se cierra de golpe mientras espera un permiso, nadie dice que ya no hace falta. Pasada
            // media hora lo olvida.
            foreach (string k in permisos.Keys.Where(k => ahora - permisos[k] > SEGUNDOS_PERMISO_MAXIMO).ToList()) permisos.Remove(k);
            DejarDeAvisar();
            // Muchas peticiones se aprueban solas: solo avisa si sigue esperando.
            string quien = permisos.Keys.FirstOrDefault(k => ahora - permisos[k] > SEGUNDOS_PARA_AVISAR);
            if (quien != null && Animo != Animo.Permiso)
            {
                avisado = quien;
                Salir();
                Sentir(Animo.Permiso, double.MaxValue);
                // Si el permiso lo pide un ayudante, el globo dice su nombre.
                Ayudante a = Pandilla.Buscar(quien.Substring(quien.IndexOf('/') + 1));
                Hablar(a == null ? Textos.Di("¡Necesito tu permiso para seguir!", "I need your permission to continue!")
                    : a.Nombre + Textos.Di(" necesita tu permiso para seguir.", " needs your permission to continue."), 3600);
            }
            // Si una sesión se cerró de golpe, no se queda trabajando para siempre. A la que espera un permiso
            // se le da más tiempo, porque es la persona quien tiene que contestar.
            foreach (Sesion q in Sesiones)
            {
                double limite = q.Estado == EstadoSesion.PidePermiso ? SEGUNDOS_PERMISO_MAXIMO : SEGUNDOS_TRABAJO_MAXIMO;
                if ((DateTime.Now - q.Ultimo).TotalSeconds > limite) q.Estado = EstadoSesion.EnPausa;
            }
            // Cuando ya no trabaja ninguna sesión, el ánimo de trabajo caduca en este momento.
            if (Trabaja && animoHasta == double.MaxValue && Sesiones.All(q => q.Estado == EstadoSesion.EnPausa)) animoHasta = ahora;
            // Al caducar un ánimo vuelve a pensar, si alguna sesión trabaja, o a la calma.
            if (ahora > animoHasta)
                Sentir(Sesiones.Any(q => q.Estado == EstadoSesion.Trabaja) ? Animo.Piensa : Animo.Normal, double.MaxValue);
        }

        // Cambia el ánimo durante unos segundos, o sin límite con double.MaxValue. Si es distinto del que
        // tenía, adelanta su próxima decisión.
        void Sentir(Animo a, double segundos)
        {
            if (Animo != a) sigDecision = Math.Min(sigDecision, ahora + 0.3);
            Animo = a;
            animoHasta = segundos == double.MaxValue ? segundos : ahora + segundos;
        }

        // ------------------------------------------------------------ gestos por gusto

        // Empieza un gesto y aplaza la próxima decisión hasta que acabe. El lado (1 derecha, -1 izquierda)
        // dice hacia dónde choca o entrega algo.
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

        // Un juego pedido desde el menú: sale si estaba escondida, hace el gesto y dice la frase, si la hay.
        void Jugar(Gesto g, string frase)
        {
            ultimaNoticia = ahora;
            Salir();
            Hacer(g, 1);
            if (frase != "") Hablar(frase, 3);
        }

        // Lo que sigue a un gesto que llegó hasta el final. Solo la galleta tiene continuación: se pone
        // contenta y da las gracias.
        void AlAcabar(Gesto g)
        {
            if (g != Gesto.Come) return;
            Hacer(Gesto.Caricia, 1);
            Hablar(Textos.Di("¡Qué rica! Gracias.", "Yum! Thank you."), 3);
        }

        // ------------------------------------------------------------ con sus amigos

        // Dice si un amigo está cerca y a su misma altura, con ella quieta y a la vista. Así no choca ni
        // entrega nada al aire.
        bool AlLado(Amigo a, double distancia)
        {
            return !enElAire && !agarrada && !oculta && !pose.Camina && Math.Abs(a.X - x) < distancia && Math.Abs(a.Y - y) < 4;
        }

        // Le entrega su parte del trabajo al amigo que acaba de llegar.
        public void Encargar(Amigo a) { if (AlLado(a, 220) && Animo != Animo.Permiso) Hacer(Gesto.Encarga, a.X > x ? 1 : -1); }

        // Choca la mano con el amigo que terminó su tarea. Devuelve false, sin hacer nada, si no están
        // juntos o hay un permiso pendiente.
        public bool Chocar(Amigo a)
        {
            if (!AlLado(a, 90) || Animo == Animo.Permiso) return false;
            Hacer(Gesto.Choca, a.X > x ? 1 : -1);
            return true;
        }

        // Los globos salen de uno en uno: deja hablar a un amigo si ella ya tuvo su momento.
        public bool CedePalabra()
        {
            // El aviso de un permiso no se interrumpe, y cualquier otro globo suyo dura al menos 1,4
            // segundos. Después lo cierra para que hable el amigo.
            if (Animo == Animo.Permiso) return false;
            if (ahora < globoHasta && ahora - globoDesde < 1.4) return false;
            globoHasta = Math.Min(globoHasta, ahora);
            return true;
        }

        // Identifica a quien pide permiso: la sesión y el ayudante, que va vacío si es la conversación
        // principal.
        static string Clave(string sesion, string agente) { return sesion + "/" + agente; }

        // Dice si un ayudante lleva esperando permiso lo suficiente como para avisar. Lo preguntan su amigo
        // y el panel.
        public bool EsperaPermiso(Ayudante a)
        {
            double desde;
            return permisos.TryGetValue(Clave(a.Sesion, a.Id), out desde) && ahora - desde > SEGUNDOS_PARA_AVISAR;
        }

        // ------------------------------------------------------------ decidir

        // Calcula el borde que se puede pisar en cada sitio. Devuelve false si ahora no está disponible, por
        // ejemplo con el panel cerrado.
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

        // Elige el próximo destino; de llegar se encarga Moverse. Si ese sitio no está disponible usa el
        // suelo, y si el punto se sale lo acerca al borde.
        void Ir(Suelo cual, double donde, bool corriendo)
        {
            Rect r;
            if (!Superficie(cual, out r)) { cual = Suelo.Pantalla; Superficie(cual, out r); }
            destinoSuelo = cual;
            destinoX = Math.Max(r.Left, Math.Min(r.Right, donde));
            corre = corriendo;
        }

        // Decide qué hacer cuando vence la espera anterior. Va por orden de importancia: el panel, el
        // trabajo, las emociones, los amigos y el tiempo libre.
        void Decidir()
        {
            // En el aire o en la mano no decide nada. A mitad de un gesto tampoco, salvo con el panel
            // abierto o un permiso pendiente.
            if (enElAire || agarrada || ahora < sigDecision) return;
            if (pose.Gesto != Gesto.Ninguno && !panel.IsVisible && Animo != Animo.Permiso) return;
            Rect r;

            // Con el panel abierto se sube encima y espera ahí.
            if (panel.IsVisible)
            {
                if (suelo != Suelo.Panel) Ir(Suelo.Panel, panel.Left + panel.ActualWidth * 0.3, true);
                sigDecision = ahora + 1;
                return;
            }
            // Si Claude trabaja o espera un permiso, se pone sobre VS Code, o en el suelo si no puede, y da
            // paseos cortos.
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
            // Contenta o triste, se queda donde está hasta que se le pase.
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

            // Sin novedades: si está escondida sigue con su vida ahí, y si lleva un rato sin nada que hacer
            // se esconde.
            double quieta = ahora - ultimaNoticia;
            if (oculta) { VidaEscondida(quieta); return; }
            if (quieta > SEGUNDOS_HASTA_ESCONDERSE && ahora > globoHasta) { Esconderse(); return; }

            // A la vista y con tiempo libre elige al azar: seis de cada diez veces pasea, una cambia la
            // mirada y tres hace un gesto.
            Superficie(suelo, out r);
            int suerte = azar.Next(10);
            sigDecision = ahora + azar.Next(3, 8);
            if (suerte < 6) Ir(suelo, x + azar.Next(-260, 261), false);
            else if (suerte < 7) pose.MiraX = azar.Next(-1, 2);
            else Hacer(OCIO[azar.Next(OCIO.Length)], 1);
        }

        // Los gestos de su tiempo libre: los que hace a la vista y los que hace asomada.
        static readonly Gesto[] OCIO = { Gesto.Mariposa, Gesto.Baila, Gesto.Bosteza, Gesto.Pompas, Gesto.Saluda };
        static readonly Gesto[] OCIO_ASOMADA = { Gesto.Mariposa, Gesto.Bosteza, Gesto.Saluda };

        // Su vida escondida: se hunde del todo, se asoma por otro sitio y al final se duerme. Recibe los
        // segundos que lleva sin novedades.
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
                // Lleva mucho rato sin novedades: se duerme asomada.
                if (Animo == Animo.Normal) Sentir(Animo.Duerme, double.MaxValue);
                hundidaMeta = ASOMADA;
                sigDecision = ahora + 30;
            }
            else
            {
                // Se hunde del todo un momento. En la próxima decisión saldrá por otro lado.
                hundidaMeta = FUERA_DE_VISTA;
                sigDecision = ahora + 1.2 + azar.NextDouble() * 2;
            }
        }

        // Se mete tras el borde que pisa y se queda asomada.
        public void Esconderse()
        {
            oculta = true;
            destinoX = x;
            destinoSuelo = suelo;
            hundidaMeta = ASOMADA;
            sigDecision = ahora + azar.Next(8, 18);
        }

        // Se pone de pie, a la vista. Si estaba dormida, despierta con un bostezo.
        void Salir()
        {
            oculta = false;
            hundidaMeta = 0;
            if (Animo != Animo.Duerme) return;
            Sentir(Animo.Normal, double.MaxValue);
            Hacer(Gesto.Bosteza, 1); // recién levantada
        }

        // ------------------------------------------------------------ llamar

        // Abre el panel si está cerrado y lo cierra si está abierto. Lo usan el atajo de teclado, el clic y
        // la pestaña.
        public void Alternar() { if (panel.IsVisible) panel.Ocultar(); else Llamar(); }

        // Acude a la persona: se levanta, quita el globo y abre el panel a la altura de la pestaña. Al poner
        // la espera a cero, sube al panel enseguida.
        public void Llamar()
        {
            ultimaNoticia = ahora;
            Salir();
            globoHasta = 0;
            panel.Abrir(tirador.Top + tirador.Height / 2);
            sigDecision = 0;
        }

        // El panel avisa aquí cuando se cierra. Ella espera dos segundos antes de decidir qué hacer.
        public void AlCerrarPanel()
        {
            ultimaNoticia = ahora;
            sigDecision = ahora + 2;
        }

        // Muestra un texto en el globo durante unos segundos. Pulsarlo solo lo cierra, salvo que Contar le
        // ponga después un archivo.
        public void Hablar(string texto, double segundos)
        {
            globo = texto;
            archivoGlobo = "";
            globoDesde = ahora;
            globoHasta = ahora + segundos;
        }

        // ------------------------------------------------------------ moverse

        // Mueve a la criatura durante dt segundos. Según el caso la llevan en la mano, vuela, cae, se
        // esconde o camina.
        void Moverse(double dt)
        {
            pose.Camina = false;
            if (agarrada) { pose.EnElAire = true; return; }

            Rect r;
            if (enElAire) { Volar(dt); return; }
            if (!Superficie(suelo, out r)) { Caer(0); return; } // cerraron o minimizaron la ventana
            // Si la ventana que pisa se movió de golpe, cae. Si se movió poco, la acompaña sin salirse por
            // los lados.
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
            // Sube o baja con suavidad hasta la altura que toca. Escondida no camina.
            hundida += (meta - hundida) * Math.Min(1, dt * 9);
            if (oculta) return;

            // Para cambiar de sitio salta. Si el destino queda lejos y puede acercarse andando, primero
            // camina.
            double falta = destinoX - x;
            if (destinoSuelo != suelo)
            {
                Rect otra;
                if (!Superficie(destinoSuelo, out otra)) { destinoSuelo = suelo; return; }
                bool lejos = Math.Abs(falta) > 300 && destinoX > r.Left && destinoX < r.Right;
                if (!lejos) { Saltar(); return; }
            }
            // Camina hacia el destino sin pasarse, mirando hacia donde va.
            if (Math.Abs(falta) < 3) return;
            double paso = Math.Min(Math.Abs(falta), (corre ? CORRER : ANDAR) * dt);
            x += Math.Sign(falta) * paso;
            pose.Camina = true;
            pose.MiraX = Math.Sign(falta);
        }

        // Prepara el salto hasta el destino. Cuanto más lejos está, más dura: entre 0,45 y 1 segundo.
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

        // Empieza una caída, con empuje hacia un lado si la lanzaron. Se la ve entera mientras cae; si estaba
        // escondida, al llegar al suelo se vuelve a esconder.
        void Caer(double impulsoX)
        {
            enElAire = true;
            cae = true;
            velX = impulsoX;
            velY = 0;
            hundida = 0;
            hundidaMeta = oculta ? ASOMADA : 0;
        }

        // Un instante en el aire: una caída con gravedad o el arco de un salto.
        void Volar(double dt)
        {
            pose.EnElAire = true;
            Rect r;
            if (cae)
            {
                // La gravedad la acelera hacia abajo mientras el empuje la lleva hacia un lado.
                double antes = y;
                velY += GRAVEDAD * dt;
                y += velY * dt;
                x += velX * dt;
                // En el borde de la pantalla rebota y pierde parte de la velocidad.
                if (x < Area.Left + 40 || x > Area.Right - 40)
                {
                    x = Math.Max(Area.Left + 40, Math.Min(Area.Right - 40, x));
                    if (Math.Abs(velX) > 200) mareo = true; // rebotó contra el borde
                    velX = -velX * REBOTE;
                }
                // Aterriza en el primer borde que haya cruzado en este instante. El suelo de la pantalla la
                // detiene siempre.
                foreach (Suelo candidato in new Suelo[] { Suelo.Panel, Suelo.Codigo, Suelo.Pantalla })
                {
                    if (!Superficie(candidato, out r) || x < r.Left - 40 || x > r.Right + 40) continue;
                    bool cruza = antes <= r.Top + 1 && y >= r.Top;
                    if (cruza || (candidato == Suelo.Pantalla && y >= r.Top)) { Aterrizar(candidato, r.Top); return; }
                }
                return;
            }

            // Si el sitio al que saltaba desaparece, cae.
            if (!Superficie(destinoSuelo, out r)) { Caer(0); return; }
            // k va de 0 a 1 durante el salto. Avanza en línea recta y la altura le añade el arco.
            double k = Math.Min(1, (ahora - saltoInicio) / saltoDuracion);
            double altura = 70 + Math.Abs(r.Top - saltoY0) * 0.15;
            x = saltoX0 + (saltoX1 - saltoX0) * k;
            y = saltoY0 + (r.Top - saltoY0) * k - altura * 4 * k * (1 - k);
            pose.MiraX = Math.Sign(saltoX1 - saltoX0);
            if (k >= 1) Aterrizar(destinoSuelo, r.Top);
        }

        // Termina el salto o la caída: se queda en ese sitio y se aplasta un instante.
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
            // Si la sacudieron o rebotó fuerte sale mareada. Si solo la lanzaron, pide que lo repitan.
            if (mareo)
            {
                Hacer(Gesto.Mareada, 1);
                Hablar(Textos.Di("Uy… todo me da vueltas.", "Whoa… everything is spinning."), 2.6);
            }
            else if (lanzada) Hablar(Textos.Di("¡Yupi! ¡Otra vez!", "Wheee! Again!"), 2.5);
            mareo = lanzada = false;
        }

        // ------------------------------------------------------------ gestos

        // Prepara la postura que se va a dibujar: el gesto, el parpadeo, la mirada y las partículas.
        void Gesticular(double dt)
        {
            // El gesto termina al cumplir su tiempo, o antes si está en el aire, camina o hace falta un
            // permiso. Las caricias siguen aunque camine o haya un permiso. AlAcabar es para los que llegan
            // al final.
            pose.GestoT = ahora - gestoDesde;
            if (pose.Gesto != Gesto.Ninguno)
            {
                bool seCorta = enElAire || agarrada || (pose.Gesto != Gesto.Caricia && (pose.Camina || Animo == Animo.Permiso));
                Gesto g = pose.Gesto;
                if (seCorta || pose.GestoT > Dibujo.Duracion(g)) pose.Gesto = Gesto.Ninguno;
                if (!seCorta && pose.Gesto == Gesto.Ninguno) AlAcabar(g);
            }
            // Pasa su estado a la postura. Estira la aplasta al aterrizar y la alarga un poco al saltar.
            pose.ConAmigos = Pandilla.Hay;
            pose.Animo = Animo;
            pose.Tiempo = ahora;
            pose.Hundida = hundida;
            pose.EnElAire = enElAire || agarrada;
            pose.Estira = ahora < aplastadaHasta ? 0.8 : enElAire && !cae ? 1.08 : 1;

            // Parpadea un momento cada 2 a 6 segundos.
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

            // Suelta la siguiente partícula cuando toca (corazones, notas, símbolos) y mueve las que ya hay.
            if (ahora > sigParticula)
            {
                double espera;
                Particula q = Chispas.Soltar(pose, azar, ANCHO / 2, ALTO - ALTURA, CELDA, out espera);
                sigParticula = ahora + espera;
                if (q != null) particulas.Add(q);
            }
            Chispas.Mover(particulas, dt);
        }

        // Dibuja la ventana: las partículas, la criatura y, si está hablando, su globo.
        void Pintar(DrawingContext dc)
        {
            Point pies = new Point(ANCHO / 2, ALTO);
            Dibujo.Particulas(dc, particulas);
            Dibujo.Criatura(dc, pose, pies, CELDA);

            // No hay globo si ya terminó o si el panel está abierto. Tampoco mientras habla un amigo, salvo
            // para avisar de un permiso.
            zonaGlobo = Rect.Empty;
            if (ahora > globoHasta || globo == "" || panel == null || panel.IsVisible) return;
            if (Pandilla.Hablando && Animo != Animo.Permiso) return;
            // El globo se corre hacia dentro si la criatura está junto al borde de la pantalla.
            double izq = Math.Max(4, Area.Left + 6 - (x - ANCHO / 2));
            double der = Math.Min(ANCHO - 4, Area.Right - 6 - (x - ANCHO / 2));
            // La punta del globo queda justo encima de la cabeza, que baja cuando está hundida.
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
            // Dibuja el globo y guarda el sitio que ocupa, para saber después si lo pulsan.
            zonaGlobo = Dibujo.Globo(dc, globo, punta, new Rect(izq, 0, Math.Max(60, der - izq), ALTO), Colores.Antena(Animo));
        }

        // ------------------------------------------------------------ ratón

        // Al pulsar el botón izquierdo. Sobre el globo, lo cierra y abre su archivo si lo tiene; sobre una
        // pompa, la explota; en otro caso agarra a la criatura.
        void Agarrar(object s, MouseButtonEventArgs e)
        {
            Point p = e.GetPosition(this);
            if (zonaGlobo.Contains(p))
            {
                if (archivoGlobo != "") VerEnCode(proyectoGlobo, archivoGlobo, lineaGlobo);
                globoHasta = 0;
                return;
            }
            // Busca una pompa bajo el ratón, con algo de margen para que sea fácil acertar.
            Particula pompa = particulas.FirstOrDefault(q => q.Forma == Dibujo.BURBUJA && new Rect(q.X - 4, q.Y - 4, 23, 23).Contains(p));
            if (pompa != null) { Explotar(pompa); return; }
            // Empieza a agarrarla. CaptureMouse mantiene el control del ratón aunque salga de la ventana.
            Point raton = Ventanas.Raton();
            agarre = new Point(raton.X - x, raton.Y - y);
            agarrada = true;
            movida = false;
            CaptureMouse();
        }

        // Explota una pompa: la quita y suelta seis gotitas en direcciones al azar.
        void Explotar(Particula pompa)
        {
            particulas.Remove(pompa);
            for (int i = 0; i < 6; i++)
                particulas.Add(new Particula { X = pompa.X + 5, Y = pompa.Y + 5, VX = azar.Next(-70, 71), VY = azar.Next(-70, 71), Vida = 0.4, Total = 0.4, Color = Colores.Pompa });
        }

        // Detecta una caricia, que es pasar el ratón de un lado a otro sobre ella. Si ya la acariciaban
        // alarga el gesto; si no, lo empieza y ronronea.
        void Acariciar(double donde)
        {
            if (oculta || enElAire || !caricias.Mover(donde, ahora)) return;
            ultimaNoticia = ahora;
            if (pose.Gesto == Gesto.Caricia) { gestoDesde = ahora; return; }
            Hacer(Gesto.Caricia, 1);
            if (ahora > globoHasta) Hablar("Prrr…", 1.6);
        }

        // Al mover el ratón: si la tienen agarrada va con él; si no, puede ser una caricia.
        void Arrastrar(object s, MouseEventArgs e)
        {
            Cursor = Cursors.Hand;
            if (!agarrada) { Acariciar(e.GetPosition(this).X); return; }
            Point raton = Ventanas.Raton();
            double nx = raton.X - agarre.X, ny = raton.Y - agarre.Y;
            // Con menos de 5 unidades de movimiento todavía cuenta como un clic.
            if (!movida && Math.Abs(nx - x) + Math.Abs(ny - y) < 5) return;
            movida = true;
            Salir();
            hundida = 0;
            // Un vaivén fuerte la marea. La velocidad se guarda para lanzarla al soltar el botón.
            if (sacudidas.Mover(raton.X, ahora)) mareo = true;
            velX = (nx - x) * 12;
            x = nx;
            y = ny;
        }

        // Al soltar el botón: si la movieron, cae con el impulso que llevaba; si fue un clic, abre o cierra
        // el panel.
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

        // Crea un menú vacío con el estilo del panel. En "opcion" devuelve la función que añade cada línea:
        // su texto, si lleva marca y qué hace al pulsarla.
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

        // El menú de juegos: la galleta, las pompas, el baile y la visita de los amigos.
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

        // Activa o apaga el reparto del trabajo entre ayudantes. Guarda la opción, que hook.mjs lee para
        // decírselo a Claude, y pone al día el panel si está abierto.
        public void CambiarReparto()
        {
            bool reparte = !Datos.Opcion("repartir", false);
            Datos.Guardar("repartir", reparte);
            if (reparte) { Jugar(Gesto.Saluda, Textos.Di("¡Mis amigos me ayudarán con tus pedidos!", "My friends will help with your requests!")); Pandilla.Visitar(); }
            else Hablar(Textos.Di("Vale, trabajo sola.", "OK, I'll work alone."), 3);
            if (panel.IsVisible) panel.Refrescar();
        }

        // El menú del botón derecho. También lo abren los amigos y la pestaña. Las opciones que se activan y
        // se apagan llevan una marca cuando están activas.
        public void AbrirMenu(UIElement origen)
        {
            Action<string, bool, Action> opcion;
            ContextMenu menu = CrearMenu(origen, out opcion);
            opcion(Textos.Di("Contarle una idea", "Tell it an idea"), false, Llamar);
            // El segundo menú se abre cuando este termina de cerrarse.
            opcion(Textos.Di("Jugar con ella…", "Play…"), false, delegate { Dispatcher.BeginInvoke(new Action(delegate { AbrirJuegos(origen); })); });
            opcion(Textos.Di("Repartir el trabajo con sus amigos", "Share the work with its friends"), Datos.Opcion("repartir", false), CambiarReparto);
            opcion(Textos.Di("Que se esconda", "Go hide"), false, delegate { panel.Ocultar(); globoHasta = 0; Esconderse(); });
            // Conectar con VS Code solo se ofrece si la extensión no está instalada.
            if (!Datos.ExtensionInstalada())
                opcion(Textos.Di("Conectar con VS Code", "Connect to VS Code"), false, ConectarCode);
            // Ajustes que se guardan. Cada clic cambia el valor al contrario.
            bool abre = Datos.Opcion("abrirVSCode", false), sola = Datos.Opcion("abrirSola", true);
            opcion(Textos.Di("Abrir VS Code cuando Claude escriba", "Open VS Code when Claude writes"), abre,
                delegate { Datos.Guardar("abrirVSCode", !abre); });
            opcion(Textos.Di("Aparecer al abrir Claude", "Appear when Claude opens"), sola,
                delegate { Datos.Guardar("abrirSola", !sola); });
            opcion(Textos.Di("Cerrar la criatura", "Close the creature"), false, Cerrar);
            menu.IsOpen = true;
        }

        // ------------------------------------------------------------ VS Code

        // Abre un archivo en VS Code por la línea indicada. Si no encuentra VS Code, lo dice.
        public void VerEnCode(string proyecto, string archivo, int linea)
        {
            // Si el proyecto ya está abierto basta el archivo; así no se crea otra ventana.
            bool abierto = Datos.AbiertoEnCode(archivo);
            bool dentro = Almacen.Dentro(archivo, proyecto);
            if (!Ventanas.AbrirEnCode(abierto || !dentro ? "" : proyecto, archivo, linea))
                Hablar(Textos.Di("No encuentro VS Code en este equipo.", "I can't find VS Code on this computer."), 5);
        }

        // Instala la extensión de VS Code con el guion vscode.mjs y cuenta si salió bien.
        void ConectarCode()
        {
            Hablar(Textos.Di("Conectando con VS Code…", "Connecting to VS Code…"), 60);
            // Lanza el guion con Node sin que aparezca una consola.
            string guion = System.IO.Path.GetFullPath(System.IO.Path.Combine(carpeta, "..", "scripts", "vscode.mjs"));
            Process p = new Process();
            p.StartInfo = new ProcessStartInfo("node", "\"" + guion + "\"") { UseShellExecute = false, CreateNoWindow = true };
            p.EnableRaisingEvents = true;
            // El aviso de que terminó llega por otro hilo. Dispatcher lo pasa al de la ventana, el único que
            // puede cambiar lo que se ve.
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
            // Si Windows no encuentra Node, lo dice en vez de quedarse «conectando».
            try { p.Start(); }
            catch (System.ComponentModel.Win32Exception)
            {
                p.Dispose();
                Hablar(Textos.Di("No encuentro Node.js, y lo necesito para conectar con VS Code.", "I can't find Node.js, and I need it to connect to VS Code."), 10);
            }
        }

        // ------------------------------------------------------------ escuchar a Claude

        // Apunta un evento en las sesiones, los amigos y la actividad. No cambia el ánimo, y por eso sirve
        // también para cargar lo que pasó antes de abrirse.
        void Recordar(Evento e)
        {
            if (e.Sesion == "") return;
            // Pone al evento el nombre del ayudante que lo hizo, para mostrarlo en el panel. Lo busca antes
            // y después de Atender, que puede despedirlo o crearlo.
            Ayudante quien = Pandilla.Buscar(e.Agente);
            Pandilla.Atender(e);
            if (e.Quien == "" && e.Agente != "")
            {
                quien = quien ?? Pandilla.Buscar(e.Agente);
                if (quien != null) e.Quien = quien.Nombre;
            }

            // Busca la sesión del evento. La quita si se cerró y la crea si es nueva.
            Sesion q = Sesiones.FirstOrDefault(k => k.Id == e.Sesion);
            if (e.Tipo == "fin") { if (q != null) Sesiones.Remove(q); return; }
            if (q == null) { q = new Sesion { Id = e.Sesion }; Sesiones.Add(q); }
            // La carpeta del proyecto se fija al empezar y no cambia aunque Claude entre en otra.
            if (e.Proyecto != "" && (q.Proyecto == "" || e.Tipo == "sesion")) q.Proyecto = e.Proyecto;
            q.Ultimo = e.Hora;
            Situar(q, e);

            // La actividad guarda los 40 últimos pasos. El fin de una respuesta solo se apunta si ya no
            // quedan ayudantes trabajando.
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
            // El aviso de que cambiaron los archivos del plugin no significa que Claude esté trabajando.
            if (e.Tipo == "integridad") return;
            bool enPausa = e.Tipo == "termina" || e.Tipo == "interrumpe" || e.Tipo == "error" || e.Tipo == "sesion";
            EstadoSesion nuevo = enPausa ? EstadoSesion.EnPausa : EstadoSesion.Trabaja;
            bool pedia = q.Estado == EstadoSesion.PidePermiso;
            // Al pedir permiso guarda el estado que tenía, y vuelve a él cuando sigue el ayudante que lo
            // pidió. Mientras tanto, lo que haga la conversación se guarda para después.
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

        // Lleva la cuenta de los permisos pendientes. Cualquier otro evento de quien lo pidió significa que
        // ya está resuelto.
        void ResolverPermiso(Evento e)
        {
            if (e.Tipo == "permiso")
            {
                permisos[Clave(e.Sesion, e.Agente)] = ahora;
                return;
            }
            permisos.Remove(Clave(e.Sesion, e.Agente));
            // Si la conversación se interrumpe o se cierra, olvida también los permisos de sus ayudantes.
            if (e.Tipo == "interrumpe" || e.Tipo == "fin")
                foreach (string k in permisos.Keys.Where(k => k.StartsWith(e.Sesion + "/", StringComparison.Ordinal)).ToList()) permisos.Remove(k);
            DejarDeAvisar();
        }

        // Cuando se resuelve el permiso que estaba anunciando, quita el aviso y vuelve a pensar o a la calma. Si
        // alguien más espera otro, ActualizarAnimo lo anuncia enseguida con su nombre.
        void DejarDeAvisar()
        {
            if (Animo != Animo.Permiso || permisos.ContainsKey(avisado)) return;
            globoHasta = 0;
            Sentir(Sesiones.Any(q => q.Estado == EstadoSesion.Trabaja) ? Animo.Piensa : Animo.Normal, double.MaxValue);
        }

        // Responde a un evento recién llegado: cambia de ánimo, habla o hace un gesto según lo que pasó.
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

            // Qué hace con cada tipo de evento. Los nombres los pone scripts/hook.mjs.
            switch (e.Tipo)
            {
                // Órdenes de la persona: que venga o que se cierre.
                case "llamar": Llamar(); break;
                case "dormir": Cerrar(); return;
                // Se abrió una conversación: saluda y dice el nombre del proyecto.
                case "sesion":
                    Salir();
                    Hablar(Textos.Di("¡Hola! Vamos con ", "Hi! Let's work on ") + new Sesion { Proyecto = e.Proyecto }.Nombre + ".", 4);
                    break;
                // Los archivos del plugin no coinciden con los publicados.
                case "integridad":
                    Salir();
                    Sentir(Animo.Triste, 12);
                    Hablar(Textos.Di("Alguien cambió mis archivos. Si no fuiste tú, reinstálame.", "Someone changed my files. If it wasn't you, reinstall me."), 12);
                    break;
                // La persona envió un mensaje.
                case "piensa":
                    if (Pandilla.TrabajandoEn(e.Sesion) == 0) Pandilla.Ayudaron(e.Sesion); // pedido nuevo, cuenta nueva
                    Sentir(Animo.Piensa, double.MaxValue);
                    Hablar(Textos.Di("Déjame pensar…", "Let me think…"), 3);
                    break;
                // Claude va a usar una herramienta: pone el ánimo que le toca y lo cuenta.
                case "usa":
                    Sentir(AnimoDe(e.Categoria), double.MaxValue);
                    Contar(e);
                    break;
                // La herramienta terminó bien. Si escribió un archivo, lo enseña.
                case "hizo":
                    if (e.Categoria == "escribe") MostrarCodigo(e);
                    Sentir(AnimoDe(e.Categoria), 2.2);
                    break;
                // La herramienta falló.
                case "fallo":
                    Sentir(Animo.Triste, 2.5);
                    Hablar(Textos.Di("Eso no salió. Lo reviso.", "That didn't work. Checking."), 3);
                    break;
                // Claude recibió una idea enviada desde el panel.
                case "idea":
                    Sentir(Animo.Piensa, double.MaxValue);
                    Hablar(Textos.Di("¡Idea recibida! Me pongo con ella.", "Got your idea! On it."), 5);
                    break;
                // Claude terminó de responder.
                case "termina": Terminar(e); break;
                // La persona detuvo a Claude.
                case "interrumpe":
                    Sentir(Animo.Normal, double.MaxValue);
                    Hablar(Textos.Di("Vale, me detengo.", "OK, stopping."), 3);
                    break;
                // Claude se paró por un error.
                case "error":
                    Sentir(Animo.Triste, 6);
                    Hablar(Textos.Di("Me quedé a medias por un error. Míralo en Claude.", "An error stopped me. Check Claude."), 8);
                    break;
            }
            if (panel.IsVisible) panel.Refrescar();
        }

        // El final de una respuesta: lo celebra y, si alguien la ayudó, bailan todos juntos.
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

        // La carpeta del proyecto de un evento: la de su sesión si la conoce, o la que trae el evento.
        string ProyectoDe(Evento e)
        {
            Sesion q = Sesiones.FirstOrDefault(k => k.Id == e.Sesion);
            return q == null ? e.Proyecto : q.Proyecto;
        }

        // Convierte la categoría de una herramienta en un ánimo. También lo usan los amigos.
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

        // La frase que describe un paso, para el globo y para la lista del panel.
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

        // Cuenta en el globo lo que hace Claude. Si lee o escribe un archivo, pulsar el globo lo abre en VS
        // Code.
        void Contar(Evento e)
        {
            Hablar(Frase(e), 4);
            if (e.Categoria != "escribe" && e.Categoria != "lee") return;
            archivoGlobo = e.Archivo;
            lineaGlobo = Math.Max(1, e.Linea);
        }

        // Tras escribir un archivo, lo cuenta en el globo y abre su proyecto si hace falta.
        void MostrarCodigo(Evento e)
        {
            Contar(e);
            AbrirProyecto(e);
        }

        // Abre en VS Code el proyecto donde se acaba de escribir. Solo actúa si la persona activó esa opción
        // y el archivo no está ya en una ventana abierta.
        void AbrirProyecto(Evento e)
        {
            string proyecto = ProyectoDe(e);
            if (!Datos.Opcion("abrirVSCode", false) || proyecto == "" || Datos.AbiertoEnCode(e.Archivo)) return;
            // Una vez por proyecto: si la persona cierra VS Code, no se le vuelve a abrir.
            if (Almacen.Dentro(e.Archivo, proyecto) && proyectosAbiertos.Add(proyecto))
                VerEnCode(proyecto, e.Archivo, e.Linea);
        }
    }
}
