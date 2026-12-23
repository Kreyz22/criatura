// Todo lo que la criatura lee y guarda en ~/.criatura: eventos, ideas y preferencias.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace CriaturaApp
{
    // Los textos en dos idiomas: español si Windows está en español e inglés en cualquier otro caso.
    public static class Textos
    {
        // El idioma se mira una sola vez, al arrancar. Di recibe las dos versiones de un texto y devuelve la
        // que toca.
        static readonly bool espanol = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es";
        public static string Di(string es, string en) { return espanol ? es : en; }
    }

    // Una línea de eventos.jsonl. La escribe scripts/hook.mjs.
    public class Evento
    {
        // Cuándo ocurrió, qué pasó, en qué conversación y proyecto, con qué tipo de acción, sobre qué
        // archivo y una descripción corta. Linea es dónde empieza el cambio y Lineas, cuántas líneas nuevas
        // hay.
        public DateTime Hora;
        public string Tipo = "", Sesion = "", Proyecto = "", Categoria = "", Archivo = "", Detalle = "";
        public int Linea, Lineas;

        // Solo si interviene un ayudante (subagente) de Claude.
        public string Agente = "";     // quién lo hizo; vacío si fue la conversación principal
        public string Oficio = "";     // qué tipo de ayudante es, o cuál se pide
        public string Creado = "";     // el ayudante que nació de este encargo
        public bool Acabado;           // el encargo ya volvió hecho
        public string Quien = "";      // su nombre en pantalla

        // Solo el nombre del archivo, sin su carpeta, para que quepa en pantalla.
        public string NombreArchivo { get { return Archivo == "" ? "" : Path.GetFileName(Archivo); } }
    }

    // Situación de una conversación: parada, trabajando o esperando que la persona apruebe algo.
    public enum EstadoSesion { EnPausa, Trabaja, PidePermiso }

    // Una conversación de Claude Code que sigue abierta.
    public class Sesion
    {
        // Su id y su carpeta, el estado actual y el que tenía antes de pedir permiso, para volver a él
        // después. Ultimo es la hora de su último evento.
        public string Id = "", Proyecto = "";
        public EstadoSesion Estado, EstadoPrevio;
        public string PermisoDe = "";  // qué ayudante espera el permiso; vacío si es la conversación
        public DateTime Ultimo;

        // Nombre para mostrar: el de la carpeta del proyecto, o «Claude» si no se conoce.
        public string Nombre
        {
            get
            {
                string n = Path.GetFileName(Proyecto.TrimEnd('\\', '/'));
                return n == "" ? "Claude" : n;
            }
        }
    }

    // Situación de una idea: de camino a una conversación, recibida por Claude o guardada para más tarde.
    public enum EstadoIdea { Esperando, Entregada, Guardada }

    // Una idea que la persona escribió en el panel.
    public class Idea
    {
        // Para es el id de la conversación que la recibirá, vacío si solo está guardada. Ruta es su archivo
        // y Creada, la hora en milisegundos desde 1970.
        public string Id = "", Texto = "", Para = "", Proyecto = "", Ruta = "";
        public long Creada;
        public EstadoIdea Estado;
    }

    // Lee y escribe todo lo que hay en ~/.criatura: preferencias, eventos, ideas y la señal de que la
    // criatura está abierta.
    public class Almacen
    {
        // La carpeta de datos. La variable CRIATURA_DIR permite usar otra, como hacen las pruebas para no
        // tocar la de verdad.
        public static readonly string Casa = Environment.GetEnvironmentVariable("CRIATURA_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".criatura");

        // El origen desde el que se cuentan las fechas, UTF-8 sin marca inicial, cuántos eventos antiguos se
        // repasan al abrir y las letras que caben en una idea.
        static readonly DateTime Epoca = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        const int HISTORIA = 300;
        const long MILISEGUNDOS_DIA = 86400000; // margen para fechas algo adelantadas
        public const int MAX_IDEA = 20000; // el mismo límite que scripts/hook.mjs

        // El lector de JSON, la ruta de cada archivo y carpeta, y las preferencias ya cargadas.
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        readonly string eventos = Path.Combine(Casa, "eventos.jsonl");
        readonly string pendientes = Path.Combine(Casa, "ideas", "pendientes");
        readonly string entregadas = Path.Combine(Casa, "ideas", "entregadas");
        readonly string configuracion = Path.Combine(Casa, "config.json");
        readonly string pid = Path.Combine(Casa, "criatura.pid");
        Dictionary<string, object> config = new Dictionary<string, object>();
        // Hasta qué byte del registro se ha leído, y el último trozo de texto que salió de él.
        long leido;
        string resto = "";

        // Crea las carpetas que falten y carga las preferencias. Si el archivo no existe o está dañado,
        // empieza sin ninguna.
        public Almacen()
        {
            Directory.CreateDirectory(pendientes);
            Directory.CreateDirectory(entregadas);
            Directory.CreateDirectory(Path.Combine(Casa, "vscode"));
            config = LeerJson(configuracion) ?? config;
        }

        // Apunta un fallo en errores.log para poder revisarlo después. Si el archivo está ocupado lo deja
        // pasar, para no provocar otro error.
        public static void AnotarError(Exception error)
        {
            try
            {
                File.AppendAllText(Path.Combine(Casa, "errores.log"),
                    DateTime.Now.ToString("o") + " app " + error + Environment.NewLine, Utf8);
            }
            catch (IOException) { }
        }

        // La hora actual en milisegundos desde 1970, la misma medida que usan los hooks.
        static long Ahora() { return (long)(DateTime.UtcNow - Epoca).TotalMilliseconds; }

        // Lee un archivo JSON como diccionario. Devuelve null si no existe o no se entiende, y quien llama
        // decide qué hacer.
        Dictionary<string, object> LeerJson(string ruta)
        {
            try { return json.Deserialize<Dictionary<string, object>>(File.ReadAllText(ruta, Utf8)); }
            catch (Exception) { return null; }
        }

        // Saca un valor como texto. Devuelve vacío si falta.
        static string Texto(Dictionary<string, object> d, string clave)
        {
            object v;
            return d.TryGetValue(clave, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
        }

        // Saca un valor como número entero. Devuelve 0 si falta o no es un número.
        static long Numero(Dictionary<string, object> d, string clave)
        {
            object v;
            if (!d.TryGetValue(clave, out v) || v == null) return 0;
            try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); }
            catch (Exception) { return 0; }
        }

        // El canal es de confianza limitada: cualquier programa local podría escribir ahí.
        // Antes de mostrar o usar nada se recorta y se quitan los caracteres de control.
        static string Limpio(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length > max) s = s.Substring(0, max);
            StringBuilder b = new StringBuilder(s.Length);
            foreach (char c in s) b.Append(c < 0x20 && c != '\r' && c != '\n' && c != '\t' ? ' ' : c);
            return b.ToString();
        }

        // Lo único que puede llevar un id: letras sin tilde, números, guion y guion bajo. \z es el final
        // exacto; con $ se colaría un salto de línea.
        static readonly System.Text.RegularExpressions.Regex soloId =
            new System.Text.RegularExpressions.Regex(@"^[A-Za-z0-9_-]{1,100}\z");
        // El id de sesión se usa para componer rutas (.turno): si no es un id limpio, fuera.
        static string IdSeguro(string s) { return s != null && soloId.IsMatch(s) ? s : ""; }

        // Lee el id de un ayudante, o vacío si no es válido. Las versiones anteriores anotaban aquí un
        // simple 1: eso no es un id.
        static string IdDeAyudante(Dictionary<string, object> d, string clave)
        {
            object v;
            return d.TryGetValue(clave, out v) ? IdSeguro(v as string) : "";
        }

        // ------------------------------------------------------------ preferencias

        // Lee una preferencia de sí o no. Si falta o tiene otro tipo de valor, devuelve porDefecto.
        public bool Opcion(string clave, bool porDefecto)
        {
            object v;
            return config.TryGetValue(clave, out v) && v is bool ? (bool)v : porDefecto;
        }

        // Lee una preferencia numérica, como la altura de la pestaña lateral. Si falta o no es un número,
        // devuelve porDefecto.
        public double Valor(string clave, double porDefecto)
        {
            object v;
            if (!config.TryGetValue(clave, out v) || v == null) return porDefecto;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }
            catch (Exception) { return porDefecto; }
        }

        // Cambia una preferencia y la guarda en el momento. scripts/hook.mjs lee este mismo archivo, así que
        // el cambio también le llega.
        public void Guardar(string clave, object valor)
        {
            config[clave] = valor;
            File.WriteAllText(configuracion, json.Serialize(config), Utf8);
        }

        // ------------------------------------------------------------ señal de vida

        // Escribe su número de proceso cada pocos segundos. Por la fecha de este archivo, el hook sabe si la
        // criatura sigue abierta o tiene que despertarla.
        public void Latir() { File.WriteAllText(pid, Process.GetCurrentProcess().Id.ToString(), Utf8); }

        // Quita esa señal al cerrar la criatura.
        public void Apagar() { File.Delete(pid); }

        // ------------------------------------------------------------ eventos

        // Lo último que pasó antes de abrir la criatura, para saber qué sesiones siguen vivas.
        public List<Evento> LeerHistoria()
        {
            List<Evento> todos = LeerNuevos();
            return todos.Skip(Math.Max(0, todos.Count - HISTORIA)).ToList();
        }

        // Devuelve los eventos añadidos al registro desde la última lectura. La ventana principal lo llama
        // varias veces por segundo.
        public List<Evento> LeerNuevos()
        {
            List<Evento> salida = new List<Evento>();
            FileInfo archivo = new FileInfo(eventos);
            if (!archivo.Exists) return salida;
            // Si el archivo encogió es que el hook lo vació, y se empieza otra vez desde el principio. Si
            // mide lo mismo, no hay nada nuevo.
            if (archivo.Length < leido) { leido = 0; resto = ""; }
            if (archivo.Length == leido) return salida;

            // Abre el registro sin bloquearlo, para que los hooks puedan seguir escribiendo, y lee solo la
            // parte nueva.
            using (FileStream f = new FileStream(eventos, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                f.Seek(leido, SeekOrigin.Begin);
                byte[] datos = new byte[f.Length - leido];
                int n = f.Read(datos, 0, datos.Length);
                // Solo hasta el último salto de línea: así nunca se parte un carácter ni un evento.
                int corte = Array.LastIndexOf(datos, (byte)'\n', Math.Max(0, n - 1), n) + 1;
                leido += corte;
                resto = Utf8.GetString(datos, 0, corte);
            }

            // Convierte cada línea en un evento. Salta las vacías y las que no se entienden.
            foreach (string linea in resto.Split('\n'))
            {
                if (linea.Trim() == "") continue;
                Evento e = Interpretar(linea);
                if (e != null) salida.Add(e);
            }
            return salida;
        }

        // Convierte una línea del registro en un Evento, o devuelve null si no es JSON válido o su fecha es
        // imposible: una línea dañada no debe estropear las demás. Las claves cortas son las que escribe
        // scripts/hook.mjs, y cada valor se limpia antes de usarlo.
        Evento Interpretar(string linea)
        {
            Dictionary<string, object> d;
            try { d = json.Deserialize<Dictionary<string, object>>(linea); }
            catch (Exception) { return null; }
            if (d == null) return null;
            long t = Numero(d, "t");
            if (t < 0 || t > Ahora() + MILISEGUNDOS_DIA) return null;
            return new Evento
            {
                Hora = Epoca.AddMilliseconds(t).ToLocalTime(),
                Tipo = Limpio(Texto(d, "e"), 40),
                Sesion = IdSeguro(Texto(d, "s")),
                Proyecto = Limpio(Texto(d, "p"), 1024),
                Categoria = Limpio(Texto(d, "c"), 40),
                Archivo = Limpio(Texto(d, "f"), 1024),
                Detalle = Limpio(Texto(d, "d"), 200),
                Linea = (int)Numero(d, "l"),
                Lineas = (int)Numero(d, "n"),
                Agente = IdDeAyudante(d, "a"),
                Oficio = Limpio(Texto(d, "g"), 80),
                Creado = IdDeAyudante(d, "de"),
                Acabado = Numero(d, "fin") == 1,
            };
        }

        // ------------------------------------------------------------ ideas

        // Guarda una idea recién escrita. para es la conversación que la recibirá, vacío si es para más
        // tarde. El id empieza por la hora, y así los archivos quedan ordenados.
        public void NuevaIdea(string texto, string para, string proyecto)
        {
            long t = Ahora();
            string id = t + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            Escribir(id, texto, para, proyecto, t);
        }

        // Crea el archivo de una idea en la carpeta de pendientes, que es donde la buscan los hooks.
        void Escribir(string id, string texto, string para, string proyecto, long creada)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["id"] = id;
            d["texto"] = texto;
            d["para"] = para;
            d["proyecto"] = proyecto;
            d["creada"] = creada;
            // Se escribe aparte y se renombra: un hook nunca ve el archivo a medias.
            string temporal = Path.Combine(pendientes, id + ".tmp");
            string final = Path.Combine(pendientes, id + ".json");
            File.WriteAllText(temporal, json.Serialize(d), Utf8);
            File.Delete(final);
            File.Move(temporal, final);
        }

        // Manda a una conversación una idea que estaba guardada. Conserva su id para sustituir el archivo
        // anterior en vez de duplicarla.
        public void Reenviar(Idea idea, string para) { Escribir(idea.Id, idea.Texto, para, idea.Proyecto, idea.Creada); }

        // Borra el archivo de una idea.
        public void Quitar(Idea idea) { File.Delete(idea.Ruta); }

        // Pasa una idea a la carpeta de entregadas. Se usa al abrirla en una conversación nueva, porque por
        // ese camino no la recoge ningún hook.
        public void MarcarEntregada(Idea idea)
        {
            string destino = Path.Combine(entregadas, Path.GetFileName(idea.Ruta));
            if (File.Exists(idea.Ruta) && !File.Exists(destino)) File.Move(idea.Ruta, destino);
        }

        // Junta las ideas pendientes y las entregadas, primero las más nuevas, hasta el máximo pedido.
        public List<Idea> ListarIdeas(int maximo)
        {
            return LeerIdeas(pendientes, maximo).Concat(LeerIdeas(entregadas, maximo))
                .OrderByDescending(i => i.Creada).Take(maximo).ToList();
        }

        // Cuenta las ideas sin entregar, para los puntos de la pestaña lateral.
        public int CuantasPendientes() { return Directory.GetFiles(pendientes, "*.json").Length; }

        // Lee las ideas de una carpeta, primero las más nuevas. Salta los archivos que no se entienden.
        IEnumerable<Idea> LeerIdeas(string carpeta, int maximo)
        {
            foreach (string ruta in Directory.GetFiles(carpeta, "*.json").OrderByDescending(r => r).Take(maximo))
            {
                Dictionary<string, object> d = LeerJson(ruta);
                if (d == null) continue;
                // La situación no está escrita en el archivo: sale de la carpeta donde está y de si tiene
                // destino.
                string para = Limpio(Texto(d, "para"), 100);
                yield return new Idea
                {
                    // El id sale del nombre del archivo y no de su contenido, que podría estar manipulado para
                    // que al reenviarla se escribiera fuera de esta carpeta.
                    Id = Path.GetFileNameWithoutExtension(ruta),
                    Texto = Limpio(Texto(d, "texto"), MAX_IDEA),
                    Para = para,
                    Proyecto = Limpio(Texto(d, "proyecto"), 1024),
                    Creada = Numero(d, "creada"),
                    Ruta = ruta,
                    Estado = carpeta == entregadas ? EstadoIdea.Entregada
                        : para == "" ? EstadoIdea.Guardada : EstadoIdea.Esperando,
                };
            }
        }

        // ¿Hay un hook a la escucha que pueda despertar a esta sesión ahora mismo? Mira si sigue vivo el
        // proceso de Node que apuntó su número en el archivo .turno.
        public bool PuedeDespertar(string sesion)
        {
            try
            {
                string marca = File.ReadAllText(Path.Combine(Casa, "sesiones", sesion + ".turno"), Utf8);
                using (Process p = Process.GetProcessById(int.Parse(marca.Split('-')[0], CultureInfo.InvariantCulture)))
                    return p.ProcessName.StartsWith("node", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        // ------------------------------------------------------------ VS Code

        // ¿Está esta ruta dentro de un proyecto abierto en VS Code? Cada ventana de VS Code con la extensión
        // deja aquí las carpetas que tiene abiertas.
        public bool AbiertoEnCode(string ruta)
        {
            foreach (string archivo in Directory.GetFiles(Path.Combine(Casa, "vscode"), "*.json"))
            {
                // La extensión renueva su archivo cada diez segundos: si lleva más de treinta sin hacerlo,
                // esa ventana ya no cuenta.
                if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(archivo)).TotalSeconds > 30) continue;
                Dictionary<string, object> d = LeerJson(archivo);
                object carpetas;
                if (d == null || !d.TryGetValue("carpetas", out carpetas) || !(carpetas is IEnumerable)) continue;
                foreach (object c in (IEnumerable)carpetas)
                    if (Dentro(ruta, Convert.ToString(c))) return true;
            }
            return false;
        }

        // ¿Está esta ruta dentro de esa carpeta? Las compara con la barra final puesta, para no confundir la
        // carpeta «web» con «web-vieja».
        public static bool Dentro(string ruta, string carpeta)
        {
            if (string.IsNullOrEmpty(ruta) || string.IsNullOrEmpty(carpeta)) return false;
            string raiz = carpeta.Replace('/', '\\').TrimEnd('\\') + "\\";
            return (ruta.Replace('/', '\\') + "\\").StartsWith(raiz, StringComparison.OrdinalIgnoreCase);
        }

        // ¿Está instalada la extensión de Criatura para VS Code? Si no lo está, el menú ofrece conectarla.
        public bool ExtensionInstalada()
        {
            string carpeta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".vscode", "extensions");
            return Directory.Exists(carpeta) && Directory.GetDirectories(carpeta, "criatura.criatura-vscode-*").Length > 0;
        }
    }
}
