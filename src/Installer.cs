using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Win32;

namespace VisorFotos
{
    static class Installer
    {
        public const string AppName = "ValleView";
        const string Id = "ValleView";
        // Se mantiene el ProgId del nombre anterior para no perder la asociación si ya era el visor predeterminado
        const string ProgId = "VisorFotos.Imagen";
        const string ExeName = "ValleView.exe";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Id;
        const string CapKey = @"Software\" + Id + @"\Capabilities";
        const string PrintVerb = Id + "Imprimir";

        // Instalación anterior, cuando la app se llamaba «Visor de Fotos»
        const string OldName = "Visor de Fotos", OldId = "VisorFotos", OldExe = "VisorFotos.exe";

        static string ProgramsDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"); } }
        public static string InstallDir { get { return Path.Combine(ProgramsDir, Id); } }
        static string OldInstallDir { get { return Path.Combine(ProgramsDir, OldId); } }
        public static string InstalledExe { get { return Path.Combine(InstallDir, ExeName); } }

        static string StartMenuLinkFor(string name) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), name + ".lnk"); }
        static string DesktopLinkFor(string name) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name + ".lnk"); }
        static string StartMenuLink { get { return StartMenuLinkFor(AppName); } }
        static string DesktopLink { get { return DesktopLinkFor(AppName); } }

        public static bool IsInstalled
        {
            get
            {
                if (!File.Exists(InstalledExe)) return false;
                using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey)) return k != null;
            }
        }

        public static bool RunningInstalled
        {
            get { return string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase); }
        }

        public static bool InstalledIsSameBuild
        {
            get
            {
                try
                {
                    if (!File.Exists(InstalledExe)) return false;
                    using (var sha = SHA256.Create())
                    {
                        var a = sha.ComputeHash(File.ReadAllBytes(Application.ExecutablePath));
                        var b = sha.ComputeHash(File.ReadAllBytes(InstalledExe));
                        return a.SequenceEqual(b);
                    }
                }
                catch { return false; }
            }
        }

        public static void Install()
        {
            Log.Info("Instalando en " + InstallDir + ".");
            Directory.CreateDirectory(InstallDir);
            // los recortes corren en segundo plano con el exe instalado: hay que cerrarlos para poder sustituirlo
            bool firstSnip = !Settings.GetBool("snip.welcomed", false);
            // si se sustituye una versión anterior, la próxima vez que se abra la ventana se enseñan las novedades
            string before = AboutForm.InstalledVersion;
            if (before != "" && before != Log.Version)
            {
                Settings.Set("update.from", before);
                Settings.Set("update.to", Log.Version);
                Settings.Save();
                Log.Info("Actualización de la " + before + " a la " + Log.Version + ".");
            }
            SnipHost.StopRunning();
            if (!RunningInstalled) CopyExe(Application.ExecutablePath, InstalledExe);
            string exe = InstalledExe;
            string open = "\"" + exe + "\" \"%1\"";
            string print = "\"" + exe + "\" /print \"%1\"";
            string icon = "\"" + exe + "\",0";

            using (var cls = Registry.CurrentUser.CreateSubKey(@"Software\Classes"))
            {
                using (var k = cls.CreateSubKey(ProgId))
                {
                    k.SetValue("", "Imagen (" + AppName + ")");
                    k.SetValue("FriendlyTypeName", "Imagen");
                    using (var d = k.CreateSubKey("DefaultIcon")) d.SetValue("", icon);
                    using (var c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", open);
                    using (var s = k.CreateSubKey(@"shell\print")) s.SetValue("", "Imprimir");
                    using (var c = k.CreateSubKey(@"shell\print\command")) c.SetValue("", print);
                }
                using (var k = cls.CreateSubKey(@"Applications\" + ExeName))
                {
                    k.SetValue("FriendlyAppName", AppName);
                    using (var c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", open);
                    using (var st = k.CreateSubKey("SupportedTypes"))
                        foreach (var ext in ImageIO.Extensions) st.SetValue(ext, "");
                }
                foreach (var ext in ImageIO.Extensions)
                    using (var k = cls.CreateSubKey(ext + @"\OpenWithProgids"))
                        k.SetValue(ProgId, new byte[0], RegistryValueKind.None);

                using (var k = cls.CreateSubKey(@"SystemFileAssociations\image\shell\" + PrintVerb))
                {
                    k.SetValue("", "Imprimir con " + AppName);
                    k.SetValue("Icon", icon);
                    using (var c = k.CreateSubKey("command")) c.SetValue("", print);
                }
            }

            using (var k = Registry.CurrentUser.CreateSubKey(CapKey))
            {
                k.SetValue("ApplicationName", AppName);
                k.SetValue("ApplicationDescription", "Ver, anotar e imprimir fotos con recorte, tamaño y posición en el papel.");
                k.SetValue("ApplicationIcon", icon);
                using (var fa = k.CreateSubKey("FileAssociations"))
                    foreach (var ext in ImageIO.Extensions) fa.SetValue(ext, ProgId);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
                k.SetValue(Id, CapKey);

            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("DisplayVersion", Application.ProductVersion);
                k.SetValue("Publisher", AppName);
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + exe + "\" /uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            }

            CreateShortcut(StartMenuLink, exe);
            CreateShortcut(DesktopLink, exe);
            RemoveOldInstall();
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);

            if (SnipHost.ShouldRun)
            {
                SnipHost.SetAutostart(true);
                if (firstSnip) { Settings.SetBool("snip.welcomed", true); Settings.Save(); }
                SnipHost.StartProcess(firstSnip);
            }
            Log.Info("Instalación terminada.");
        }

        // Copia el exe nuevo encima del instalado. Si el instalado está abierto (una ventana de ValleView),
        // Windows no deja sobrescribirlo pero sí cambiarle el nombre: se aparta y se borra en otro arranque.
        static void CopyExe(string src, string dst)
        {
            try { File.Copy(src, dst, true); return; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            string aside = dst + ".anterior-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            File.Move(dst, aside);
            File.Copy(src, dst, true);
            Log.Info("El ValleView instalado estaba abierto: se apartó como " + Path.GetFileName(aside) + " y se copió el nuevo.");
        }

        // borra los exe apartados por CopyExe que ya no estén en uso
        public static void CleanAside()
        {
            try
            {
                if (!Directory.Exists(InstallDir)) return;
                foreach (var f in Directory.GetFiles(InstallDir, ExeName + ".anterior-*"))
                    try { File.Delete(f); } catch { } // sigue abierto: se intentará la próxima vez
            }
            catch { }
        }

        // Quita los accesos directos, el registro y la carpeta de la versión llamada «Visor de Fotos»
        static void RemoveOldInstall()
        {
            RemoveRegistration(OldName, OldId, OldExe, false);
            if (Directory.Exists(OldInstallDir))
            {
                try { Directory.Delete(OldInstallDir, true); }
                catch { DeleteFolderLater(OldInstallDir); }
            }
        }

        static void RemoveRegistration(string name, string id, string exeName, bool progId)
        {
            try { File.Delete(StartMenuLinkFor(name)); } catch { }
            try { File.Delete(DesktopLinkFor(name)); } catch { }
            var cu = Registry.CurrentUser;
            try { cu.DeleteSubKeyTree(@"Software\Classes\Applications\" + exeName, false); } catch { }
            try { cu.DeleteSubKeyTree(@"Software\Classes\SystemFileAssociations\image\shell\" + id + "Imprimir", false); } catch { }
            if (progId)
            {
                try { cu.DeleteSubKeyTree(@"Software\Classes\" + ProgId, false); } catch { }
                foreach (var ext in ImageIO.Extensions)
                {
                    try
                    {
                        using (var k = cu.OpenSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids", true))
                            if (k != null) k.DeleteValue(ProgId, false);
                    }
                    catch { }
                }
            }
            try { cu.DeleteSubKeyTree(@"Software\" + id, false); } catch { }
            try { using (var k = cu.OpenSubKey(@"Software\RegisteredApplications", true)) if (k != null) k.DeleteValue(id, false); } catch { }
            try { cu.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + id, false); } catch { }
        }

        public static void Uninstall()
        {
            Log.Info("Desinstalando.");
            SnipHost.StopRunning();
            SnipHost.SetAutostart(false);
            RemoveRegistration(AppName, Id, ExeName, true);
            RemoveOldInstall();
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            DeleteFolderLater(InstallDir);
        }

        // borrar la carpeta cuando este proceso haya terminado
        static void DeleteFolderLater(string dir)
        {
            try
            {
                var psi = new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + dir + "\"");
                psi.CreateNoWindow = true; psi.UseShellExecute = false; psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch (Exception ex) { Log.Error("Borrar la carpeta " + dir, ex); }
        }

        public static void OpenDefaultApps()
        {
            try { Process.Start("ms-settings:defaultapps?registeredAppUser=" + Id); }
            catch { try { Process.Start("ms-settings:defaultapps"); } catch { } }
        }

        static void CreateShortcut(string lnk, string target)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(target) });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "Ver, anotar e imprimir fotos" });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { target + ",0" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                Marshal.FinalReleaseComObject(sc);
                Marshal.FinalReleaseComObject(shell);
            }
            catch (Exception ex) { Log.Error("Crear el acceso directo " + lnk, ex); }
        }

        [DllImport("shell32.dll")]
        static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);
    }
}
