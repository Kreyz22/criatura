// El panel donde se le cuentan ideas y el tirador del borde que sirve para llamarla.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CriaturaApp
{
    // Maneja la ventana descrita en Panel.xaml: envía las ideas y muestra qué pasó con ellas, quién está
    // ayudando y los últimos pasos de Claude.
    public class Panel
    {
        // Destinos especiales, además de las conversaciones abiertas. La @ evita confundirlos con el
        // identificador de una sesión.
        const string A_CODE = "@code", A_TERMINAL = "@terminal", A_GUARDAR = "@guardar";
        // Cuántas ideas y pasos se muestran, y cuántos caracteres puede tener una idea para viajar dentro de
        // un enlace.
        const int IDEAS_VISIBLES = 4, PASOS_VISIBLES = 5, MAXIMO_ENLACE = 4500;
        const double SEGUNDOS_AVISO = 8; // lo que se ve el motivo si una idea no se pudo enviar

        // La ventana, la criatura y las piezas de Panel.xaml que cambian mientras se usa.
        readonly Window ventana;
        readonly Cuerpo cuerpo;
        readonly TextBox texto;
        readonly TextBlock pista, estado, destinoTexto, ayuda;
        readonly Rectangle luz;
        readonly StackPanel ideas, actividad, amigos;
        readonly Rectangle marcaReparto;
        readonly Button enviar;
        // destino: a dónde va la próxima idea, una sesión o un destino especial. centro: altura a la que se
        // centra el panel.
        string destino = "";
        double centro;
        // Por qué no se pudo enviar la última idea, y hasta cuándo se muestra.
        string aviso = "";
        DateTime avisoHasta;

        // Crea el panel a partir de Panel.xaml. carpeta: donde está ese archivo.
        public static Panel Cargar(Cuerpo cuerpo, string carpeta)
        {
            using (FileStream f = File.OpenRead(System.IO.Path.Combine(carpeta, "Panel.xaml")))
                return new Panel(cuerpo, (Window)XamlReader.Load(f));
        }

        // Busca una pieza de la ventana por su nombre. Devuelve null si no existe o es de otro tipo.
        T Pieza<T>(string nombre) where T : class { return ventana.FindName(nombre) as T; }

        // Prepara la ventana una sola vez: guarda sus piezas, pone los textos y conecta los botones.
        Panel(Cuerpo dueno, Window v)
        {
            // Guarda las piezas que se usarán después. El cuadro de texto no admite más caracteres que el
            // máximo de una idea.
            cuerpo = dueno;
            ventana = v;
            texto = Pieza<TextBox>("Texto");
            texto.MaxLength = Almacen.MAX_IDEA;
            pista = Pieza<TextBlock>("Pista");
            estado = Pieza<TextBlock>("Estado");
            ayuda = Pieza<TextBlock>("Ayuda");
            destinoTexto = Pieza<TextBlock>("TextoDestino");
            luz = Pieza<Rectangle>("Luz");
            ideas = Pieza<StackPanel>("Ideas");
            actividad = Pieza<StackPanel>("Actividad");
            amigos = Pieza<StackPanel>("Amigos");
            marcaReparto = Pieza<Rectangle>("MarcaReparto");
            enviar = Pieza<Button>("Enviar");

            // Pone los textos en español o en inglés, según el idioma de Windows.
            pista.Text = Textos.Di("Cuéntame una idea o algo que quieras agregar…", "Tell me an idea or something to add…");
            enviar.Content = Textos.Di("Enviar", "Send");
            Pieza<TextBlock>("TituloIdeas").Text = Textos.Di("Tus ideas", "Your ideas");
            Pieza<TextBlock>("TituloActividad").Text = Textos.Di("Lo que voy haciendo", "What I'm doing");
            Pieza<TextBlock>("TituloAmigos").Text = Textos.Di("Mis amigos", "My friends");
            Pieza<TextBlock>("TextoReparto").Text = Textos.Di("Repartir el trabajo con mis amigos", "Share the work with my friends");
            Pieza<TextBlock>("NotaReparto").Text = Textos.Di("Más rápido en lo grande, pero gasta más de tu plan.", "Faster on big requests, but uses more of your plan.");
            Button cerrar = Pieza<Button>("Cerrar");
            cerrar.ToolTip = Textos.Di("Cerrar (Esc)", "Close (Esc)");

            // Qué hace cada botón, y qué pasa al escribir, al pulsar una tecla o cuando la ventana cambia de
            // tamaño.
            cerrar.Click += delegate { Ocultar(); };
            enviar.Click += delegate { Enviar(); };
            Pieza<Button>("Destino").Click += delegate { ElegirDestino(); };
            Pieza<Button>("Reparto").Click += delegate { cuerpo.CambiarReparto(); };
            texto.TextChanged += delegate { AlEscribir(); };
            ventana.PreviewKeyDown += Tecla;
            ventana.SizeChanged += delegate { Colocar(); };
            // Cerrar la ventana solo la esconde, porque una ventana de WPF cerrada no se puede volver a
            // abrir.
            ventana.Closing += delegate(object s, System.ComponentModel.CancelEventArgs e) { e.Cancel = true; Ocultar(); };
            AlEscribir();
        }

        // Lo que Cuerpo necesita de la ventana: si está abierta, dónde está para subirse encima y los
        // estilos para sus menús.
        public bool IsVisible { get { return ventana.IsVisible; } }
        public double Left { get { return ventana.Left; } }
        public double Top { get { return ventana.Top; } }
        public double ActualWidth { get { return ventana.ActualWidth; } }
        public object FindResource(string clave) { return ventana.FindResource(clave); }

        // ------------------------------------------------------------ abrir y cerrar

        // Muestra el panel a la altura del tirador, con un destino ya elegido y el cursor en el cuadro de
        // texto.
        public void Abrir(double alturaTirador)
        {
            centro = alturaTirador;
            destino = DestinoInicial();
            Refrescar();
            // Se coloca después de mostrarla, porque hasta entonces no se sabe cuánto mide de alto.
            ventana.Show();
            Ventanas.SinAltTab(ventana);
            Colocar();
            ventana.Activate();
            texto.Focus();
        }

        // Esconde el panel y avisa a Cuerpo. Si ya estaba escondido, no hace nada.
        public void Ocultar()
        {
            if (!ventana.IsVisible) return;
            ventana.Hide();
            cuerpo.AlCerrarPanel();
        }

        // Coloca el panel junto al borde derecho, con hueco para el tirador, y centrado a su altura sin
        // salirse de la pantalla.
        void Colocar()
        {
            Rect a = SystemParameters.WorkArea;
            ventana.Left = a.Right - ventana.Width - 50;
            // Deja sitio arriba para que la criatura se siente encima.
            double arriba = Math.Min(centro - ventana.ActualHeight / 2, a.Bottom - ventana.ActualHeight - 16);
            ventana.Top = Math.Max(a.Top + 90, arriba);
        }

        // Atajos del teclado: Esc cierra y Enter envía. Con Mayús + Enter se escribe otra línea.
        void Tecla(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { Ocultar(); e.Handled = true; }
            else if (e.Key == Key.Enter && texto.IsKeyboardFocused && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                Enviar();
                e.Handled = true;
            }
        }

        // Muestra la pista solo con el cuadro vacío y activa Enviar solo si hay algo escrito.
        void AlEscribir()
        {
            pista.Visibility = texto.Text == "" ? Visibility.Visible : Visibility.Hidden;
            enviar.IsEnabled = texto.Text.Trim() != "";
        }

        // ------------------------------------------------------------ destino

        // Las seis conversaciones con actividad más reciente, para ofrecerlas como destino.
        IEnumerable<Sesion> SesionesRecientes() { return cuerpo.Sesiones.OrderByDescending(q => q.Ultimo).Take(6); }

        // Elige el destino más útil: la última conversación activa; si no hay, una nueva en VS Code o en la
        // terminal; y si tampoco se puede, guardar la idea.
        string DestinoInicial()
        {
            Sesion q = SesionesRecientes().FirstOrDefault();
            if (q != null) return q.Id;
            if (Ventanas.ExisteEnlace("vscode")) return A_CODE;
            return Ventanas.ExisteEnlace("claude-cli") ? A_TERMINAL : A_GUARDAR;
        }

        // La sesión elegida, o null si el destino es especial o esa sesión ya se cerró.
        Sesion SesionElegida() { return cuerpo.Sesiones.FirstOrDefault(q => q.Id == destino); }

        // Cuenta en pocas palabras cómo está una conversación.
        static string Situacion(Sesion q)
        {
            if (q.Estado == EstadoSesion.PidePermiso) return Textos.Di("espera tu permiso", "waiting for you");
            return q.Estado == EstadoSesion.Trabaja ? Textos.Di("trabajando", "working") : Textos.Di("en pausa", "idle");
        }

        // Abre el menú para elegir a dónde va la idea.
        void ElegirDestino()
        {
            ContextMenu menu = new ContextMenu { Style = (Style)FindResource("Menu"), PlacementTarget = Pieza<Button>("Destino") };
            // Añade una opción al menú. Al pulsarla cambia el destino y el cursor vuelve al cuadro de texto.
            Action<string, string> opcion = delegate(string id, string nombre)
            {
                MenuItem m = new MenuItem { Header = nombre, Style = (Style)FindResource("OpcionMenu"), IsChecked = id == destino };
                m.Click += delegate { destino = id; avisoHasta = DateTime.MinValue; Refrescar(); texto.Focus(); };
                menu.Items.Add(m);
            };
            // Primero las conversaciones abiertas. VS Code y la terminal solo salen si Windows sabe abrir
            // sus enlaces, y guardar está siempre.
            foreach (Sesion q in SesionesRecientes()) opcion(q.Id, q.Nombre + "  ·  " + Situacion(q));
            if (Ventanas.ExisteEnlace("vscode")) opcion(A_CODE, Textos.Di("Conversación nueva en VS Code", "New conversation in VS Code"));
            if (Ventanas.ExisteEnlace("claude-cli")) opcion(A_TERMINAL, Textos.Di("Conversación nueva en la terminal", "New conversation in the terminal"));
            opcion(A_GUARDAR, Textos.Di("Guardar para después", "Save for later"));
            menu.IsOpen = true;
        }

        // Muestra el destino elegido y explica qué pasará con la idea al enviarla.
        void MostrarDestino()
        {
            Sesion q = SesionElegida();
            string para = Textos.Di("Para: ", "To: ");
            if (q != null)
            {
                // Conversación abierta: la explicación cambia si Claude trabaja, si está en pausa y se le
                // puede despertar, o si no.
                destinoTexto.Text = para + q.Nombre + "  ·  " + Situacion(q);
                ayuda.Text = q.Estado != EstadoSesion.EnPausa ? Textos.Di("Claude la recibe a mitad de tarea, sin parar lo que hace.", "Claude gets it mid-task, without stopping.")
                    : cuerpo.Datos.PuedeDespertar(q.Id) ? Textos.Di("Claude está en pausa: tu idea lo pone a trabajar ya.", "Claude is idle: your idea starts it right away.")
                    : Textos.Di("Claude la verá con tu próximo mensaje en esa conversación.", "Claude will see it with your next message there.");
            }
            else if (destino == A_CODE || destino == A_TERMINAL)
            {
                // Conversación nueva: la idea queda escrita, pero es la persona quien la envía.
                destinoTexto.Text = para + (destino == A_CODE ? Textos.Di("nueva en VS Code", "new in VS Code") : Textos.Di("nueva en la terminal", "new in the terminal"));
                ayuda.Text = Textos.Di("Te dejo la idea escrita en Claude. Solo tendrás que pulsar Enter.", "I'll type it into Claude. You just press Enter.");
            }
            else
            {
                destinoTexto.Text = Textos.Di("Guardar para después", "Save for later");
                ayuda.Text = Textos.Di("Queda en tu lista. Pídele a Claude /criatura:ideas cuando quieras.", "Stays on your list. Ask Claude /criatura:ideas anytime.");
            }
            // Un aviso reciente tiene preferencia sobre la explicación.
            if (DateTime.Now < avisoHasta) ayuda.Text = aviso;
        }

        // Explica por qué no se pudo enviar una idea. Se ve unos segundos aunque el panel se ponga al día
        // mientras tanto.
        void Avisar(string motivo)
        {
            aviso = motivo;
            avisoHasta = DateTime.Now.AddSeconds(SEGUNDOS_AVISO);
            ayuda.Text = aviso;
        }

        // ------------------------------------------------------------ enviar

        // Envía lo escrito al destino elegido y vacía el cuadro. Si no se pudo abrir la conversación, el
        // texto se queda para no perderlo.
        void Enviar()
        {
            string t = texto.Text.Trim();
            if (t == "") return;
            Sesion q = SesionElegida();
            // La idea se asocia al proyecto de su conversación o, si no la hay, al de la más reciente.
            string proyecto = q != null ? q.Proyecto : cuerpo.Sesiones.OrderByDescending(k => k.Ultimo).Select(k => k.Proyecto).FirstOrDefault() ?? "";

            // Una conversación nueva se abre con un enlace. En los demás casos la idea se guarda en disco,
            // con el id de su sesión si tiene una.
            if (destino == A_CODE || destino == A_TERMINAL)
            {
                if (!AbrirConversacion(t, destino, proyecto)) return;
            }
            else cuerpo.Datos.NuevaIdea(t, q != null ? q.Id : "", proyecto);

            texto.Clear();
            Refrescar();
            texto.Focus();
        }

        // Abre Claude en VS Code o en la terminal con la idea ya escrita. Si es demasiado larga para un
        // enlace, lo avisa en el panel y devuelve false.
        bool AbrirConversacion(string t, string donde, string proyecto)
        {
            if (t.Length > MAXIMO_ENLACE)
            {
                Avisar(Textos.Di("Es demasiado larga para abrirla así. Elige una conversación abierta o guárdala.", "Too long to open this way. Pick an open conversation or save it."));
                return false;
            }
            // Codifica el texto para que los espacios y símbolos no rompan el enlace. La terminal recibe
            // además la carpeta del proyecto.
            string q = Uri.EscapeDataString(t);
            string url = donde == A_CODE
                ? "vscode://anthropic.claude-code/open?prompt=" + q
                : "claude-cli://open?q=" + q + (proyecto == "" ? "" : "&cwd=" + Uri.EscapeDataString(proyecto));
            Ventanas.AbrirEnlace(url);
            return true;
        }

        // Envía una idea de la lista. Si el destino actual es guardar, elige otro. La manda a la
        // conversación o abre una nueva y la marca como entregada. Si no hay a dónde enviarla, lo dice.
        void EnviarGuardada(Idea i)
        {
            if (destino == A_GUARDAR) destino = DestinoInicial();
            Sesion q = SesionElegida();
            if (q != null) cuerpo.Datos.Reenviar(i, q.Id);
            else if (destino == A_GUARDAR) Avisar(Textos.Di("No hay ninguna conversación abierta. Abre Claude y vuelve a pulsar Enviar.", "No conversation is open. Open Claude and press Send again."));
            else if (AbrirConversacion(i.Texto, destino, i.Proyecto)) cuerpo.Datos.MarcarEntregada(i);
            Refrescar();
        }

        // ------------------------------------------------------------ listas

        // Pone al día todo el panel. Cuerpo lo llama cuando llegan novedades y el panel está abierto.
        public void Refrescar()
        {
            // Si la conversación elegida ya se cerró, busca otro destino.
            if (!destino.StartsWith("@", StringComparison.Ordinal) && SesionElegida() == null) destino = DestinoInicial();
            luz.Fill = Colores.Antena(cuerpo.Animo);
            estado.Text = FraseEstado();
            MostrarDestino();
            marcaReparto.Visibility = cuerpo.Datos.Opcion("repartir", false) ? Visibility.Visible : Visibility.Hidden;
            LlenarAmigos();
            LlenarIdeas();
            LlenarActividad();
        }

        // Quién está ayudando ahora y con qué. Sin ayudantes, la sección no ocupa sitio.
        void LlenarAmigos()
        {
            amigos.Children.Clear();
            List<Ayudante> lista = cuerpo.Pandilla.Ayudantes;
            Visibility v = lista.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Pieza<TextBlock>("TituloAmigos").Visibility = v;
            amigos.Visibility = v;
            // Una fila por ayudante, con el color de su amigo, su nombre, su tarea y lo que hace ahora.
            foreach (Ayudante a in lista)
            {
                TextBlock lado = new TextBlock { Text = Haciendo(a), Foreground = Colores.Suave, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                amigos.Children.Add(Fila(Colores.De(a.Especie).Piel, a.Nombre + (a.Tarea == "" ? "" : ": " + a.Tarea), lado));
            }
        }

        // Dice qué hace ahora un ayudante, según su último paso.
        string Haciendo(Ayudante a)
        {
            if (cuerpo.EsperaPermiso(a)) return Textos.Di("espera tu permiso", "waiting for you");
            switch (a.Paso == null ? "" : a.Paso.Categoria)
            {
                case "": return Textos.Di("empezando", "starting");
                case "escribe": return Textos.Di("escribiendo", "writing");
                case "lee": return Textos.Di("leyendo", "reading");
                case "busca": return Textos.Di("buscando", "searching");
                case "ejecuta": return Textos.Di("ejecutando", "running");
                case "web": return Textos.Di("en la web", "on the web");
                default: return Textos.Di("trabajando", "working");
            }
        }

        // El titular del panel. Si hay ayudantes habla de ellos, salvo cuando se espera un permiso; si no,
        // cuenta qué hace Claude.
        string FraseEstado()
        {
            int ayudan = cuerpo.Pandilla.Ayudantes.Count;
            if (ayudan > 0 && cuerpo.Animo != Animo.Permiso)
                return ayudan == 1 ? Textos.Di("Un amigo está ayudando", "A friend is helping")
                    : ayudan + Textos.Di(" amigos trabajan a la vez", " friends are working at once");
            switch (cuerpo.Animo)
            {
                case Animo.Permiso: return Textos.Di("Claude espera tu permiso", "Claude is waiting for you");
                case Animo.Piensa: return Textos.Di("Claude está pensando", "Claude is thinking");
                case Animo.Feliz: return Textos.Di("Claude ya terminó", "Claude is done");
                case Animo.Escribe: return Textos.Di("Claude está escribiendo código", "Claude is writing code");
                case Animo.Normal: case Animo.Duerme: case Animo.Triste: return Textos.Di("¿Qué hacemos?", "What's next?");
                default: return Textos.Di("Claude está trabajando", "Claude is working");
            }
        }

        // Un texto suave para explicar una lista que todavía está vacía.
        TextBlock Nota(string t)
        {
            return new TextBlock { Text = t, Foreground = Colores.Suave, TextWrapping = TextWrapping.Wrap };
        }

        // Una fila: cuadrito de color, texto y a la derecha una nota o un botón.
        Grid Fila(Brush color, string t, UIElement derecha)
        {
            // Tres columnas: el cuadrito, el texto, que ocupa el sitio libre, y lo que va a la derecha.
            Grid g = new Grid { Margin = new Thickness(0, 0, 0, 2), MinHeight = 26 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new Rectangle { Width = 6, Height = 6, Fill = color, HorizontalAlignment = HorizontalAlignment.Left });
            // El texto va en una sola línea y se recorta si no cabe. Al pasar el ratón se ve entero.
            TextBlock b = new TextBlock
            {
                Text = t.Replace("\r", "").Replace('\n', ' '),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = t,
            };
            Grid.SetColumn(b, 1);
            Grid.SetColumn(derecha, 2);
            g.Children.Add(b);
            g.Children.Add(derecha);
            return g;
        }

        // Un botón pequeño para las filas. accion es lo que hace al pulsarlo.
        Button BotonChico(string t, Action accion)
        {
            Button b = new Button { Content = t, Style = (Style)FindResource("Boton"), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(6, 0, 0, 0), FontSize = 12 };
            b.Click += delegate { accion(); };
            return b;
        }

        // Muestra las últimas ideas y su situación: recibida, en camino o guardada.
        void LlenarIdeas()
        {
            ideas.Children.Clear();
            List<Idea> lista = cuerpo.Datos.ListarIdeas(IDEAS_VISIBLES);
            if (lista.Count == 0) ideas.Children.Add(Nota(Textos.Di("Aquí verás cada idea y si Claude ya la recibió.", "Each idea shows here, and whether Claude got it.")));
            foreach (Idea i in lista)
            {
                Idea idea = i;
                // Si su conversación ya se cerró nadie la va a recoger: vuelve a estar guardada.
                if (idea.Estado == EstadoIdea.Esperando && !cuerpo.Sesiones.Any(k => k.Id == idea.Para)) idea.Estado = EstadoIdea.Guardada;
                // A la derecha, una idea recibida solo lleva el aviso. Las demás se pueden quitar, y las
                // guardadas también enviar.
                StackPanel lado = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                Brush color = Colores.Verde;
                if (idea.Estado == EstadoIdea.Entregada)
                    lado.Children.Add(new TextBlock { Text = Textos.Di("Recibida", "Received"), Foreground = Colores.Suave, FontSize = 12, Margin = new Thickness(10, 0, 0, 0) });
                else
                {
                    color = idea.Estado == EstadoIdea.Guardada ? Colores.Azul : Colores.Ambar;
                    if (idea.Estado == EstadoIdea.Guardada) lado.Children.Add(BotonChico(Textos.Di("Enviar", "Send"), delegate { EnviarGuardada(idea); }));
                    else lado.Children.Add(new TextBlock { Text = Textos.Di("En camino", "On its way"), Foreground = Colores.Ambar, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
                    lado.Children.Add(BotonChico(Textos.Di("Quitar", "Remove"), delegate { cuerpo.Datos.Quitar(idea); Refrescar(); }));
                }
                ideas.Children.Add(Fila(color, idea.Texto, lado));
            }
        }

        // Muestra los últimos pasos de Claude y de sus amigos, con el más nuevo arriba.
        void LlenarActividad()
        {
            actividad.Children.Clear();
            List<Evento> pasos = cuerpo.Actividad.Take(PASOS_VISIBLES).ToList();
            if (pasos.Count == 0) actividad.Children.Add(Nota(Textos.Di("Cuando Claude trabaje, verás cada paso aquí.", "When Claude works, you'll see each step here.")));
            foreach (Evento p in pasos)
            {
                Evento paso = p;
                UIElement lado;
                // Si editó un archivo, un botón lleva a esa línea en VS Code. En los demás pasos se muestra
                // la hora.
                if (paso.Categoria == "escribe" && paso.Archivo != "" && paso.Tipo == "hizo")
                {
                    Sesion q = cuerpo.Sesiones.FirstOrDefault(k => k.Id == paso.Sesion);
                    lado = BotonChico(Textos.Di("Ver línea ", "See line ") + paso.Linea, delegate { cuerpo.VerEnCode(q == null ? paso.Proyecto : q.Proyecto, paso.Archivo, paso.Linea); });
                }
                else lado = new TextBlock { Text = paso.Hora.ToString("HH:mm"), Foreground = Colores.Suave, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                actividad.Children.Add(Fila(ColorPaso(paso), FrasePaso(paso), lado));
            }
        }

        // El color del cuadrito: rojo si falló, verde si terminó, ámbar si editó código o recibió una idea y
        // apagado en lo demás.
        static Brush ColorPaso(Evento e)
        {
            if (e.Tipo == "fallo") return Colores.Rojo;
            if (e.Tipo == "termina" || e.Tipo == "vuelve") return Colores.Verde;
            return e.Categoria == "escribe" || e.Tipo == "idea" ? Colores.Ambar : Colores.Linea;
        }

        // La frase completa de un paso. Si lo hizo un amigo, empieza por su nombre.
        static string FrasePaso(Evento e)
        {
            if (e.Tipo == "vuelve") return e.Quien + Textos.Di(" terminó", " finished") + (e.Detalle == "" ? "" : ": " + e.Detalle);
            return (e.Quien == "" ? "" : e.Quien + ": ") + QueHizo(e);
        }

        // Cuenta un paso ya hecho. Si no tiene una frase propia, usa la de Cuerpo.
        static string QueHizo(Evento e)
        {
            if (e.Tipo == "termina") return Textos.Di("Terminé la tarea", "Finished the task");
            if (e.Tipo == "idea") return Textos.Di("Recibí tu idea", "Got your idea");
            if (e.Tipo == "fallo") return Textos.Di("Falló: ", "Failed: ") + Cuerpo.Frase(e);
            if (e.Categoria == "escribe") return Textos.Di("Edité ", "Edited ") + e.NombreArchivo;
            if (e.Categoria == "lee" && e.NombreArchivo != "") return Textos.Di("Leí ", "Read ") + e.NombreArchivo;
            if (e.Categoria == "busca") return Textos.Di("Busqué en el proyecto", "Searched the project");
            if (e.Categoria == "web") return Textos.Di("Consulté la web", "Checked the web");
            return Cuerpo.Frase(e);
        }
    }

    // La pestaña del borde derecho: un clic la llama; se puede arrastrar arriba y abajo.
    public class Tirador : Window
    {
        // Medidas de la ventana y, en CERRADO, cuánto asoma la pestaña cuando el ratón no está encima.
        const double ANCHO = 128, ALTO = 56, CERRADO = 34;
        // A quién llama, dónde se pinta y lo que muestra: el ánimo y cuántas ideas hay pendientes.
        readonly Cuerpo cuerpo;
        readonly Lienzo lienzo = new Lienzo();
        Animo animo;
        int pendientes;
        // Cómo va el ratón: si está encima, si está pulsado, si ya la arrastró y a qué altura la agarró.
        bool encima, pulsado, movido;
        double agarreY;

        // Crea la pestaña: una ventana transparente, siempre encima de las demás y sin botón en la barra de
        // tareas.
        public Tirador(Cuerpo dueno)
        {
            cuerpo = dueno;
            Title = "Llamar a Criatura";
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
            // Se pega al borde derecho, a la altura donde se dejó la última vez.
            Left = SystemParameters.WorkArea.Right - ANCHO;
            Situar(cuerpo.Datos.Valor("tirador", 0.6) * SystemParameters.WorkArea.Height);

            // Se despliega cuando el ratón entra y se recoge cuando sale.
            MouseEnter += delegate { encima = true; lienzo.InvalidateVisual(); };
            MouseLeave += delegate { encima = false; lienzo.InvalidateVisual(); };
            // Al pulsar recuerda por dónde la agarró. Captura el ratón para no perderlo aunque salga de la
            // pestaña.
            MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                pulsado = true;
                movido = false;
                agarreY = Ventanas.Raton().Y - Top;
                CaptureMouse();
            };
            // Solo es un arrastre si se mueve cinco píxeles o más. Así un clic con un poco de temblor sigue
            // siendo un clic.
            MouseMove += delegate
            {
                if (!pulsado) return;
                double nuevo = Ventanas.Raton().Y - agarreY;
                if (!movido && Math.Abs(nuevo - Top) < 5) return;
                movido = true;
                Situar(nuevo);
            };
            // Al soltar, si la arrastró guarda la nueva altura; si fue un clic, abre o cierra el panel.
            MouseLeftButtonUp += delegate
            {
                if (!pulsado) return;
                pulsado = false;
                ReleaseMouseCapture();
                if (movido) cuerpo.Datos.Guardar("tirador", Top / SystemParameters.WorkArea.Height);
                else cuerpo.Alternar();
            };
            // El botón derecho abre el mismo menú que la criatura.
            MouseRightButtonUp += delegate { cuerpo.AbrirMenu(this); };
        }

        // Coloca la pestaña a la altura pedida, pegada a la derecha y sin salirse de la pantalla.
        void Situar(double arriba)
        {
            Rect a = SystemParameters.WorkArea;
            Left = a.Right - ANCHO;
            Top = Math.Max(a.Top + 8, Math.Min(a.Bottom - ALTO - 8, arriba));
        }

        // Recibe el ánimo y cuántas ideas hay pendientes, y solo vuelve a pintar si algo cambió.
        public void Actualizar(Animo a, int cuantas)
        {
            if (a == animo && cuantas == pendientes) return;
            animo = a;
            pendientes = cuantas;
            lienzo.InvalidateVisual();
        }

        // Dibuja la pestaña con la cara de la criatura. Con el ratón encima se ensancha y muestra un texto.
        void Pintar(DrawingContext dc)
        {
            double w = encima ? ANCHO : CERRADO, x = ANCHO - w;
            Brush antena = Colores.Antena(animo);
            // El borde derecho queda fuera para que parezca salir de la pantalla.
            Dibujo.Escalonado(dc, new Rect(x, 0, w + 6, ALTO), 4, encima ? Colores.Piel : Colores.Linea);
            Dibujo.Escalonado(dc, new Rect(x + 2, 2, w + 6, ALTO - 4), 4, Colores.Tinta);

            // La criatura en pequeño: la luz de la antena con el color de su ánimo, el tallo, la cabeza y
            // los ojos.
            double ojo = x + 9;
            dc.DrawRectangle(antena, null, new Rect(ojo + 5, 9, 8, 8));
            dc.DrawRectangle(Colores.PielSombra, null, new Rect(ojo + 7, 17, 4, 4));
            dc.DrawRectangle(Colores.Piel, null, new Rect(ojo - 1, 21, 20, 20));
            dc.DrawRectangle(Colores.PielLuz, null, new Rect(ojo - 1, 21, 20, 3));
            dc.DrawRectangle(Colores.Ojo, null, new Rect(ojo + 4, 27, 3, 7));
            dc.DrawRectangle(Colores.Ojo, null, new Rect(ojo + 11, 27, 3, 7));
            // Un cuadrito por cada idea pendiente, hasta tres.
            for (int i = 0; i < Math.Min(3, pendientes); i++)
                dc.DrawRectangle(Colores.Ambar, null, new Rect(ojo + 1 + i * 6, 45, 4, 4));
            if (encima) dc.DrawText(Dibujo.Escribir(Textos.Di("Llámame", "Call me"), 14, Colores.Crema, false, 0), new Point(x + 42, 18));
        }
    }
}
