// Lo que la criatura necesita saber de Windows: dónde está VS Code para posarse encima,
// si hay un juego a pantalla completa y cómo abrir archivos y enlaces.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace CriaturaApp
{
    // Reúne en un solo sitio las llamadas a Windows que WPF no ofrece.
    public static class Ventanas
    {
        // Un rectángulo de la pantalla en píxeles: izquierda, arriba, derecha y abajo. El orden de los
        // campos es el que exige Windows, y lo mismo pasa en las dos estructuras siguientes.
        [StructLayout(LayoutKind.Sequential)]
        public struct Rectangulo { public int Izq, Arr, Der, Aba; }
        // Un punto de la pantalla en píxeles.
        [StructLayout(LayoutKind.Sequential)]
        public struct Punto { public int X, Y; }
        // Lo que Windows cuenta de un monitor: su superficie completa y la zona de trabajo, que no incluye
        // la barra de tareas.
        [StructLayout(LayoutKind.Sequential)]
        struct InfoMonitor { public int Tamano; public Rectangulo Monitor, Trabajo; public int Opciones; }

        // La función que Windows llama con cada ventana al recorrerlas. Si devuelve true, sigue con la
        // siguiente.
        delegate bool PorVentana(IntPtr ventana, IntPtr dato);
        // Para recorrer las ventanas y saber de cada una si se ve, si está minimizada o maximizada, dónde
        // está, de qué programa es, su título y su clase.
        [DllImport("user32.dll")] static extern bool EnumWindows(PorVentana f, IntPtr dato);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr v);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr v);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr v);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr v, out Rectangulo r);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr v, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr v, StringBuilder t, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr v, StringBuilder t, int n);
        // Para saber qué ventana está activa o debajo de un punto, a qué ventana principal pertenece, en qué
        // monitor está y dónde queda el ratón.
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Punto p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr v, uint tipo);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr v, uint opciones);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref InfoMonitor i);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Punto p);
        // Para mover ventanas, cambiar su estilo y registrar el atajo de teclado.
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr v, IntPtr tras, int x, int y, int w, int h, uint o);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr v, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr v, int i, int valor);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr v, int id, uint mod, uint tecla);
        // Da el borde visible de una ventana, sin el margen transparente que Windows le añade alrededor.
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr v, int a, out Rectangulo r, int n);

        // Los números que esperan esas llamadas, con nombre: quedar siempre encima, qué no debe cambiar al
        // mover una ventana y los estilos que evitan el foco y Alt+Tab.
        static readonly IntPtr SIEMPRE_ENCIMA = new IntPtr(-1);
        const uint SIN_TAMANO = 0x1, SIN_MOVER = 0x2, SIN_ORDEN = 0x4, SIN_ACTIVAR = 0x10;
        const int ESTILO_EX = -20, SIN_FOCO = 0x08000000, HERRAMIENTA = 0x80;
        // El mensaje que manda Windows cuando se pulsa el atajo.
        public const int MENSAJE_ATAJO = 0x0312;

        // Cuántos píxeles reales ocupa una unidad de WPF: 1 con la pantalla al 100 %, 1,5 al 150 %.
        public static double Escala = 1;

        // Averigua esa escala a partir de algo que ya está en pantalla. Hace falta porque Windows mide en
        // píxeles y WPF en sus propias unidades.
        public static void MedirEscala(Visual v)
        {
            PresentationSource origen = PresentationSource.FromVisual(v);
            if (origen != null && origen.CompositionTarget != null) Escala = origen.CompositionTarget.TransformToDevice.M11;
        }

        // El identificador con el que Windows conoce a una ventana de WPF.
        static IntPtr Mango(Window v) { return new WindowInteropHelper(v).Handle; }

        // La criatura no roba el foco ni aparece en Alt+Tab.
        public static void SinFoco(Window v)
        {
            IntPtr m = Mango(v);
            SetWindowLong(m, ESTILO_EX, GetWindowLong(m, ESTILO_EX) | SIN_FOCO | HERRAMIENTA);
        }

        // Solo la quita de Alt+Tab. La usa el panel, que sí necesita el foco para poder escribir en él.
        public static void SinAltTab(Window v)
        {
            IntPtr m = Mango(v);
            SetWindowLong(m, ESTILO_EX, GetWindowLong(m, ESTILO_EX) | HERRAMIENTA);
        }

        // Lleva la ventana a un punto dado en unidades de WPF, sin cambiar su tamaño, su orden ni activarla.
        public static void Mover(Window v, double x, double y)
        {
            SetWindowPos(Mango(v), IntPtr.Zero, (int)Math.Round(x * Escala), (int)Math.Round(y * Escala), 0, 0,
                SIN_TAMANO | SIN_ORDEN | SIN_ACTIVAR);
        }

        // Vuelve a poner la ventana por delante de las demás, sin moverla ni activarla.
        public static void Encima(Window v)
        {
            SetWindowPos(Mango(v), SIEMPRE_ENCIMA, 0, 0, 0, 0, SIN_TAMANO | SIN_MOVER | SIN_ACTIVAR);
        }

        // Posición del ratón en la pantalla, en unidades de WPF.
        public static Point Raton()
        {
            Punto p;
            GetCursorPos(out p);
            return new Point(p.X / Escala, p.Y / Escala);
        }

        // Registra Ctrl + Alt + C, que funciona desde cualquier programa. Devuelve false si Windows no lo
        // permite, por ejemplo porque otro programa ya lo usa.
        public static bool RegistrarAtajo(Window v) { return RegisterHotKey(Mango(v), 1, 0x1 | 0x2 | 0x4000, 0x43); }

        // Rectángulo de una ventana tal como se ve. Si Windows no da el borde visible, usa el que incluye
        // los márgenes.
        static bool Marco(IntPtr v, out Rectangulo r)
        {
            return DwmGetWindowAttribute(v, 9, out r, Marshal.SizeOf(typeof(Rectangulo))) == 0 || GetWindowRect(v, out r);
        }

        // Un juego o un vídeo a pantalla completa: la criatura se aparta.
        public static bool PantallaCompleta()
        {
            // Una ventana maximizada no cuenta. Tampoco el escritorio ni pantallas propias de Windows como
            // el menú Inicio o la vista de tareas, que pueden ocuparlo todo.
            IntPtr v = GetForegroundWindow();
            if (v == IntPtr.Zero || IsZoomed(v)) return false;
            StringBuilder clase = new StringBuilder(64);
            GetClassName(v, clase, 64);
            string c = clase.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "XamlExplorerHostIslandWindow" || c == "Windows.UI.Core.CoreWindow") return false;

            // Es pantalla completa si la ventana activa cubre su monitor entero, incluida la barra de
            // tareas.
            Rectangulo r;
            InfoMonitor m = new InfoMonitor();
            m.Tamano = Marshal.SizeOf(typeof(InfoMonitor));
            if (!GetWindowRect(v, out r) || !GetMonitorInfo(MonitorFromWindow(v, 2), ref m)) return false;
            return r.Izq <= m.Monitor.Izq && r.Arr <= m.Monitor.Arr && r.Der >= m.Monitor.Der && r.Aba >= m.Monitor.Aba;
        }

        // Rectángulo de la ventana de VS Code (en unidades de WPF) si su borde superior está a la vista.
        public static Rect BuscarCode(string proyecto)
        {
            Rect mejor = Rect.Empty;
            bool esDelProyecto = false;
            // Recorre las ventanas y se queda con la del proyecto actual o, si no la encuentra, con la
            // primera de VS Code que sirva.
            EnumWindows(delegate(IntPtr v, IntPtr dato)
            {
                // Descarta las que no se ven y las que no son de VS Code.
                if (!IsWindowVisible(v) || IsIconic(v)) return true;
                StringBuilder t = new StringBuilder(400);
                GetWindowText(v, t, 400);
                string titulo = t.ToString();
                if (titulo.IndexOf("Visual Studio Code", StringComparison.Ordinal) < 0 || !EsCode(v)) return true;

                // Si ya había una elegida, solo la cambia cuando esta es la del proyecto y la otra no.
                // Además tiene que verse su borde superior, que es donde se posa la criatura.
                bool suyo = proyecto != "" && titulo.IndexOf(proyecto, StringComparison.OrdinalIgnoreCase) >= 0;
                if (!mejor.IsEmpty && (esDelProyecto || !suyo)) return true;
                Rectangulo r;
                if (!Marco(v, out r) || !BordeALaVista(v, r)) return true;
                mejor = new Rect(r.Izq / Escala, r.Arr / Escala, (r.Der - r.Izq) / Escala, (r.Aba - r.Arr) / Escala);
                esDelProyecto = suyo;
                return true;
            }, IntPtr.Zero);
            return mejor;
        }

        // Comprueba que la ventana es del programa Code. El título no basta: una página web también puede
        // llevar «Visual Studio Code» en el suyo.
        static bool EsCode(IntPtr v)
        {
            uint pid;
            GetWindowThreadProcessId(v, out pid);
            try { using (Process p = Process.GetProcessById((int)pid)) return p.ProcessName.StartsWith("Code", StringComparison.Ordinal); }
            catch (Exception) { return false; }
        }

        // Mira tres puntos del borde superior para saber si otra ventana lo tapa. Basta con que se vean dos.
        static bool BordeALaVista(IntPtr v, Rectangulo r)
        {
            int visibles = 0;
            for (int i = 1; i <= 3; i++)
            {
                Punto p = new Punto { X = r.Izq + (r.Der - r.Izq) * i / 4, Y = r.Arr + 8 };
                if (GetAncestor(WindowFromPoint(p), 2) == v) visibles++;
            }
            return visibles >= 2;
        }

        // ------------------------------------------------------------ abrir cosas

        // ¿Hay en este equipo un programa que abra este tipo de enlaces? Así el panel solo ofrece los
        // destinos que funcionan.
        public static bool ExisteEnlace(string protocolo)
        {
            using (RegistryKey k = Registry.ClassesRoot.OpenSubKey(protocolo + @"\shell\open\command")) return k != null;
        }

        // Los únicos esquemas que usa el plugin. Aunque algún día un error pasara aquí un
        // texto manipulado, nunca podría lanzar otro programa ni abrir un archivo del disco.
        static readonly string[] EsquemasSeguros = { "vscode:", "claude-cli:" };

        // Devuelve true si el enlace empieza por uno de esos esquemas y no lleva caracteres de control.
        static bool EnlaceSeguro(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            foreach (char c in url) if (c < 0x20) return false; // sin saltos de línea ni caracteres de control
            foreach (string e in EsquemasSeguros) if (url.StartsWith(e, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // Abre un enlace con el programa que le corresponde. Si no es seguro, no hace nada.
        public static void AbrirEnlace(string url)
        {
            if (EnlaceSeguro(url)) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        // Averigua dónde está VS Code mirando la orden con la que Windows abre sus enlaces. Devuelve null si
        // no lo encuentra.
        static string RutaCode()
        {
            using (RegistryKey k = Registry.ClassesRoot.OpenSubKey(@"vscode\shell\open\command"))
            {
                return Programa(k == null ? null : k.GetValue(null) as string);
            }
        }

        // Saca de una orden de Windows el programa que va entre comillas al principio. Devuelve null si no lo
        // hay o si las comillas no se cierran.
        static string Programa(string orden)
        {
            if (orden == null || !orden.StartsWith("\"", StringComparison.Ordinal)) return null;
            int fin = orden.IndexOf('"', 1);
            return fin < 2 ? null : orden.Substring(1, fin - 1);
        }

        // Pone una ruta entre comillas para que los espacios no la partan. Antes le quita las comillas y la
        // barra final, que romperían la orden.
        static string Entrecomillar(string ruta) { return "\"" + ruta.Replace("\"", "").TrimEnd('\\') + "\""; }

        // Las rutas vienen del canal (~/.criatura), que se trata como no fiable: cualquier
        // programa local podría escribir ahí. Solo se acepta una ruta que empiece por una letra de
        // unidad, como «C:\», y sin caracteres de control. Así quedan fuera las direcciones de otros
        // equipos, se escriban como se escriban, y no se cuelan argumentos a VS Code.
        static bool RutaLocal(string ruta)
        {
            if (string.IsNullOrEmpty(ruta) || ruta.Length < 3 || ruta.Length > 1024) return false;
            foreach (char c in ruta) if (c < 0x20) return false;
            char unidad = char.ToUpperInvariant(ruta[0]);
            return unidad >= 'A' && unidad <= 'Z' && ruta[1] == ':' && (ruta[2] == '\\' || ruta[2] == '/');
        }

        // Abre en VS Code el proyecto y el archivo, en la línea indicada. Devuelve false solo si no
        // encuentra VS Code.
        public static bool AbrirEnCode(string proyecto, string archivo, int linea)
        {
            string exe = RutaCode();
            if (exe == null) return false;
            // Reúne las rutas que pasan el control. --goto es la opción de VS Code para ir a una línea
            // concreta.
            List<string> partes = new List<string>();
            if (RutaLocal(proyecto)) partes.Add(Entrecomillar(proyecto));
            if (RutaLocal(archivo))
            {
                partes.Add("--goto");
                partes.Add(Entrecomillar(archivo + ":" + Math.Max(1, linea)));
            }
            if (partes.Count == 0) return true; // VS Code existe, pero no hay ruta válida que abrir
            // Lanza el programa directamente, sin pasar por una consola que pudiera interpretar la ruta como
            // una orden.
            Process.Start(new ProcessStartInfo(exe, string.Join(" ", partes.ToArray())) { UseShellExecute = false });
            return true;
        }
    }
}
