using System.Drawing;
using System.Linq;

namespace SysFetch
{
    sealed class Theme
    {
        public string Name;
        public Color Bg, Caption, CaptionText, Label, Value, Sub, Accent, Track, Divider, Hover;
        public Color[] Logo;
        public Color BgBottom = Color.Empty;   // optional vertical gradient
        public Color Border = Color.Empty;     // optional window border colour
        public bool Glow;                      // neon gradient + bloom on gauge and meters

        public Color Bottom => BgBottom.IsEmpty ? Bg : BgBottom;
        public Color Edge => Border.IsEmpty ? Divider : Border;
        public Color BgAt(float t)
        {
            var b = Bottom; t = t < 0 ? 0 : t > 1 ? 1 : t;
            return Color.FromArgb(Bg.R + (int)((b.R - Bg.R) * t), Bg.G + (int)((b.G - Bg.G) * t), Bg.B + (int)((b.B - Bg.B) * t));
        }

        static Color H(string s) => ColorTranslator.FromHtml(s);

        public static readonly Theme[] All =
        {
            // Matched to the dark sage "drift" wallpaper: near-black greens with jade/sage highlights.
            new Theme {
                Name = "Sage Drift",
                Bg = H("#111c19"), Caption = H("#0c1513"), CaptionText = H("#b8cbc3"),
                Label = H("#86b5a4"), Value = H("#e1ebe6"), Sub = H("#728c84"),
                Accent = H("#b9e3d0"), Track = H("#1d2c28"), Divider = H("#26382f"), Hover = H("#1b2a26"),
                Logo = new[] { H("#5e8378"), H("#a8c8ba"), H("#2f4640"), H("#7a9f93") }
            },
            // Matched to the glass-cube wallpaper: navy-to-azure gradient, neon pink edge
            // burning into a peach core, icy cyan glints.
            new Theme {
                Name = "Neon Prism",
                Bg = H("#011a35"), BgBottom = H("#022b52"), Caption = H("#011a35"), CaptionText = H("#cfe2f7"),
                Label = H("#ff5a8c"), Value = H("#e6f0fb"), Sub = H("#86a9cc"),
                Accent = H("#ff9a78"), Track = H("#0b3460"), Divider = H("#16406b"), Hover = H("#08294d"),
                Border = H("#f74981"), Glow = true,
                Logo = new[] { H("#ff5a8c"), H("#a1cbf2"), H("#0a4f8a"), H("#ff9a78") }
            },
            // The original SysFetch look.
            new Theme {
                Name = "Midnight Teal",
                Bg = H("#17292f"), Caption = H("#13232a"), CaptionText = H("#e8e0d2"),
                Label = H("#e8c59a"), Value = H("#e8e0d2"), Sub = H("#85999a"),
                Accent = H("#f0a050"), Track = H("#223a41"), Divider = H("#2a434a"), Hover = H("#1f363d"),
                Logo = new[] { H("#4e9c97"), H("#d6b993"), H("#cd7726"), H("#3c7879") }
            },
            new Theme {
                Name = "Graphite",
                Bg = H("#1a1b1e"), Caption = H("#141518"), CaptionText = H("#e6e6e6"),
                Label = H("#8ab4f8"), Value = H("#e6e6e6"), Sub = H("#8b8f97"),
                Accent = H("#f6c177"), Track = H("#2a2c31"), Divider = H("#2e3036"), Hover = H("#25272c"),
                Logo = new[] { H("#3b82f6"), H("#9ca3af"), H("#6366f1"), H("#64748b") }
            },
            new Theme {
                Name = "Amber CRT",
                Bg = H("#0e0b07"), Caption = H("#0a0805"), CaptionText = H("#ffd27a"),
                Label = H("#ffb000"), Value = H("#ffd98f"), Sub = H("#a0763a"),
                Accent = H("#ffcc66"), Track = H("#2a1f10"), Divider = H("#2e2312"), Hover = H("#1f170c"),
                Logo = new[] { H("#ffb000"), H("#7a5200"), H("#cc8800"), H("#ffd27a") }
            },
        };

        public static Theme Find(string name) => All.FirstOrDefault(t => t.Name == name) ?? All[0];
    }
}
