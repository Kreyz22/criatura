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
        // PAUSA son los segundos sin moverse que borran la cuenta, minimo es lo que debe medir cada pasada y
        // vueltasMinimas, los cambios de sentido necesarios. El resto sigue el movimiento actual.
        const double PAUSA = 0.6;
        readonly double minimo;
        readonly int vueltasMinimas;
        double ultimoX, recorrido, ultima = double.MinValue;
        int lado, vueltas;

        // Fija cómo de amplio y repetido tiene que ser el vaivén para que cuente.
        public Vaiven(double recorridoMinimo, int cuantasVueltas) { minimo = recorridoMinimo; vueltasMinimas = cuantasVueltas; }

        // Recibe la posición horizontal del ratón y la hora en segundos. Devuelve true cuando ya hubo
        // suficientes vueltas seguidas.
        public bool Mover(double x, double ahora)
        {
            // Si el ratón estuvo quieto un rato, el gesto empieza de cero.
            if (ahora - ultima > PAUSA) { vueltas = 0; recorrido = 0; lado = 0; ultimoX = x; }
            ultima = ahora;
            int hacia = Math.Sign(x - ultimoX);
            if (hacia == 0) return vueltas >= vueltasMinimas;
            // Al cambiar de sentido cuenta una vuelta, pero solo si la pasada anterior fue bastante larga.
            // Así no valen los temblores de la mano.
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
        // Quién es, en qué conversación ayuda, qué tipo de subagente es y qué tarea tiene; después, con qué
        // figura sale en pantalla y cuándo dio señales por última vez. Duda es la hora en que quizá lo
        // pararon; con MaxValue no hay sospecha.
        public string Id = "", Sesion = "", Tipo = "", Tarea = "";
        public Especie Especie;
        public bool Lazo, SinSitio;                 // SinSitio: ya están los seis en pantalla
        public Evento Paso;                         // lo último que hizo
        public DateTime Ultimo, Duda = DateTime.MaxValue;

        // El nombre que se muestra. Quien no tiene figura en pantalla se llama solo «Otro amigo».
        public string Nombre { get { return SinSitio ? Textos.Di("Otro amigo", "Another friend") : Pandilla.NombreDe(Especie, Lazo); } }
    }

    // El grupo de amigos. A partir de los eventos sabe quién ayuda en cada conversación, trae y despide sus
    // figuras y les da la palabra por turnos.
    public class Pandilla
    {
        // Tiempos en segundos: cuánto se espera a un ayudante callado, cuánto si además se sospecha que lo
        // pararon y durante cuánto se ignoran los avisos atrasados de uno que ya se fue.
        const double SEGUNDOS_SIN_NOTICIAS = 600, SEGUNDOS_DE_DUDA = 20, SEGUNDOS_TRAS_DESPEDIRSE = 3;
        // Separación entre la criatura y el primer amigo de cada lado, y entre un amigo y el siguiente.
        const double CERCA = 66, HUECO = 58;
        // Topes de las listas de encargos y de despedidos, para que no crezcan sin fin.
        const int MAX_ENCARGOS = 20, MAX_DESPEDIDOS = 60;
        // Las tres especies de amigo. Con lazo y sin lazo dan las seis figuras posibles.
        static readonly Especie[] ESPECIES = { Especie.Lupa, Especie.Tecla, Especie.Chispa };

        // Los ayudantes y sus figuras van en listas aparte, porque una figura también puede estar de visita
        // o despidiéndose. despedidos guarda a qué hora se fue cada uno, conAyuda las conversaciones en las
        // que ayudó alguien y voz es el amigo que habla ahora.
        public readonly List<Ayudante> Ayudantes = new List<Ayudante>();
        public readonly Random Azar = new Random();
        readonly Cuerpo jefa;
        readonly List<Amigo> amigos = new List<Amigo>();
        readonly List<Evento> encargos = new List<Evento>();   // tareas pedidas que aún no tienen amigo
        readonly Dictionary<string, DateTime> despedidos = new Dictionary<string, DateTime>();
        readonly HashSet<string> conAyuda = new HashSet<string>();
        Amigo voz;

        // Recibe a la criatura principal, para saber dónde está y cuándo deja hablar a un amigo.
        public Pandilla(Cuerpo duena) { jefa = duena; }

        // Consultas rápidas para la ventana principal: si hay amigos en pantalla, si alguno está hablando y
        // cuántos ayudantes trabajan en una conversación.
        public bool Hay { get { return amigos.Count > 0; } }
        public bool Hablando { get { return voz != null; } }
        public int TrabajandoEn(string sesion) { return Ayudantes.Count(a => a.Sesion == sesion); }
        // ¿Alguien ayudó desde la última vez que se preguntó por esta sesión?
        public bool Ayudaron(string sesion) { return conAyuda.Remove(sesion); }

        // Nombre de cada amigo según su especie. El doble con lazo lleva un nombre parecido para
        // distinguirlo.
        public static string NombreDe(Especie e, bool lazo)
        {
            switch (e)
            {
                case Especie.Lupa: return lazo ? "Lupi" : "Lupa";
                case Especie.Chispa: return lazo ? "Chispi" : "Chispa";
                default: return lazo ? "Tecli" : "Tecla";
            }
        }

        // Busca a un ayudante por su id. Devuelve null si no está trabajando o si el id viene vacío.
        public Ayudante Buscar(string id) { return id == "" ? null : Ayudantes.FirstOrDefault(a => a.Id == id); }

        // ------------------------------------------------------------ quién hace qué

        // Recibe cada evento y mantiene al día quién está ayudando. Los de la conversación principal van
        // aparte; con los demás crea al ayudante si es nuevo, anota lo que hizo o lo despide.
        public void Atender(Evento e)
        {
            if (e.Agente == "") { AtenderPrincipal(e); return; }
            if (e.Tipo == "vuelve") { Despedir(e.Agente, e); return; }

            // Justo después de una despedida pueden llegar avisos atrasados. Sin este filtro, el amigo
            // volvería a aparecer por error.
            DateTime adios;
            bool recien = despedidos.TryGetValue(e.Agente, out adios) && (e.Hora - adios).TotalSeconds < SEGUNDOS_TRAS_DESPEDIRSE;
            if (recien && e.Tipo != "llega") return; // un aviso que llegó tarde

            // Anota su última acción y borra la sospecha de que lo pararon. Si el evento es un encargo, el
            // oficio que trae es el del ayudante que se pide, así que no sirve para saber quién es este.
            bool encarga = e.Categoria == "agente";
            Ayudante a = Buscar(e.Agente) ?? Nuevo(e, encarga ? "" : e.Oficio);
            a.Ultimo = e.Hora;
            a.Duda = DateTime.MaxValue;
            if (e.Tipo == "usa" || e.Tipo == "hizo" || e.Tipo == "fallo") a.Paso = e;
            if (encarga) AtenderEncargo(e); // un ayudante también puede pedir ayuda
        }

        // Eventos de la conversación principal que afectan a los ayudantes: se cierra, la interrumpen o
        // reparte un encargo.
        void AtenderPrincipal(Evento e)
        {
            if (e.Tipo == "fin")
            {
                // La conversación se cerró: se van todos sus ayudantes y se olvida lo que quedaba pendiente.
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

        // Une cada tarea pedida con el ayudante que la hace. Los avisos llegan sin orden fijo: a veces
        // primero la tarea y a veces primero el ayudante.
        void AtenderEncargo(Evento e)
        {
            if (e.Tipo == "usa")
            {
                // Se acaba de pedir ayuda. Si ya llegó un ayudante de ese tipo sin tarea, es la suya; si no,
                // queda apuntada hasta que aparezca.
                Ayudante libre = Ayudantes.FirstOrDefault(a => a.Sesion == e.Sesion && a.Tarea == "" && a.Tipo == e.Oficio);
                if (libre != null) { libre.Tarea = e.Detalle; return; }
                encargos.Add(e);
                if (encargos.Count > MAX_ENCARGOS) encargos.RemoveAt(0);
                return;
            }
            if (e.Tipo != "hizo" && e.Tipo != "fallo") return;
            // El encargo ya tiene respuesta y deja de estar pendiente. El id que trae confirma de quién era
            // la tarea y, si volvió terminada, se despide a ese ayudante.
            encargos.Remove(encargos.FirstOrDefault(k => k.Sesion == e.Sesion && k.Detalle == e.Detalle));
            Ayudante suyo = Buscar(e.Creado);
            if (suyo != null && e.Detalle != "") suyo.Tarea = e.Detalle;
            if (e.Acabado) Despedir(e.Creado, null);
        }

        // Da de alta a un ayudante desconocido y lo devuelve. Le asigna un encargo pendiente de su
        // conversación, mejor si es de su tipo, elige su figura y apunta que hubo ayuda.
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
            // Quita las figuras que ya están en uso y pone delante la de su oficio. El doble con lazo solo
            // tiene preferencia para los ayudantes que trae este plugin, cuyo tipo empieza por «criatura:».
            var libres = new bool[] { false, true }
                .SelectMany(lazo => ESPECIES.Select(e => new { Especie = e, Lazo = lazo }))
                .Where(o => !Ayudantes.Any(k => !k.SinSitio && k.Especie == o.Especie && k.Lazo == o.Lazo))
                .OrderBy(o => o.Especie == suya && (propio || !o.Lazo) ? 0 : 1)
                .ToList();
            // Si no queda ninguna figura libre, trabaja igual pero sin salir en pantalla.
            a.SinSitio = libres.Count == 0;
            a.Especie = a.SinSitio ? suya : libres[0].Especie;
            a.Lazo = !a.SinSitio && libres[0].Lazo;
        }

        // Elige la especie por las palabras que lleva el tipo de ayudante: Lupa busca y lee, Chispa prueba y
        // ejecuta, y Tecla se ocupa de todo lo demás.
        static Especie EspecieDe(string tipo)
        {
            string t = tipo.ToLowerInvariant();
            Func<string[], bool> tiene = delegate(string[] partes) { return partes.Any(p => t.Contains(p)); };
            if (tiene(new string[] { "lupa", "explor", "plan", "search", "research", "review", "guide", "fetch" })) return Especie.Lupa;
            if (tiene(new string[] { "chispa", "test", "verif", "build", "run", "check" })) return Especie.Chispa;
            return Especie.Tecla;
        }

        // Retira a un ayudante que terminó o dejó de dar señales. Si viene el evento que lo anuncia, le
        // añade su nombre y su tarea para mostrarlos en el panel.
        void Despedir(string id, Evento aviso)
        {
            Ayudante a = Buscar(id);
            if (a == null) return;
            if (aviso != null) { aviso.Detalle = a.Tarea; aviso.Quien = a.Nombre; }
            Ayudantes.Remove(a);
            // Anota la hora de salida para reconocer los avisos atrasados y pide a su figura que lo celebre.
            if (despedidos.Count > MAX_DESPEDIDOS) despedidos.Clear();
            despedidos[id] = aviso == null ? DateTime.Now : aviso.Hora;
            Amigo figura = amigos.FirstOrDefault(k => k.Tarea == a);
            if (figura != null) figura.Terminar();
        }

        // ------------------------------------------------------------ en pantalla

        // Un paso de la animación de todo el grupo. Recibe la hora y el tiempo que pasó desde el paso
        // anterior, los dos en segundos.
        public void Vivir(double ahora, double dt)
        {
            // Despide a quien lleva demasiado tiempo callado y trae la figura de quien aún no la tiene en
            // pantalla.
            foreach (Ayudante a in Ayudantes.ToList())
            {
                bool perdido = (DateTime.Now - a.Ultimo).TotalSeconds > SEGUNDOS_SIN_NOTICIAS;
                bool parado = a.Duda != DateTime.MaxValue && (DateTime.Now - a.Duda).TotalSeconds > SEGUNDOS_DE_DUDA;
                if (perdido || parado) { Despedir(a.Id, null); continue; }
                if (!a.SinSitio && !amigos.Any(k => k.Tarea == a)) Traer(a.Especie, a.Lazo).Empezar(a);
            }
            if (amigos.Count == 0) return;

            // Coloca y mueve a cada amigo, y cierra las ventanas de los que ya salieron de la pantalla.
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

        // Da la palabra a un amigo y calla al que estuviera hablando.
        public void DarVoz(Amigo a)
        {
            if (voz != null && voz != a) voz.Callar();
            voz = a;
            a.Hablar();
        }

        // Devuelve la figura pedida, y la crea si no está en pantalla. La nueva empieza más lejos cuantos
        // más amigos vengan de camino, para que no lleguen amontonados.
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
            // Quien ya se está yendo deja libre su sitio.
            List<Amigo> grupo = amigos.Where(k => !k.SeVa).ToList();
            Rect piso = jefa.Piso, suelo = SystemParameters.WorkArea;
            int n = 0;
            // Primera vuelta: los sitios de la superficie donde está la criatura.
            foreach (double px in Sitios(jefa.Destino, piso.Left - 20, piso.Right + 20))
            {
                if (n == grupo.Count) return;
                grupo[n++].Sitio = new Point(px, piso.Top);
            }
            // Segunda vuelta: los que faltan se reparten por el borde inferior de la pantalla.
            foreach (double px in Sitios(jefa.Destino, suelo.Left + 30, suelo.Right - 30))
            {
                if (n == grupo.Count) return;
                grupo[n++].Sitio = new Point(px, suelo.Bottom);
            }
        }

        // Calcula posiciones a derecha e izquierda del centro, cada vez más lejos. Solo devuelve las que
        // quedan dentro de los límites.
        static IEnumerable<double> Sitios(double centro, double izquierda, double derecha)
        {
            for (int k = 0; k < 60; k++)
            {
                double px = centro + (k % 2 == 0 ? 1 : -1) * (CERCA + k / 2 * HUECO);
                if (px >= izquierda && px <= derecha) yield return px;
            }
        }

        // ------------------------------------------------------------ jugar

        // Invita a las tres especies a pasar un rato, sin trabajo. Se usa al jugar y al activar el reparto
        // de trabajo.
        public void Visitar() { foreach (Especie e in ESPECIES) Traer(e, false).Visitar(); }

        // Pide a todos que bailen. Los que están ocupados siguen con lo suyo.
        public void Fiesta() { foreach (Amigo a in amigos) a.Bailar(); }

        // Vuelve a poner a los amigos por delante de las demás ventanas.
        public void Encima() { foreach (Amigo a in amigos) Ventanas.Encima(a); }

        // Muestra u oculta a todos a la vez, para apartarlos cuando hay algo a pantalla completa.
        public void Mostrar(Visibility v) { foreach (Amigo a in amigos) a.Visibility = v; }
    }

    // Un amigo en pantalla: llega corriendo, trabaja en lo suyo, lo celebra y se va.
    public class Amigo : Window
    {
        // En qué punto de su visita está: de camino, trabajando, celebrando, haciendo compañía sin tarea o
        // marchándose.
        enum Momento { Llega, Trabaja, Celebra, Espera, SeVa }

        // Medidas de la ventana y del dibujo. CELDA es el lado de cada píxel de la figura y ALTURA, lo que
        // mide el amigo.
        const double ANCHO = 240, ALTO = 140, CELDA = 3, ALTURA = Dibujo.FILAS * CELDA;
        // Velocidad al andar y al correr, segundos que dura un salto y distancia fuera de la pantalla desde
        // la que llega.
        const double ANDAR = 130, CORRER = 380, SALTO = 0.55, DESDE_LEJOS = 50;
        // Espacio que necesita un globo por encima de la cabeza.
        const double SITIO_PARA_GLOBO = 64;
        // Segundos que se queda cuando viene de visita y cuando ya terminó su tarea.
        const double SEGUNDOS_VISITA = 16, SEGUNDOS_ESPERA = 25;

        // Lo que la pandilla consulta o cambia: qué figura es, a qué ayudante representa (null si no tiene
        // tarea), dónde debe ponerse y si ya salió de la pantalla.
        public readonly Especie Especie;
        public readonly bool Lazo;
        public Ayudante Tarea { get; private set; }
        public Point Sitio;
        public bool Lejos { get; private set; }

        // Con quién vive y lo que necesita para dibujarse. caricias reconoce cuándo le pasan el ratón por
        // encima.
        readonly Pandilla casa;
        readonly Cuerpo jefa;
        readonly Lienzo lienzo = new Lienzo();
        readonly Pose pose = new Pose();
        readonly List<Particula> particulas = new List<Particula>();
        readonly Vaiven caricias = new Vaiven(10, 3);
        // Cómo está ahora: momento, ánimo, posición y las horas a las que toca cada cambio. x es su centro e
        // y, el suelo que pisa. acabo avisa de que el trabajo terminó antes de que llegara.
        Momento momento = Momento.Llega;
        Animo animo = Animo.Normal;
        double x, y, ahora, hasta, gestoDesde, sigGesto, sigParticula, sigParpadeo, finParpadeo, aplastadoHasta;
        bool salta, andando, acabo;
        // El salto en curso: cuándo empezó, de dónde sale y adónde llega.
        double saltoDesde;
        Point salto0, salto1;
        // La última acción de su ayudante que ya vio, y desde cuándo.
        Evento visto;
        double vistoDesde;
        // Lo que dice su globo y la última tarea que ya anunció. globoHasta vale -1 mientras el mensaje
        // espera su turno.
        string globo = "", dicha = "";
        double globoSegundos, globoHasta = -1;

        // Datos calculados al momento: la zona útil de la pantalla, dónde está, si llega o se va y si quiere
        // hablar o ya está hablando.
        static Rect Area { get { return SystemParameters.WorkArea; } }
        public double X { get { return x; } }
        public double Y { get { return y; } }
        public bool SeVa { get { return momento == Momento.SeVa; } }
        public bool Llegando { get { return momento == Momento.Llega; } }
        public bool QuiereHablar { get { return globo != "" && globoHasta < 0 && momento != Momento.Llega; } }
        public bool Habla { get { return globoHasta > ahora; } }
        string Nombre { get { return Pandilla.NombreDe(Especie, Lazo); } }

        // Crea la ventana de un amigo fuera de la pantalla, a la derecha. enFila es cuántos llegan delante
        // de él.
        public Amigo(Pandilla pandilla, Cuerpo duena, Especie especie, bool lazo, int enFila)
        {
            // Guarda quién es y viste la figura con su especie y su lazo.
            casa = pandilla;
            jefa = duena;
            Especie = especie;
            Lazo = lazo;
            pose.Especie = especie;
            pose.Lazo = lazo;
            // Ventana transparente, sin marco y siempre encima: solo se ve el dibujo.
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
            // Empieza pasado el borde derecho, con los pies en el suelo de la pantalla.
            x = Area.Right + DESDE_LEJOS + enFila * 60;
            y = Area.Bottom;
            Sitio = new Point(x, y);
            Left = x - ANCHO / 2;
            Top = y - ALTO;
            // Con un clic cuenta qué está haciendo y con el botón derecho abre el menú de la criatura. Pasar
            // el ratón varias veces por encima cuenta como caricias.
            MouseLeftButtonUp += delegate { Tocar(); };
            MouseRightButtonUp += delegate { jefa.AbrirMenu(this); };
            MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!caricias.Mover(e.GetPosition(this).X, ahora)) return;
                if (pose.Gesto == Gesto.Caricia) gestoDesde = ahora;
                else Hacer(Gesto.Caricia, 1);
            };
            // Se muestra sin quitar el foco a la ventana en la que se está trabajando.
            Show();
            Ventanas.SinFoco(this);
        }

        // ------------------------------------------------------------ lo que le pasa

        // Recibe a su ayudante y se pone en camino. También sirve si ya estaba en pantalla, de visita o
        // yéndose.
        public void Empezar(Ayudante a)
        {
            Tarea = a;
            acabo = false;
            dicha = "";
            visto = null;
            momento = Momento.Llega;
        }

        // Viene de visita, sin tarea. Si ya estaba haciendo compañía se queda más rato, y si tiene trabajo
        // no cambia nada.
        public void Visitar()
        {
            if (Tarea != null) return;
            if (momento == Momento.Espera) Esperar(SEGUNDOS_VISITA);
            else momento = Momento.Llega;
        }

        // Su ayudante terminó: toca celebrarlo.
        public void Terminar()
        {
            if (momento == Momento.Llega) acabo = true; // primero llega y luego lo celebra
            else Celebrar();
        }

        // Suelta la tarea y lo festeja un par de segundos. Si tiene a la criatura al lado, los dos chocan a
        // la vez.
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

        // Se queda sin tarea haciendo compañía los segundos indicados. Después se despide.
        void Esperar(double segundos)
        {
            Tarea = null;
            momento = Momento.Espera;
            animo = Animo.Normal;
            hasta = ahora + segundos;
            sigGesto = ahora + 2 + casa.Azar.NextDouble() * 3;
        }

        // Baila si no está ocupado. Cuando acaba el baile, se despide.
        public void Bailar()
        {
            if (momento != Momento.Espera && momento != Momento.Celebra) return;
            Esperar(Dibujo.Duracion(Gesto.Baila) + 0.2);
            Hacer(Gesto.Baila, 1);
        }

        // Al hacerle clic se presenta o dice en qué está trabajando. Habla enseguida, sin esperar turno.
        void Tocar()
        {
            Hacer(Gesto.Caricia, 1);
            Decir(Tarea == null ? Textos.Di("¡Hola! Soy ", "Hi! I'm ") + Nombre + "."
                : Nombre + ": " + (Tarea.Tarea == "" ? Textos.Di("ayudando", "helping") : Tarea.Tarea), 3);
            casa.DarVoz(this);
        }

        // Empieza un gesto desde el principio. lado es hacia dónde lo hace: 1 derecha, -1 izquierda.
        void Hacer(Gesto g, int lado)
        {
            pose.Gesto = g;
            pose.Lado = lado;
            gestoDesde = ahora;
            sigParticula = 0;
        }

        // Prepara un mensaje y los segundos que durará. No se ve hasta que la pandilla le da la palabra.
        void Decir(string texto, double segundos)
        {
            globo = texto;
            globoSegundos = segundos;
            globoHasta = -1;
        }

        // Hablar enseña el mensaje preparado y empieza a contar su tiempo; Callar lo borra.
        public void Hablar() { globoHasta = ahora + globoSegundos; }
        public void Callar() { globo = ""; globoHasta = -1; }

        // ------------------------------------------------------------ cada instante

        // Un paso de su animación. Actualiza posición, momento y gestos; después mueve la ventana y pide que
        // se vuelva a dibujar.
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

        // Hace lo que toca según el momento en que está y pasa al siguiente cuando corresponde. Al
        // marcharse, avisa con Lejos cuando ya no se le ve.
        void Actuar()
        {
            bool quieto = !salta && !andando;
            if (momento == Momento.Llega && quieto) Llegar();
            else if (momento == Momento.Trabaja)
            {
                // Su cara refleja lo último que hizo el ayudante. La tarea puede conocerse más tarde o
                // cambiar, y entonces la anuncia.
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
                // Al acabarse el tiempo se despide. Mientras tanto hace un gesto cada pocos segundos: anima
                // si otros trabajan o elige uno al azar.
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

        // Ya está en su sitio. De visita saluda y se presenta; con tarea recoge su encargo y empieza, o lo
        // celebra si el trabajo terminó mientras venía.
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

        // Traduce lo último que hizo el ayudante a un ánimo del dibujo. Esperar un permiso va por delante de
        // todo lo demás.
        Animo AnimoDeTarea()
        {
            if (jefa.EsperaPermiso(Tarea)) return Animo.Permiso;
            Evento p = Tarea.Paso;
            if (p == null) return Animo.Lee; // todavía está leyendo su encargo
            // Anota cuándo vio cada acción nueva: un fallo lo entristece un momento y, si lo último ya
            // acabó, al poco rato pasa a pensar.
            if (p != visto) { visto = p; vistoDesde = ahora; }
            if (p.Tipo == "fallo") return ahora - vistoDesde < 2.5 ? Animo.Triste : Animo.Piensa;
            if (p.Tipo == "hizo" && ahora - vistoDesde > 2.2) return Animo.Piensa;
            return Cuerpo.AnimoDe(p.Categoria);
        }

        // ------------------------------------------------------------ moverse

        // Lo acerca a su sitio, o a la salida si se va. Según la distancia y la altura salta, corre o anda.
        void Moverse(double dt)
        {
            pose.Camina = false;
            if (salta)
            {
                // Salto en curso: k va de 0 a 1 mientras la figura sigue una curva hasta el destino. Al caer
                // se aplasta un instante.
                double k = Math.Min(1, (ahora - saltoDesde) / SALTO);
                x = salto0.X + (salto1.X - salto0.X) * k;
                y = salto0.Y + (salto1.Y - salto0.Y) * k - 4 * 60 * k * (1 - k);
                pose.MiraX = Math.Sign(salto1.X - salto0.X);
                if (k >= 1) { salta = false; aplastadoHasta = ahora + 0.14; }
                return;
            }

            // Salta si su sitio está a otra altura. Desde el suelo se acerca primero andando; desde lo alto
            // de una ventana salta enseguida.
            Point meta = SeVa ? new Point(Area.Right + DESDE_LEJOS, Area.Bottom) : Sitio;
            double falta = meta.X - x, sube = meta.Y - y;
            bool enElSuelo = Math.Abs(y - Area.Bottom) < 3;
            if (Math.Abs(sube) > 40 && (!enElSuelo || Math.Abs(falta) < 130)) { Saltar(meta); return; }
            if (Math.Abs(sube) <= 40) y = meta.Y; // están moviendo la ventana que pisa

            // Ya en su sitio no corrige cada paso de la criatura, solo cuando se aleja.
            double margen = andando || momento == Momento.Llega || SeVa ? 3 : 26;
            andando = Math.Abs(falta) > margen;
            if (!andando) return;
            // Corre si está lejos o se marcha, y nunca se pasa de la meta.
            bool corre = Math.Abs(falta) > 160 || SeVa;
            x += Math.Sign(falta) * Math.Min(Math.Abs(falta), (corre ? CORRER : ANDAR) * dt);
            pose.Camina = true;
            pose.MiraX = Math.Sign(falta);
        }

        // Empieza un salto desde donde está. Moverse lo continúa en los pasos siguientes.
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

        // Prepara la pose de este instante: ánimo, gesto, parpadeo, mirada y partículas.
        void Gesticular(double dt)
        {
            pose.Animo = animo;
            pose.Tiempo = ahora + (int)Especie * 0.37 + (Lazo ? 0.2 : 0); // que no se muevan todos a la vez
            pose.EnElAire = salta;
            pose.Estira = ahora < aplastadoHasta ? 0.8 : salta ? 1.08 : 1;
            pose.GestoT = ahora - gestoDesde;
            // Un gesto termina al cumplir su duración, y se corta antes si el amigo se mueve o espera un
            // permiso.
            if (pose.Gesto != Gesto.Ninguno && (salta || andando || animo == Animo.Permiso || pose.GestoT > Dibujo.Duracion(pose.Gesto)))
                pose.Gesto = Gesto.Ninguno;

            // Parpadea cada pocos segundos, a intervalos irregulares para que parezca natural.
            if (ahora > sigParpadeo)
            {
                finParpadeo = ahora + 0.13;
                sigParpadeo = ahora + 2 + casa.Azar.NextDouble() * 4;
            }
            pose.Parpadea = ahora < finParpadeo;
            // Quieto y sin nada que hacer, mira hacia la criatura.
            if (!andando && !salta && animo == Animo.Normal) pose.MiraX = Math.Sign(jefa.CentroX - x);

            // Suelta corazones, notas o confeti según la pose, y mueve los que ya hay.
            if (ahora > sigParticula)
            {
                double espera;
                Particula q = Chispas.Soltar(pose, casa.Azar, ANCHO / 2, ALTO - ALTURA, CELDA, out espera);
                sigParticula = ahora + espera;
                if (q != null) particulas.Add(q);
            }
            Chispas.Mover(particulas, dt);
        }

        // Dibuja las partículas, el amigo y, si está hablando, su globo.
        void Pintar(DrawingContext dc)
        {
            Dibujo.Particulas(dc, particulas);
            Dibujo.Criatura(dc, pose, new Point(ANCHO / 2, ALTO), CELDA);
            // El globo solo sale si cabe por encima de la cabeza, y se ajusta para no salirse por los lados
            // de la pantalla.
            double cabeza = ALTO - ALTURA - 8;
            if (!Habla || y - ALTO + cabeza - Area.Top < SITIO_PARA_GLOBO) return;
            double izq = Math.Max(2, Area.Left + 6 - (x - ANCHO / 2));
            double der = Math.Min(ANCHO - 2, Area.Right - 6 - (x - ANCHO / 2));
            Dibujo.Globo(dc, globo, new Point(ANCHO / 2, cabeza), new Rect(izq, 0, Math.Max(60, der - izq), ALTO), Colores.De(Especie).Piel);
        }
    }
}
