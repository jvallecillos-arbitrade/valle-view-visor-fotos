using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace VisorFotos
{
    // Registro de arranques, cierres y errores en %APPDATA%\ValleView\registro.txt.
    // Lo comparten la ventana normal y el proceso de recortes; cada línea dice de cuál es.
    static class Log
    {
        const long MaxBytes = 512 * 1024;
        static readonly object gate = new object();
        static string role = "visor";
        static int lastShown;

        public static string FilePath
        {
            get { return Path.Combine(DataRoot, "ValleView", "registro.txt"); }
        }

        // %APPDATA% (Roaming). GetFolderPath devuelve "" si la carpeta no existe o no se alcanza en ese momento
        // (AppData redirigida a la red al iniciar sesión, por ejemplo), y entonces la configuración y el registro
        // se buscaban con una ruta relativa, en la carpeta de instalación: el proceso de recortes arrancado con
        // Windows usaba los valores por defecto y no apuntaba nada. Se prueba también la variable de entorno y
        // la ruta habitual del perfil, y nunca se devuelve una ruta relativa.
        public static string DataRoot
        {
            get
            {
                string first = null;
                foreach (var c in DataRootCandidates())
                {
                    if (string.IsNullOrEmpty(c) || !Path.IsPathRooted(c)) continue;
                    if (first == null) first = c;
                    try { if (Directory.Exists(c)) return c; } catch { }
                }
                return first ?? Path.Combine(Path.GetTempPath(), "ValleView");
            }
        }

        static IEnumerable<string> DataRootCandidates()
        {
            string s = null;
            try { s = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); } catch { }
            yield return s;
            try { s = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify); } catch { s = null; }
            yield return s;
            yield return Environment.GetEnvironmentVariable("APPDATA");
            string profile = Environment.GetEnvironmentVariable("USERPROFILE");
            yield return string.IsNullOrEmpty(profile) ? null : Path.Combine(profile, "AppData", "Roaming");
        }

        // para el registro: de dónde salen las carpetas, por si vuelve a fallar en otro equipo
        static string DataRootReport()
        {
            string known = "";
            try { known = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); } catch { }
            string used = DataRoot;
            if (string.Equals(known, used, StringComparison.OrdinalIgnoreCase)) return "";
            return " Carpeta de datos: " + used + " (Windows devolvió «" + known + "»).";
        }

        static string OldPath { get { return Path.Combine(Path.GetDirectoryName(FilePath), "registro.anterior.txt"); } }

        // se llama al principio de Main: anota el arranque y pone los manejadores de errores
        public static void Start(string who, string[] args)
        {
            role = who;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Unhandled(e.Exception, false);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Unhandled(e.ExceptionObject as Exception, e.IsTerminating);
            Application.ApplicationExit += (s, e) => Info("Se cierra.");
            string exe = "";
            try { exe = Application.ExecutablePath; } catch { }
            Info("Arranca " + Installer.AppName + " " + Version + " (" + exe + ")" +
                 (args.Length > 0 ? " con «" + string.Join(" ", args) + "»" : "") +
                 ". Windows encendido hace " + (unchecked((uint)Environment.TickCount) / 1000) + " s." + DataRootReport());
        }

        public static string Version
        {
            get
            {
                var v = typeof(Log).Assembly.GetName().Version;
                return v.Major + "." + v.Minor + "." + v.Build;
            }
        }

        public static void Info(string msg) { Write("INFO ", msg); }
        public static void Warn(string msg) { Write("AVISO", msg); }

        public static void Error(string where, Exception ex)
        {
            Write("ERROR", where + (ex != null ? ": " + ex.GetType().Name + ": " + ex.Message + Environment.NewLine + ex.StackTrace : ""));
        }

        static void Unhandled(Exception ex, bool terminating)
        {
            Error(terminating ? "Error grave, la app se cierra" : "Error no controlado", ex);
            if (terminating || role != "visor" || ex == null) return;
            // la ventana normal avisa, como mucho una vez cada 10 s para no encadenar mensajes
            if (unchecked(Environment.TickCount - lastShown) < 10000 && lastShown != 0) return;
            lastShown = Environment.TickCount;
            try
            {
                MessageBox.Show("Ha ocurrido un error inesperado:\n" + ex.Message +
                    "\n\nLa app sigue abierta. El detalle está en:\n" + FilePath,
                    Installer.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch { }
        }

        static void Write(string level, string msg)
        {
            try
            {
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + level + "  [" + role + " " +
                              Process.GetCurrentProcess().Id + "]  " + msg + Environment.NewLine;
                byte[] data = Encoding.UTF8.GetBytes(line);
                lock (gate)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    try
                    {
                        var fi = new FileInfo(FilePath);
                        if (fi.Exists && fi.Length > MaxBytes)
                        {
                            if (File.Exists(OldPath)) File.Delete(OldPath);
                            File.Move(FilePath, OldPath);
                        }
                    }
                    catch { } // el otro proceso lo está girando a la vez
                    // los dos procesos pueden escribir a la vez: se reintenta si el archivo está ocupado
                    for (int i = 0; i < 5; i++)
                    {
                        try
                        {
                            using (var fs = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                                fs.Write(data, 0, data.Length);
                            break;
                        }
                        catch (IOException) { Thread.Sleep(15); }
                    }
                }
            }
            catch { } // el registro nunca debe hacer fallar la app
        }

        public static void OpenFile()
        {
            try
            {
                if (!File.Exists(FilePath)) Info("Registro abierto desde el menú.");
                Process.Start("notepad.exe", "\"" + FilePath + "\"");
            }
            catch (Exception ex) { Error("Abrir el registro", ex); }
        }
    }
}
