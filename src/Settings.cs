using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace VisorFotos
{
    static class Settings
    {
        static readonly Dictionary<string, string> values = new Dictionary<string, string>();
        static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ValleView", "config.txt"); }
        }
        // Preferencias de cuando la app se llamaba «Visor de Fotos»
        static string OldFilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VisorFotos", "config.txt"); }
        }

        // claves cambiadas en este proceso (la app de recortes y la ventana normal comparten el archivo)
        static readonly Dictionary<string, string> changed = new Dictionary<string, string>();

        public static void Load()
        {
            values.Clear();
            ReadInto(values, File.Exists(FilePath) ? FilePath : OldFilePath);
            foreach (var kv in changed) values[kv.Key] = kv.Value;
        }

        static void ReadInto(Dictionary<string, string> d, string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                foreach (var line in File.ReadAllLines(path))
                {
                    int i = line.IndexOf('=');
                    if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1);
                }
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                // vuelve a leer el archivo para no pisar lo que haya guardado el otro proceso
                Load();
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var lines = new List<string>();
                foreach (var kv in values) lines.Add(kv.Key + "=" + kv.Value);
                File.WriteAllLines(FilePath, lines.ToArray());
            }
            catch { }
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
