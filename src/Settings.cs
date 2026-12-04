using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

namespace VisorFotos
{
    static class Settings
    {
        static readonly Dictionary<string, string> values = new Dictionary<string, string>();
        static string FilePath
        {
            get { return Path.Combine(Log.DataRoot, "ValleView", "config.txt"); }
        }
        // Preferencias de cuando la app se llamaba «Visor de Fotos»
        static string OldFilePath
        {
            get { return Path.Combine(Log.DataRoot, "VisorFotos", "config.txt"); }
        }

        // claves cambiadas en este proceso y aún sin guardar (la app de recortes y la ventana normal comparten
        // el archivo). Se vacía al guardar: si se quedaran, este proceso volvería a escribir sus valores viejos
        // encima de lo que el otro guarde después (la lupa o la vista previa volvían a activarse solas).
        static readonly Dictionary<string, string> changed = new Dictionary<string, string>();

        // los dos procesos no leen ni escriben el archivo a la vez
        static Mutex fileLock;

        static bool Lock()
        {
            try
            {
                if (fileLock == null) fileLock = new Mutex(false, @"Local\ValleView.Config");
                return fileLock.WaitOne(3000);
            }
            catch (AbandonedMutexException) { return true; }
            catch (Exception ex) { Log.Error("Bloquear la configuración", ex); return false; }
        }

        static void Unlock()
        {
            try { fileLock.ReleaseMutex(); } catch { }
        }

        public static void Load()
        {
            bool locked = Lock();
            try { LoadUnlocked(); }
            finally { if (locked) Unlock(); }
        }

        // false si el archivo existe pero no se ha podido leer (entonces no se toca lo que ya había en memoria)
        static bool LoadUnlocked()
        {
            var d = new Dictionary<string, string>();
            if (!ReadInto(d, File.Exists(FilePath) ? FilePath : OldFilePath)) return false;
            values.Clear();
            foreach (var kv in d) values[kv.Key] = kv.Value;
            foreach (var kv in changed) values[kv.Key] = kv.Value;
            return true;
        }

        static bool ReadInto(Dictionary<string, string> d, string path)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (!File.Exists(path)) return true;
                    foreach (var line in File.ReadAllLines(path))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1);
                    }
                    return true;
                }
                catch (IOException ex)
                {
                    // otro programa (el antivirus, por ejemplo) lo tiene abierto un momento
                    if (attempt >= 10) { Log.Error("Leer la configuración", ex); return false; }
                    d.Clear();
                    Thread.Sleep(50);
                }
                catch (Exception ex) { Log.Error("Leer la configuración", ex); return false; }
            }
        }

        public static void Save()
        {
            bool locked = Lock();
            try
            {
                // vuelve a leer el archivo para no pisar lo que haya guardado el otro proceso; si no se puede
                // leer, no se guarda (se perdería todo lo demás) y los cambios esperan al siguiente guardado
                if (!LoadUnlocked()) return;
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var lines = new List<string>();
                foreach (var kv in values) lines.Add(kv.Key + "=" + kv.Value);
                // se escribe aparte y se cambia de golpe: nunca queda un archivo a medias
                string tmp = FilePath + ".nuevo";
                File.WriteAllLines(tmp, lines.ToArray());
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                        else File.Move(tmp, FilePath);
                        break;
                    }
                    catch (IOException)
                    {
                        if (attempt >= 10) throw;
                        Thread.Sleep(50);
                    }
                }
                changed.Clear();
            }
            catch (Exception ex) { Log.Error("Guardar la configuración", ex); }
            finally { if (locked) Unlock(); }
        }

        public static string Get(string key, string def)
        {
            string v; return values.TryGetValue(key, out v) ? v : def;
        }
        public static void Set(string key, string v) { values[key] = v ?? ""; changed[key] = v ?? ""; }

        public static int GetInt(string key, int def)
        {
            int v; return int.TryParse(Get(key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def;
        }
        public static void SetInt(string key, int v) { Set(key, v.ToString(CultureInfo.InvariantCulture)); }

        public static float GetFloat(string key, float def)
        {
            float v; return float.TryParse(Get(key, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }
        public static void SetFloat(string key, float v) { Set(key, v.ToString(CultureInfo.InvariantCulture)); }

        public static bool GetBool(string key, bool def) { return Get(key, def ? "1" : "0") == "1"; }
        public static void SetBool(string key, bool v) { Set(key, v ? "1" : "0"); }
    }
}
