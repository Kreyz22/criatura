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
    public static class Ventanas
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct Rectangulo { public int Izq, Arr, Der, Aba; }
        [StructLayout(LayoutKind.Sequential)]
        public struct Punto { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        struct InfoMonitor { public int Tamano; public Rectangulo Monitor, Trabajo; public int Opciones; }

        delegate bool PorVentana(IntPtr ventana, IntPtr dato);
        [DllImport("user32.dll")] static extern bool EnumWindows(PorVentana f, IntPtr dato);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr v);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr v);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr v);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr v, out Rectangulo r);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr v, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr v, StringBuilder t, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr v, StringBuilder t, int n);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Punto p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr v, uint tipo);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr v, uint opciones);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref InfoMonitor i);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Punto p);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr v, IntPtr tras, int x, int y, int w, int h, uint o);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr v, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr v, int i, int valor);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr v, int id, uint mod, uint tecla);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr v, int a, out Rectangulo r, int n);

        static readonly IntPtr SIEMPRE_ENCIMA = new IntPtr(-1);
        const uint SIN_TAMANO = 0x1, SIN_MOVER = 0x2, SIN_ORDEN = 0x4, SIN_ACTIVAR = 0x10;
        const int ESTILO_EX = -20, SIN_FOCO = 0x08000000, HERRAMIENTA = 0x80;
        public const int MENSAJE_ATAJO = 0x0312;

        public static double Escala = 1;

        public static void MedirEscala(Visual v)
        {
            PresentationSource origen = PresentationSource.FromVisual(v);
            if (origen != null && origen.CompositionTarget != null) Escala = origen.CompositionTarget.TransformToDevice.M11;
        }

        static IntPtr Mango(Window v) { return new WindowInteropHelper(v).Handle; }

        // La criatura no roba el foco ni aparece en Alt+Tab.
        public static void SinFoco(Window v)
        {
            IntPtr m = Mango(v);
            SetWindowLong(m, ESTILO_EX, GetWindowLong(m, ESTILO_EX) | SIN_FOCO | HERRAMIENTA);
        }

        public static void SinAltTab(Window v)
        {
            IntPtr m = Mango(v);
            SetWindowLong(m, ESTILO_EX, GetWindowLong(m, ESTILO_EX) | HERRAMIENTA);
        }

        public static void Mover(Window v, double x, double y)
        {
            SetWindowPos(Mango(v), IntPtr.Zero, (int)Math.Round(x * Escala), (int)Math.Round(y * Escala), 0, 0,
                SIN_TAMANO | SIN_ORDEN | SIN_ACTIVAR);
        }

        public static void Encima(Window v)
        {
            SetWindowPos(Mango(v), SIEMPRE_ENCIMA, 0, 0, 0, 0, SIN_TAMANO | SIN_MOVER | SIN_ACTIVAR);
        }

        public static Point Raton()
        {
            Punto p;
            GetCursorPos(out p);
            return new Point(p.X / Escala, p.Y / Escala);
        }

        // Ctrl + Alt + C
        public static bool RegistrarAtajo(Window v) { return RegisterHotKey(Mango(v), 1, 0x1 | 0x2 | 0x4000, 0x43); }

        static bool Marco(IntPtr v, out Rectangulo r)
        {
            return DwmGetWindowAttribute(v, 9, out r, Marshal.SizeOf(typeof(Rectangulo))) == 0 || GetWindowRect(v, out r);
        }

        // Un juego o un vídeo a pantalla completa: la criatura se aparta.
        public static bool PantallaCompleta()
        {
            IntPtr v = GetForegroundWindow();
            if (v == IntPtr.Zero || IsZoomed(v)) return false;
            StringBuilder clase = new StringBuilder(64);
            GetClassName(v, clase, 64);
            string c = clase.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "XamlExplorerHostIslandWindow" || c == "Windows.UI.Core.CoreWindow") return false;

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
            EnumWindows(delegate(IntPtr v, IntPtr dato)
            {
                if (!IsWindowVisible(v) || IsIconic(v)) return true;
                StringBuilder t = new StringBuilder(400);
                GetWindowText(v, t, 400);
                string titulo = t.ToString();
                if (titulo.IndexOf("Visual Studio Code", StringComparison.Ordinal) < 0 || !EsCode(v)) return true;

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

        static bool EsCode(IntPtr v)
        {
            uint pid;
            GetWindowThreadProcessId(v, out pid);
            try { using (Process p = Process.GetProcessById((int)pid)) return p.ProcessName.StartsWith("Code", StringComparison.Ordinal); }
            catch (Exception) { return false; }
        }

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

        public static bool ExisteEnlace(string protocolo)
        {
            using (RegistryKey k = Registry.ClassesRoot.OpenSubKey(protocolo + @"\shell\open\command")) return k != null;
        }

        // Los únicos esquemas que usa el plugin. Aunque algún día un error pasara aquí un
        // texto manipulado, nunca podría lanzar otro programa ni abrir un archivo del disco.
        static readonly string[] EsquemasSeguros = { "vscode:", "claude-cli:" };

        static bool EnlaceSeguro(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            foreach (char c in url) if (c < 0x20) return false; // sin saltos de línea ni caracteres de control
            foreach (string e in EsquemasSeguros) if (url.StartsWith(e, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static void AbrirEnlace(string url)
        {
            if (EnlaceSeguro(url)) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        static string RutaCode()
        {
            using (RegistryKey k = Registry.ClassesRoot.OpenSubKey(@"vscode\shell\open\command"))
            {
                string orden = k == null ? null : k.GetValue(null) as string;
                if (orden == null || !orden.StartsWith("\"", StringComparison.Ordinal)) return null;
                return orden.Substring(1, orden.IndexOf('"', 1) - 1);
            }
        }

        static string Entrecomillar(string ruta) { return "\"" + ruta.Replace("\"", "").TrimEnd('\\') + "\""; }

        // Las rutas vienen del canal (~/.criatura), que se trata como no fiable: cualquier
        // programa local podría escribir ahí. Solo se acepta una ruta local absoluta, sin
        // control ni UNC, para no abrir jamás algo remoto ni colar argumentos a VS Code.
        static bool RutaLocal(string ruta)
        {
            if (string.IsNullOrEmpty(ruta) || ruta.Length > 1024) return false;
            foreach (char c in ruta) if (c < 0x20) return false;
            if (ruta.StartsWith("\\\\", StringComparison.Ordinal) || ruta.StartsWith("//", StringComparison.Ordinal)) return false;
            try { return System.IO.Path.IsPathRooted(ruta); } catch (Exception) { return false; }
        }

        public static bool AbrirEnCode(string proyecto, string archivo, int linea)
        {
            string exe = RutaCode();
            if (exe == null) return false;
            List<string> partes = new List<string>();
            if (RutaLocal(proyecto)) partes.Add(Entrecomillar(proyecto));
            if (RutaLocal(archivo))
            {
                partes.Add("--goto");
                partes.Add(Entrecomillar(archivo + ":" + Math.Max(1, linea)));
            }
            if (partes.Count == 0) return true; // VS Code existe, pero no hay ruta válida que abrir
            Process.Start(new ProcessStartInfo(exe, string.Join(" ", partes.ToArray())) { UseShellExecute = false });
            return true;
        }
    }
}
