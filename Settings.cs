using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace SysFetch
{
    static class Settings
    {
        public const float DefaultFont = 11f;
        public static string Theme = "Sage Drift";
        public static float FontSize = DefaultFont;
        public static bool Blur = true;
        public static bool LiveOpen = false;
        public static int X = int.MinValue, Y = int.MinValue;
        public static string SpeedServer = "";
        public static double LastMbps = -1, LastPing = -1;
        public static string LastServer = "";
        public static DateTime LastAt = DateTime.MinValue;

        static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SysFetch");
        static string FilePath => Path.Combine(Dir, "settings.ini");

        public static void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (var raw in File.ReadAllLines(FilePath))
                {
                    int i = raw.IndexOf('=');
                    if (i <= 0) continue;
                    string k = raw.Substring(0, i).Trim().ToLowerInvariant(), v = raw.Substring(i + 1).Trim();
                    switch (k)
                    {
                        case "theme": Theme = v; break;
                        case "fontsize": if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) FontSize = Math.Max(8f, Math.Min(22f, f)); break;
                        case "blur": Blur = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                        case "live": LiveOpen = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                        case "x": int.TryParse(v, out X); break;
                        case "y": int.TryParse(v, out Y); break;
                        case "speedserver": SpeedServer = v; break;
                        case "lastmbps": double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out LastMbps); break;
                        case "lastping": double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out LastPing); break;
                        case "lastserver": LastServer = v; break;
                        case "lastat": if (long.TryParse(v, out var ticks) && ticks > 0) LastAt = new DateTime(ticks, DateTimeKind.Local); break;
                    }
                }
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var sb = new StringBuilder();
                sb.AppendLine("theme=" + Theme);
                sb.AppendLine("fontsize=" + FontSize.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("blur=" + (Blur ? "1" : "0"));
                sb.AppendLine("live=" + (LiveOpen ? "1" : "0"));
                if (X != int.MinValue) { sb.AppendLine("x=" + X); sb.AppendLine("y=" + Y); }
                sb.AppendLine("speedserver=" + SpeedServer);
                if (LastMbps >= 0)
                {
                    sb.AppendLine("lastmbps=" + LastMbps.ToString("0.###", CultureInfo.InvariantCulture));
                    sb.AppendLine("lastping=" + LastPing.ToString("0.###", CultureInfo.InvariantCulture));
                    sb.AppendLine("lastserver=" + LastServer);
                    sb.AppendLine("lastat=" + LastAt.Ticks);
                }
                File.WriteAllText(FilePath, sb.ToString());
            }
            catch { }
        }
    }
}
