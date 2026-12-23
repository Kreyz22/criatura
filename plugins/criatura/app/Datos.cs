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
    public static class Textos
    {
        static readonly bool espanol = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es";
        public static string Di(string es, string en) { return espanol ? es : en; }
    }

    // Una línea de eventos.jsonl. La escribe scripts/hook.mjs.
    public class Evento
    {
        public DateTime Hora;
        public string Tipo = "", Sesion = "", Proyecto = "", Categoria = "", Archivo = "", Detalle = "";
        public int Linea, Lineas;

        // Solo si interviene un ayudante (subagente) de Claude.
        public string Agente = "";     // quién lo hizo; vacío si fue la conversación principal
        public string Oficio = "";     // qué tipo de ayudante es, o cuál se pide
        public string Creado = "";     // el ayudante que nació de este encargo
        public bool Acabado;           // el encargo ya volvió hecho
        public string Quien = "";      // su nombre en pantalla

        public string NombreArchivo { get { return Archivo == "" ? "" : Path.GetFileName(Archivo); } }
    }

    public enum EstadoSesion { EnPausa, Trabaja, PidePermiso }

    public class Sesion
    {
        public string Id = "", Proyecto = "";
        public EstadoSesion Estado, EstadoPrevio;
        public string PermisoDe = "";  // qué ayudante espera el permiso; vacío si es la conversación
        public DateTime Ultimo;

        public string Nombre
        {
            get
            {
                string n = Path.GetFileName(Proyecto.TrimEnd('\\', '/'));
                return n == "" ? "Claude" : n;
            }
        }
    }

    public enum EstadoIdea { Esperando, Entregada, Guardada }

    public class Idea
    {
        public string Id = "", Texto = "", Para = "", Proyecto = "", Ruta = "";
        public long Creada;
        public EstadoIdea Estado;
    }

    public class Almacen
    {
        public static readonly string Casa = Environment.GetEnvironmentVariable("CRIATURA_DIR")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".criatura");

        static readonly DateTime Epoca = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        const int HISTORIA = 300;
        public const int MAX_IDEA = 20000; // el mismo límite que scripts/hook.mjs

        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        readonly string eventos = Path.Combine(Casa, "eventos.jsonl");
        readonly string pendientes = Path.Combine(Casa, "ideas", "pendientes");
        readonly string entregadas = Path.Combine(Casa, "ideas", "entregadas");
        readonly string configuracion = Path.Combine(Casa, "config.json");
        readonly string pid = Path.Combine(Casa, "criatura.pid");
        Dictionary<string, object> config = new Dictionary<string, object>();
        long leido;
        string resto = "";

        public Almacen()
        {
            Directory.CreateDirectory(pendientes);
            Directory.CreateDirectory(entregadas);
            Directory.CreateDirectory(Path.Combine(Casa, "vscode"));
            config = LeerJson(configuracion) ?? config;
        }

        public static void AnotarError(Exception error)
        {
            try
            {
                File.AppendAllText(Path.Combine(Casa, "errores.log"),
                    DateTime.Now.ToString("o") + " app " + error + Environment.NewLine, Utf8);
            }
            catch (IOException) { }
        }

        static long Ahora() { return (long)(DateTime.UtcNow - Epoca).TotalMilliseconds; }

        Dictionary<string, object> LeerJson(string ruta)
        {
            try { return json.Deserialize<Dictionary<string, object>>(File.ReadAllText(ruta, Utf8)); }
            catch (Exception) { return null; }
        }

        static string Texto(Dictionary<string, object> d, string clave)
        {
            object v;
            return d.TryGetValue(clave, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
        }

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

        static readonly System.Text.RegularExpressions.Regex soloId =
            new System.Text.RegularExpressions.Regex("^[A-Za-z0-9_-]{1,100}$");
        // El id de sesión se usa para componer rutas (.turno): si no es un id limpio, fuera.
        static string IdSeguro(string s) { return s != null && soloId.IsMatch(s) ? s : ""; }

        // Las versiones anteriores anotaban aquí un simple 1: eso no es un id.
        static string IdDeAyudante(Dictionary<string, object> d, string clave)
        {
            object v;
            return d.TryGetValue(clave, out v) ? IdSeguro(v as string) : "";
        }

        // ------------------------------------------------------------ preferencias

        public bool Opcion(string clave, bool porDefecto)
        {
            object v;
            return config.TryGetValue(clave, out v) && v is bool ? (bool)v : porDefecto;
        }

        public double Valor(string clave, double porDefecto)
        {
            object v;
            if (!config.TryGetValue(clave, out v) || v == null) return porDefecto;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); }
            catch (Exception) { return porDefecto; }
        }

        public void Guardar(string clave, object valor)
        {
            config[clave] = valor;
            File.WriteAllText(configuracion, json.Serialize(config), Utf8);
        }

        // ------------------------------------------------------------ señal de vida

        public void Latir() { File.WriteAllText(pid, Process.GetCurrentProcess().Id.ToString(), Utf8); }

        public void Apagar() { File.Delete(pid); }

        // ------------------------------------------------------------ eventos

        // Lo último que pasó antes de abrir la criatura, para saber qué sesiones siguen vivas.
        public List<Evento> LeerHistoria()
        {
            List<Evento> todos = LeerNuevos();
            return todos.Skip(Math.Max(0, todos.Count - HISTORIA)).ToList();
        }

        public List<Evento> LeerNuevos()
        {
            List<Evento> salida = new List<Evento>();
            FileInfo archivo = new FileInfo(eventos);
            if (!archivo.Exists) return salida;
            if (archivo.Length < leido) { leido = 0; resto = ""; }
            if (archivo.Length == leido) return salida;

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

            foreach (string linea in resto.Split('\n'))
            {
                if (linea.Trim() == "") continue;
                Evento e = Interpretar(linea);
                if (e != null) salida.Add(e);
            }
            return salida;
        }

        Evento Interpretar(string linea)
        {
            Dictionary<string, object> d;
            try { d = json.Deserialize<Dictionary<string, object>>(linea); }
            catch (Exception) { return null; }
            if (d == null) return null;
            return new Evento
            {
                Hora = Epoca.AddMilliseconds(Numero(d, "t")).ToLocalTime(),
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

        public void NuevaIdea(string texto, string para, string proyecto)
        {
            long t = Ahora();
            string id = t + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            Escribir(id, texto, para, proyecto, t);
        }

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

        public void Reenviar(Idea idea, string para) { Escribir(idea.Id, idea.Texto, para, idea.Proyecto, idea.Creada); }

        public void Quitar(Idea idea) { File.Delete(idea.Ruta); }

        public void MarcarEntregada(Idea idea)
        {
            string destino = Path.Combine(entregadas, Path.GetFileName(idea.Ruta));
            if (File.Exists(idea.Ruta) && !File.Exists(destino)) File.Move(idea.Ruta, destino);
        }

        public List<Idea> ListarIdeas(int maximo)
        {
            return LeerIdeas(pendientes, maximo).Concat(LeerIdeas(entregadas, maximo))
                .OrderByDescending(i => i.Creada).Take(maximo).ToList();
        }

        public int CuantasPendientes() { return Directory.GetFiles(pendientes, "*.json").Length; }

        IEnumerable<Idea> LeerIdeas(string carpeta, int maximo)
        {
            foreach (string ruta in Directory.GetFiles(carpeta, "*.json").OrderByDescending(r => r).Take(maximo))
            {
                Dictionary<string, object> d = LeerJson(ruta);
                if (d == null) continue;
                string para = Limpio(Texto(d, "para"), 100);
                yield return new Idea
                {
                    Id = Limpio(Texto(d, "id"), 100),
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

        // ¿Hay un hook a la escucha que pueda despertar a esta sesión ahora mismo?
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

        // Cada ventana de VS Code con la extensión deja aquí las carpetas que tiene abiertas.
        public bool AbiertoEnCode(string ruta)
        {
            foreach (string archivo in Directory.GetFiles(Path.Combine(Casa, "vscode"), "*.json"))
            {
                if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(archivo)).TotalSeconds > 30) continue;
                Dictionary<string, object> d = LeerJson(archivo);
                object carpetas;
                if (d == null || !d.TryGetValue("carpetas", out carpetas) || !(carpetas is IEnumerable)) continue;
                foreach (object c in (IEnumerable)carpetas)
                {
                    string carpeta = Convert.ToString(c).TrimEnd('\\', '/') + "\\";
                    if ((ruta.Replace('/', '\\') + "\\").StartsWith(carpeta, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            return false;
        }

        public bool ExtensionInstalada()
        {
            string carpeta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".vscode", "extensions");
            return Directory.Exists(carpeta) && Directory.GetDirectories(carpeta, "criatura.criatura-vscode-*").Length > 0;
        }
    }
}
