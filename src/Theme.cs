using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// NFHub's look (0.10.0), for NFHub's own screens; and (0.10.4) the light-paper colours of the mod's add-ons on FM's
    /// own screens (Fm, FmTier, FmAttr: their 0.9.22 colours on dark paper, in every NFHub look; FmStaffAttr, 0.10.23: the
    /// numbers on FM's staff profile in NFHub's own attribute colours, as the user asked).
    ///
    /// Skin (default): made to fit the skin the user plays with, Jonukas Skin Enhanced "Dark Paper" - paper sheets on a
    /// desk, cream ink, FM-blue accents, square corners; CA / PA in NFHub's tier colours (as on the profile badge),
    /// attributes in the user's FM attribute colours, lifted where too dark to read on the paper. The paper, the desk
    /// and the fonts come from the active skin itself: NFHub's sheets and labels carry FM's own classes, which the skin
    /// restyles (its paper picture on "layout-block-base-container", its desk on "base-layer-content", Figtree / Barlow
    /// on FM's typography classes). Flat colours of the same paper and desk sit under them for a skin that paints nothing.
    /// The skin's fonts lack a few symbols (≤ ✕ → ...): G swaps them in Skin.
    ///
    /// Classic: the look of 0.9.22 and before. Every wrapper here returns exactly what the old call returned when Skin is
    /// off, and every Skin-only part is behind Th.Skin.
    ///
    /// Light paper (0.10.3): Jonukas' light looks (Paper, Paper Enhanced) paint the sheets light, where the Dark Paper
    /// colours (cream ink) could not be read. SensePaper looks at FM's own labels once FM's screen is up (the first add-on
    /// colour, or NFHub's first open): dark text in FM = light paper, and NFHub (Skin) and the add-ons on FM's screens
    /// take ink colours (FM's own text colours) and darker shades of their colours. The config (Look/SkinPalette) can
    /// force Dark or Light.
    ///
    /// Decided once per game start (config Look/HubLook): NFHub builds its screen once and keeps it. Nothing here may
    /// throw: colours are asked inside FM's answers too (row extras, detail facts).
    static class Th
    {
        static int _skin = -1;   // -1 not decided yet, 0 Classic, 1 Skin
        static bool _attrNums;   // Skin with CA / PA in the user's attribute colours (CaPaColours = Attributes); else NFHub's tiers
        static bool _decided, _light;   // Decide ran; Skin on light paper
        static string _lifted = "";      // the attribute colours MakeReadable changed, for the log

        public static bool Skin { get { if (_skin < 0) Init(); return _skin == 1; } }

        /// Skin on light paper (Decide): NFHub's ink is dark.
        public static bool Light => _light;

        /// From Plugin.Load, right after the config is read.
        public static void Init()
        {
            if (_skin >= 0) return;
            string look = "Skin", nums = "Tiers";
            try { if (Plugin.HubLook != null) look = Plugin.HubLook.Value; } catch { }
            try { if (Plugin.CaPaColours != null) nums = Plugin.CaPaColours.Value; } catch { }
            _skin = string.Equals((look ?? "").Trim(), "Classic", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
            _attrNums = string.Equals((nums ?? "").Trim(), "Attributes", StringComparison.OrdinalIgnoreCase);
            if (_skin == 1) { LoadProfile(); _lifted = MakeReadable(); }   // for the dark paper; Decide redoes it for a light one
            Log.W(_skin == 1
                ? $"NFHub look: Skin (fits Jonukas Skin Enhanced; light or dark paper is decided when NFHub first opens); " +
                  $"CA/PA colours: {(_attrNums ? "attribute colours" : "NFHub tiers")}; attribute colours {_profileNote}"
                : "NFHub look: Classic (0.9.22)");
        }

        // ------------------------------------------------------------ the palette: Dark Paper, or light paper (ApplyLight)

        static Color C(int rgb, float a = 1f) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a);

        // Dark Paper (0.10.0 - 0.10.2) until Decide finds a light paper; NFHub's screen is built after Decide
        public static Color
            Desk = C(0x343434), Paper = C(0x37322D), Edge = C(0x000000, 0.85f),
            Ink = C(0xECE6D6), InkStrong = C(0xF4ECD8), Ink2 = C(0xA8A091), Ink3 = C(0x8C8579), Cool = C(0xC8C2B4),
            Strip = C(0x312D29), Well = C(0x201E19), Pitch = C(0x3C3B39),
            Marker = C(0x2C5478), MarkerEdge = C(0x6EAAF0), Bar = C(0x6EAAF0, 0.62f), Sel = C(0x6EAAF0, 0.26f),
            Primary = C(0x0B5688), PrimaryEdge = C(0x1C6FA6), OnPrimary = C(0xF4ECD8), Accent = C(0x5AB5F2), TabLine = C(0xE3E1DB),
            Positive = C(0x2CBF5B), LightGreen = C(0x9CB83A), Yellow = C(0xD8BD2C), Amber = C(0xE38B00), Negative = C(0xE69489);

        static int _lineRgb = 0xFDF8ED;   // lines and faint fills: the skin's cream on dark paper, its ink on light paper

        /// The skin's lines and faint fills at an alpha: cream (#FDF8ED) on dark paper, dark ink (#1C1A16) on light paper.
        public static Color Line(float a) => C(_lineRgb, a);
        public static Color Rule => Line(0.25f);
        public static Color Rule2 => Line(0.10f);

        /// The number on a position dot: always dark (the dots are bright on either paper).
        public static Color DotInk => Skin ? C(0x201E19) : Ui.Hex("#0D1117");

        /// A colour NFHub kept as it was on the dark paper (FM's blue for NFHub's own numbers, the role star boxes): the
        /// same in Classic and on dark paper, its light-paper colour (Hex) on light paper.
        public static Color Lit(string hex, float a = 1f) => _light ? Hex(hex, a) : Ui.Hex(hex, a);

        /// The role stars (FM's gold, grey for the youth scale): a darker gold on light paper.
        public static Color StarColor(bool youth) => _light ? (youth ? Ink3 : C(0x9E6400)) : Ui.Hex(youth ? "#C9D1DA" : "#F5C542");

        /// The light-paper palette: dark ink (FM's own text colours when found), the skin's light paper and desk, FM's
        /// blue, and darker shades of NFHub's colours, each at 3 : 1 or more on the paper, on the header strips and on
        /// the marked row (worked out on #E3DFD7, the light paper's colour).
        static void ApplyLight(Color? ink, Color? ink2)
        {
            _light = true;
            _lineRgb = 0x1C1A16;
            Desk = C(0xCFCAC0); Paper = C(0xE3DFD7); Edge = C(0x000000, 0.45f);
            Ink = ink ?? C(0x292720); InkStrong = C(0x1C1A16); Ink2 = ink2 ?? C(0x504B3F); Ink3 = C(0x6E6A62); Cool = C(0x3D3A33);
            Strip = C(0x1C1A16, 0.045f); Well = C(0x1C1A16, 0.05f); Pitch = C(0xD3CEC2);
            Marker = C(0xA6CDEB); MarkerEdge = C(0x1C6FA6); Bar = C(0x1C6FA6, 0.55f); Sel = C(0x1F9BED, 0.13f);
            Primary = C(0x0D69A5); PrimaryEdge = C(0x0B5688); OnPrimary = C(0xFFFFFF); Accent = C(0x0D69A5); TabLine = Ink;
            Positive = C(0x1A7F44); LightGreen = C(0x527F10); Yellow = C(0x736E00); Amber = C(0xA85800); Negative = C(0xBC3528);
        }

        /// CA / PA tiers on light paper: NFHub's tier colours (Ui.Tier) in darker shades, same steps.
        static Color LightTier(int v) =>
            v < 0 ? C(0x6E6A62) : v >= 170 ? C(0x9E6400) : v >= 150 ? C(0x1B8746) : v >= 130 ? C(0x4E820C)
            : v >= 110 ? C(0x7D7700) : v >= 90 ? C(0xC2500F) : C(0xB8322A);

        // ------------------------------------------------------------ light or dark paper: the skin's look, once per game start

        static int _paper = -1;         // -1 not decided yet, 0 dark, 1 light
        static Color? _fmInk, _fmInk2;  // FM's own text colours on light paper (null: the skin's token colours)
        static string _paperWhy = "", _look;
        static float _paperRetry;

        /// FM's screens on light paper (the skin's light look)? For the mod's add-ons on FM's own screens, whatever NFHub's
        /// look (0.10.4, the user: "Yes, follow it").
        public static bool FmLight { get { if (_paper < 0) SensePaper(null, false); return _paper == 1; } }

        /// 1.0.1 (S24): the same for the update note, which FM's start menu can show: too few of FM's labels there to decide
        /// the paper for the whole run, so it isn't asked before a save's players were read (dark until then).
        public static bool FmLightNow => (_paper >= 0 || MemReader.IndexVersion > 0) && FmLight;

        /// Light or dark paper, once: the colour the skin gives FM's text classes (global-text-primary / -secondary,
        /// 70-160 labels on FM's screens in the UI dumps). Dark text on most = light paper. Too few labels to tell: the
        /// look named in Jonukas' own log; with none, dark when NFHub builds now (must), else ask again a second later.
        /// Config SkinPalette = Dark / Light forces one.
        static void SensePaper(VisualElement root, bool must)
        {
            if (_paper >= 0) return;
            float now = Time.realtimeSinceStartup;
            if (!must && now < _paperRetry) return;
            _paperRetry = now + 1f;
            try
            {
                string want = "Auto";
                try { if (Plugin.SkinPalette != null) want = (Plugin.SkinPalette.Value ?? "Auto").Trim(); } catch { }
                root ??= Ui.MainRoot();
                var prim = new Dictionary<string, int>();
                var sec = new Dictionary<string, int>();
                int dark = 0, bright = 0, n = 0;
                if (!(root is null))
                {
                    Sample(root, "global-text-primary", prim, ref dark, ref bright, ref n);
                    Sample(root, "global-text-secondary", sec, ref dark, ref bright, ref n);
                }
                _look ??= JonukasLook();
                int paper;
                if (want.Equals("Light", StringComparison.OrdinalIgnoreCase)) { paper = 1; _paperWhy = "set in the config (SkinPalette = Light)"; }
                else if (want.Equals("Dark", StringComparison.OrdinalIgnoreCase)) { paper = 0; _paperWhy = "set in the config (SkinPalette = Dark)"; }
                else if (dark + bright >= 12) { paper = dark > bright ? 1 : 0; _paperWhy = $"FM's text is {(paper == 1 ? "dark" : "light")} on {Math.Max(dark, bright)} of {n} labels"; }
                else if (_look.Length > 0)
                {
                    paper = _look.IndexOf("paper", StringComparison.OrdinalIgnoreCase) >= 0 && _look.IndexOf("dark", StringComparison.OrdinalIgnoreCase) < 0 ? 1 : 0;
                    _paperWhy = $"only {n} FM labels to look at: by the skin's look";
                }
                else if (must) { paper = 0; _paperWhy = $"only {n} FM labels to look at: dark"; }
                else return;   // FM's screen is not up yet: again in a second
                string inks = "";
                if (paper == 1)
                {
                    _fmInk = Common(prim, 7.0);
                    _fmInk2 = Common(sec, 4.5);
                    if (_fmInk2.HasValue && _fmInk.HasValue && Hex6(_fmInk2.Value) == Hex6(_fmInk.Value)) _fmInk2 = null;   // the same: keep a softer second ink
                    inks = $"; ink {Hex6(FmInk)}{(_fmInk.HasValue ? " (FM's)" : "")}, soft ink {Hex6(FmInk2)}{(_fmInk2.HasValue ? " (FM's)" : "")}";
                }
                _paper = paper;
                Log.W($"Paper: {(paper == 1 ? "light" : "dark")} ({_paperWhy}; Jonukas look: {(_look.Length > 0 ? _look : "not found")}){inks}" +
                      (paper == 1 ? "; the add-ons on FM's screens take their light-paper colours" : ""));
            }
            catch (Exception x) { _paper = 0; Log.ErrOnce("Paper (light or dark)", x); }
        }

        static Color FmInk => _fmInk ?? C(0x292720);
        static Color FmInk2 => _fmInk2 ?? C(0x504B3F);

        /// When NFHub first builds its screen (Skin): its palette follows the paper (SensePaper, FM's screen is up).
        public static void Decide(VisualElement fmRoot)
        {
            if (_decided || !Skin) return;
            _decided = true;
            try
            {
                SensePaper(fmRoot, true);
                if (_paper == 1)
                {
                    ApplyLight(_fmInk, _fmInk2);
                    _lifted = MakeReadable();
                }
                Log.W($"NFHub palette: {(_light ? "light" : "dark")} paper ({_paperWhy}); " +
                      (_lifted.Length > 0 ? $"attribute colours {(_light ? "on the light paper" : "lifted to read on the paper")}: {_lifted}" : "attribute colours as they are"));
            }
            catch (Exception x) { Log.ErrOnce("NFHub palette", x); }
        }

        // ------------------------------------------------------------ the mod's add-ons on FM's own screens (0.10.4)

        /// Ui.Hex for the add-ons on FM's screens (CA / PA badge, NFHUB buttons, role numbers, table columns, pitch
        /// numbers, the projection card): the 0.9.22 colour on dark paper; on light paper (FmLight) FM's ink, NFHub's
        /// gold and blue in darker shades, the same darker colours as NFHub's light palette (3 : 1 or more on the paper).
        public static Color Fm(string hex, float a = 1f)
        {
            if (!FmLight) return Ui.Hex(hex, a);
            switch (hex)
            {
                case "#FFFFFF": return C(0x1C1A16, a);                        // white text, faint white lines and fills: dark
                case "#E6EDF3": case "#D0D7DE": return WithA(FmInk, a);         // text
                case "#AEB6BF": case "#8B949E": return WithA(FmInk2, a);        // captions, dim text
                case "#9AA4AE": case "#6E7681": case "#C9D1DA": return C(0x6E6A62, a);   // placeholders, arrows, youth stars
                case "#F5C542": return C(0x9E6400, a);                         // NFHub's gold
                case "#79C0FF": return C(0x0D69A5, a);                         // NFHub's own numbers: FM's blue
                case "#4CD68A": return C(0x1A7F44, a);
                case "#A8DE6E": return C(0x527F10, a);
                case "#E8D25A": return C(0x736E00, a);
                case "#F0A04B": return C(0xA85800, a);
                case "#E06C5A": return C(0xBC3528, a);
                case "#161B22": return C(0xEFEEEB, a);                         // the projection card: the skin's lighter paper
                case "#1D4D2E": return C(0xD3CEC2, a);                         // the player card's pitch: a light pitch
                default: return Ui.Hex(hex, a);                                // #0D1117: dark numbers on the bright dots
            }
        }

        /// Ui.Tier on FM's screens: NFHub's tiers, darker on light paper (as in NFHub's light palette).
        public static Color FmTier(int v) => FmLight ? LightTier(v) : Ui.Tier(v);

        /// Projection.AttrColor on FM's screens (projection card, staff job numbers): darker on light paper.
        public static Color FmAttr(int v) =>
            !FmLight ? Projection.AttrColor(v) : v >= 16 ? C(0x1A7F44) : v >= 11 ? C(0x736E00) : v >= 6 ? C(0xA85800) : C(0xBC3528);

        /// 0.10.23 (the user, 11 Dec: "change the color of the FM to match the same NFHUB"): the numbers NFHub writes on
        /// FM's staff profile (attribute numbers, the job ratings in Preferred Jobs) in NFHub's own attribute colours
        /// (Attr), so FM's staff profile and NFHub's staff page show one number in one colour. Skin: the user's attribute
        /// colours as NFHub writes them on the paper; the paper is decided here once FM's screen has shown which it is,
        /// if NFHub hasn't opened yet (Decide, as NFHub's first open would). Classic: FmAttr (its colours on dark paper, darker on light).
        public static Color FmStaffAttr(int v)
        {
            if (!Skin) return FmAttr(v);   // Classic: its colours on dark paper (= its staff page), darker on light paper (0.10.4)
            if (!_decided) { _ = FmLight; if (_paper >= 0) Decide(null); }
            return BandRead[BandOf(v)];
        }

        /// FM's own colour for an attribute number v: the skin's colour profile as written (BandText - not lifted for NFHub's
        /// paper like BandRead), the profile read once in Classic too (HubLook changes only NFHub's look; the skin colours
        /// FM's numbers either way). ProfileAttrs' last resort when FM shows no number of that value or band on the panel.
        public static Color FmOwnAttr(int v) { EnsureProfile(); return BandText[BandOf(v)]; }

        /// The skin profile's colour band of an attribute number v (0 = the best), the profile read once in Classic too.
        public static int FmAttrBand(int v) { EnsureProfile(); return BandOf(v); }

        static bool _profileTried;
        static void EnsureProfile()
        {
            if (_skin == 1 || _profileTried) return;   // Skin: read in Init
            _profileTried = true;
            LoadProfile();
        }

        /// Text that dark (luminance under 0.18) sits on a light surface.
        public static bool IsDarkText(Color c) => Lum(c) < 0.18;

        /// The text colours of FM's elements with one class: dark (luminance under 0.18) and light (over 0.40) counted,
        /// each colour tallied.
        static void Sample(VisualElement root, string cls, Dictionary<string, int> into, ref int dark, ref int bright, ref int n)
        {
            try
            {
                var l = UQueryExtensions.Query(root, null, cls).ToList();
                for (int i = 0; i < l.Count && n < 800; i++)
                {
                    var e = l[i];
                    if (e is null) continue;
                    var c = e.resolvedStyle.color;
                    if (c.a < 0.5f) continue;
                    n++;
                    double y = Lum(c);
                    if (y < 0.18) dark++; else if (y > 0.40) bright++;
                    string k = Hex6(c);
                    into[k] = (into.TryGetValue(k, out var m) ? m : 0) + 1;
                }
            }
            catch (Exception x) { Log.ErrOnce("NFHub palette: FM's text colours", x); }
        }

        /// The most common greyish dark text colour of a tally that reads on the light paper (contrast at least min).
        static Color? Common(Dictionary<string, int> tally, double min)
        {
            Color? best = null;
            int count = 0;
            foreach (var kv in tally)
            {
                if (kv.Value <= count || !ColorUtility.TryParseHtmlString(kv.Key, out var c)) continue;
                float mx = Math.Max(c.r, Math.Max(c.g, c.b)), mn = Math.Min(c.r, Math.Min(c.g, c.b));
                if (Lum(c) >= 0.18 || (mx > 0f && (mx - mn) / mx > 0.35f) || Contrast(c, C(0xE3DFD7)) < min) continue;
                best = c; count = kv.Value;
            }
            return best;
        }

        /// The look Jonukas Skin Enhanced says it started with ("START  Skin: jonukas-paper-enhanced" in its log), or "".
        static string JonukasLook()
        {
            try
            {
                string path = Path.Combine(BepInEx.Paths.BepInExRootPath, "jonukas-enhanced-diagnose.log");
                if (!File.Exists(path)) return "";
                string id = "";
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs))
                {
                    string line;
                    for (int i = 0; i < 5000 && (line = sr.ReadLine()) != null; i++)
                    {
                        int k = line.IndexOf("Skin:", StringComparison.Ordinal);
                        if (k >= 0 && line.IndexOf("START", StringComparison.Ordinal) >= 0) id = line.Substring(k + 5).Trim();
                    }
                }
                return id.Length > 60 ? id.Substring(0, 60) : id;
            }
            catch { return ""; }
        }

        static Color WithA(Color c, float a) { c.a *= a; return c; }

        // ------------------------------------------------------------ the old calls, themed

        /// Ui.Hex on NFHub's screens: the same colour in Classic, its Dark Paper counterpart in Skin.
        public static Color Hex(string hex, float a = 1f)
        {
            if (!Skin) return Ui.Hex(hex, a);
            switch (hex)
            {
                case "#E6EDF3": return WithA(Ink, a);          // text
                case "#8B949E": return WithA(Ink2, a);         // dim text
                case "#6E7681": return WithA(Ink3, a);
                case "#C9D1DA": return WithA(Cool, a);
                case "#0E1217": case "#10151C": return Desk;   // screen / filter screen
                case "#161B22": return WithA(Strip, a);        // header strips, cards
                case "#0D1117": return WithA(Well, a);         // inputs, photo frame, dark text on dots
                case "#1D4D2E": case "#1F6F3F": return Pitch;  // pitches: the skin's grey tactics pitch
                case "#4CD68A": return WithA(Positive, a);
                case "#A8DE6E": return WithA(LightGreen, a);
                case "#E8D25A": return WithA(Yellow, a);
                case "#F0A04B": return WithA(Amber, a);
                case "#E06C5A": return WithA(Negative, a);
                case "#79C0FF": return WithA(Accent, a);
                case "#F5C542": return a >= 0.99f ? Accent : a <= 0.4f ? Marker : MarkerEdge;   // NFHub gold: the skin's blue
                case "#FFFFFF": return a >= 0.99f ? InkStrong : Line(a);
                default: return Ui.Hex(hex, a);
            }
        }

        /// Ui.Tier (CA / PA, 1-200) on NFHub's screens: NFHub's tiers in both looks, the colours of the CA / PA badge on
        /// FM's player profile too (0.10.1: 0.10.0's attribute colours, CA / PA ÷ 10, read badly on the paper - 150-159
        /// in dark red, a red PA column). Skin with CaPaColours = Attributes: the user's attribute colour of the value / 10.
        /// On light paper the tiers in darker shades (LightTier).
        public static Color Tier(int v)
        {
            if (!Skin) return Ui.Tier(v);
            if (_attrNums) return v < 0 ? Ink3 : BandRead[BandOf(v / 10)];
            return _light ? LightTier(v) : Ui.Tier(v);
        }

        /// Projection.AttrColor (attributes, 1-20) on NFHub's screens: in Skin the user's attribute colours (made
        /// readable on the paper: lifted on dark paper, darker on light paper).
        public static Color Attr(int v) => Skin ? BandRead[BandOf(v)] : Projection.AttrColor(v);

        /// A position rating dot (1-20) on NFHub's pitch: in Skin the user's position colours (bright, with DotInk
        /// numbers, on either paper); a fixed grey under 10.
        public static Color PosDot(int v, Color classic) =>
            !Skin ? classic : v >= 18 ? PosNatural : v >= 15 ? PosAccomplished : v >= 12 ? PosCompetent : v >= 10 ? PosUnconvincing : C(0xA8A091);

        /// Ui.Box for NFHub's cards and tiles: in Skin square blocks (0) and 3px buttons, as the skin draws them.
        public static void Box(VisualElement e, Color bg, float radius, Color? border = null, float borderWidth = 0f) =>
            Ui.Box(e, bg, Skin ? (radius >= 6f ? 0f : Math.Min(radius, 3f)) : radius, border, borderWidth);

        // ------------------------------------------------------------ fonts: FM's typography classes (the skin restyles them)

        // all four seen on FM's own screens (UI dumps): body text, table name cells, table column headers, the top bar's tabs
        public const string FontBody = "body-md", FontStrong = "body-md-strong", FontCaps = "table-header-xs", FontTitle = "thematic-md";
        static readonly string[] AllFonts = { FontBody, FontStrong, FontCaps, FontTitle };

        /// Ui.Text on NFHub's screens. In Skin the label takes one of FM's typography classes (the skin's font for it)
        /// in place of a faked bold: Jonukas has real weights (Figtree 400 / 500, Barlow SemiBold / Bold).
        public static Label Text(string text, float size, Color color, bool bold = false)
        {
            if (!Skin) return Ui.Text(text, size, color, bold);
            var l = Ui.Text(G(text), size, color, false);
            Font(l, FontFor(text, size, bold));
            return l;
        }

        // the symbols NFHub writes that the skin's fonts (Figtree / Barlow, all of them) have no glyph for
        static readonly char[] NoGlyph = { '≤', '≥', '✕', '→', '≈', '▸', '▾' };

        /// Text for NFHub's labels and buttons. FM draws nothing for a symbol its font lacks ("Age ≤ 21" read "Age 21"
        /// in 0.10.0), so in Skin the ones the skin's fonts lack become words or signs they have: ≤ "up to", ≥ "at least",
        /// ✕ ×, → ›, ≈ ~, ▸ +, ▾ − (the tree's open / close). Classic: unchanged (FM's own font has them all).
        public static string G(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOfAny(NoGlyph) < 0 || !Skin) return s;
            var sb = new StringBuilder(s);
            sb.Replace("≤ ", "up to ").Replace("≤", "up to ").Replace("≥ ", "at least ").Replace("≥", "at least ");
            sb.Replace('✕', '×').Replace('→', '›').Replace('≈', '~').Replace('▸', '+').Replace('▾', '−');
            return sb.ToString();
        }

        /// Captions in capitals: Barlow (condensed, thematic for big ones); big bold text thematic; else Figtree.
        public static string FontFor(string text, float size, bool bold)
        {
            if (!bold) return FontBody;
            if (IsCaps(text)) return size <= 12f ? FontCaps : FontTitle;
            return size >= 18f ? FontTitle : FontStrong;
        }

        public static bool IsCaps(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            bool letter = false;
            foreach (var ch in s) { if (char.IsLower(ch)) return false; if (char.IsLetter(ch)) letter = true; }
            return letter;
        }

        /// Give an element one typography class (the others removed) and plain weight. Skin only.
        public static void Font(VisualElement e, string cls)
        {
            if (!Skin || e is null) return;
            try
            {
                foreach (var c in AllFonts) if (c != cls) e.RemoveFromClassList(c);
                e.AddToClassList(cls);
                e.style.unityFontStyleAndWeight = new StyleEnum<FontStyle>(FontStyle.Normal);
            }
            catch { }
        }

        // ------------------------------------------------------------ sheets, desk, buttons (Skin only)

        static readonly List<(VisualElement sheet, VisualElement back)> _sheets = new();
        static VisualElement _desk;

        /// An empty layer behind an element's content with one of FM's own classes, for the skin to paint.
        static VisualElement Backdrop(VisualElement e, string cls)
        {
            var b = new VisualElement { name = "nfhub-backdrop", pickingMode = PickingMode.Ignore };
            Ui.Absolute(b, 0f, 0f, 0f, 0f);
            b.AddToClassList(cls);
            e.Insert(0, b);
            return b;
        }

        /// A paper sheet: the skin's block picture (9-sliced paper with its own edge) over the flat paper colour,
        /// with a hairline edge that goes once the skin is seen painting the sheet (LookCheck).
        public static void Sheet(VisualElement e)
        {
            if (!Skin || e is null) return;
            Ui.Box(e, Paper, 0f, Edge, 1f);
            try { _sheets.Add((e, Backdrop(e, "layout-block-base-container"))); } catch (Exception x) { Log.ErrOnce("NFHub sheet", x); }
        }

        static readonly List<VisualElement> _paintedSheets = new();   // sheets LookCheck saw the skin paint (no hairline edge)

        /// A sheet's paper off (the desk shows through, as if it weren't there) or back on. 0.10.20: NFHub's body sheet while
        /// the filter screen (desk with its own sheets) is open over it, so the tabs above that screen sit on the desk.
        public static void SheetPaint(VisualElement e, bool on)
        {
            if (!Skin || e is null) return;
            try
            {
                foreach (var (sheet, back) in _sheets)
                {
                    if (!ReferenceEquals(sheet, e)) continue;
                    // hidden, not display none: LookCheck reads the skin's picture from this layer's resolved style
                    back.style.visibility = new StyleEnum<Visibility>(on ? Visibility.Visible : Visibility.Hidden);
                    var s = sheet.style;
                    s.backgroundColor = new StyleColor(on ? Paper : Color.clear);
                    var w = new StyleFloat(on && !_paintedSheets.Contains(sheet) ? 1f : 0f);   // the hairline only where the skin paints none
                    s.borderTopWidth = w; s.borderBottomWidth = w; s.borderLeftWidth = w; s.borderRightWidth = w;
                    return;
                }
            }
            catch (Exception x) { Log.ErrOnce("NFHub sheet paint", x); }
        }

        /// The desk under the sheets: the skin's desk picture over its flat colour.
        public static void DeskUnder(VisualElement e)
        {
            if (!Skin || e is null) return;
            e.style.backgroundColor = new StyleColor(Desk);
            try { var b = Backdrop(e, "base-layer-content"); _desk ??= b; } catch (Exception x) { Log.ErrOnce("NFHub desk", x); }
        }

        /// A plain button: cream outline, 3px corners, the skin's font.
        public static void Button(Button b, string text)
        {
            if (!Skin || b is null) return;
            Ui.Box(b, Line(0.06f), 3f, Line(0.22f), 1f);
            b.style.color = new StyleColor(Ink);
            Font(b, IsCaps(text) ? FontCaps : FontStrong);
            if (!string.IsNullOrEmpty(text)) b.text = G(text);   // "✕  Close", the attribute slot's ✕
        }

        /// The main action (FILTERS, Done): FM's blue button.
        public static void PrimaryButton(Button b)
        {
            if (!Skin || b is null) return;
            Ui.Box(b, Primary, 3f, PrimaryEdge, 1f);
            b.style.color = new StyleColor(OnPrimary);
        }

        /// A choice that is on or off (filters, presets): the blue felt-tip box when on.
        public static void Chip(Button b, bool on)
        {
            if (!Skin || b is null) return;
            Ui.Box(b, on ? Marker : Line(0.05f), 3f, on ? MarkerEdge : Line(0.18f), 1f);
            b.style.color = new StyleColor(on ? InkStrong : Ink);
        }

        /// 0.10.28: Chip's box on an element holding buttons (MY PRESETS: a preset's name and its × are one chip, not two).
        public static void ChipBox(VisualElement e, bool on)
        {
            if (!Skin || e is null) return;
            Ui.Box(e, on ? Marker : Line(0.05f), 3f, on ? MarkerEdge : Line(0.18f), 1f);
        }

        /// A tab (PLAYERS / STAFF / CLUB, ROWS): the skin's segmented tab, a 2px line under the one shown.
        public static void Tab(Button b, bool on)
        {
            if (!Skin || b is null) return;
            Ui.Box(b, Color.clear, 0f);
            b.style.borderBottomWidth = new StyleFloat(2f);
            b.style.borderBottomColor = new StyleColor(on ? TabLine : Color.clear);
            b.style.color = new StyleColor(on ? InkStrong : Ink2);
            Font(b, FontCaps);
        }

        /// A text-only button (Clear all).
        public static void Link(Button b)
        {
            if (!Skin || b is null) return;
            Ui.Box(b, Color.clear, 0f);
            b.style.color = new StyleColor(Accent);
        }

        // ------------------------------------------------------------ the page buttons ‹ › (0.10.6)

        static readonly List<(Button btn, VisualElement icon, bool next)> _pageBtns = new();
        static VisualElement _pageRef;   // the button the squares take their height from (× Close)
        const float PageSide = 24f;      // until LookCheck reads that height (× Close: 13px text, 3px padding, 1px edge)

        /// A page button (‹ ›) in Skin: a square as tall as the top bar's other buttons, with the chevron of FM's own Back /
        /// Forward buttons (ui-concepts-chevron-left / -right_small, 16px, seen in FM's UI dumps) in the ink, centred.
        /// The user: "fix this arrows and the size of square" - the ‹ › glyphs sat small, low and left of centre in
        /// 34 × 30 boxes, taller than every other button in the bar.
        public static void PageButton(Button b, bool next)
        {
            if (!Skin || b is null) return;
            try
            {
                b.text = "";
                Ui.Pad(b, 0f, 0f);
                Square(b, PageSide);
                b.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                b.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                b.style.alignItems = new StyleEnum<Align>(Align.Center);
                var icon = new VisualElement { name = "nfhub-page-arrow", pickingMode = PickingMode.Ignore };
                icon.AddToClassList(next ? "ui-concepts-chevron-right_small" : "ui-concepts-chevron-left_small");
                icon.style.width = new StyleLength(16f);
                icon.style.height = new StyleLength(16f);
                icon.style.flexShrink = new StyleFloat(0f);
                icon.style.unityBackgroundImageTintColor = new StyleColor(Ink);   // FM's own tint is for its top bar
                b.Add(icon);
                _pageBtns.Add((b, icon, next));
            }
            catch (Exception x) { Log.ErrOnce("NFHub page button", x); }
        }

        static readonly List<(Button btn, VisualElement icon, string text)> _iconBtns = new();

        /// Skin: a square button with one of FM's own icons (0.10.9: ui-concepts-refresh_small for "check for an
        /// update"), sized and checked with the page squares; text comes back if FM's style sheet paints no icon.
        public static void IconButton(Button b, string fmIconClass)
        {
            if (!Skin || b is null) return;
            try
            {
                string text = b.text;
                b.text = "";
                Ui.Pad(b, 0f, 0f);
                Square(b, PageSide);
                b.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                b.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                b.style.alignItems = new StyleEnum<Align>(Align.Center);
                var icon = new VisualElement { name = "nfhub-icon", pickingMode = PickingMode.Ignore };
                icon.AddToClassList(fmIconClass);
                icon.style.width = new StyleLength(16f);
                icon.style.height = new StyleLength(16f);
                icon.style.flexShrink = new StyleFloat(0f);
                icon.style.unityBackgroundImageTintColor = new StyleColor(Ink);
                b.Add(icon);
                _iconBtns.Add((b, icon, text));
            }
            catch (Exception x) { Log.ErrOnce("NFHub icon button", x); }
        }

        /// The button the page squares match in height (LookCheck reads it once it is laid out).
        public static void PageButtonsLike(VisualElement reference)
        {
            if (Skin) _pageRef = reference;
        }

        static void Square(VisualElement e, float side)
        {
            var s = e.style;
            s.width = new StyleLength(side); s.height = new StyleLength(side);
            s.minWidth = new StyleLength(side); s.minHeight = new StyleLength(side);
            s.flexShrink = new StyleFloat(0f);
        }

        /// From LookCheck, once: the squares as tall as × Close; FM's chevron stays where FM's style sheet painted it,
        /// else the glyph comes back, centred (inline MiddleCenter beats the font class's alignment; a guillemet sits on
        /// the x-height, below the middle of the line, so 2px under it lift it).
        static void PageCheck()
        {
            if (_pageBtns.Count == 0 && _iconBtns.Count == 0) return;
            float h = 0f;
            try { h = _pageRef is null ? 0f : _pageRef.resolvedStyle.height; } catch { }
            float side = h >= 14f && h <= 48f ? (float)Math.Round(h) : PageSide;
            int fm = 0;
            foreach (var (b, icon, next) in _pageBtns)
            {
                Square(b, side);
                if (HasPicture(icon)) { fm++; continue; }
                icon.RemoveFromHierarchy();
                b.text = next ? "›" : "‹";
                b.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
                b.style.paddingBottom = new StyleLength(2f);
            }
            string how = fm == _pageBtns.Count ? "FM's chevron icons"
                : fm == 0 ? "drawn as text (FM's chevron icon not painted)"
                : "FM's chevron icons on " + fm + " of " + _pageBtns.Count + ", the others drawn as text";
            string close = h > 0f ? "× Close is " + h.ToString("0.#") + "px tall" : "× Close not measured";
            Log.W($"NFHub page arrows: {how}, {side:0}px squares ({close})");
            foreach (var (b, icon, text) in _iconBtns)
            {
                bool painted = HasPicture(icon);
                if (painted) Square(b, side);
                else
                {
                    icon.RemoveFromHierarchy();
                    b.style.width = b.style.minWidth = new StyleLength(StyleKeyword.Auto);
                    b.style.height = b.style.minHeight = new StyleLength(side);
                    Ui.Pad(b, 10f, 0f);
                    b.text = text;
                }
                Log.W($"NFHub icon button '{text}': {(painted ? "FM's icon" : "FM's icon not painted - shown as text")}");
            }
        }

        /// A text box as a line on the paper.
        public static void Input(VisualElement input)
        {
            if (!Skin || input is null) return;
            Ui.Box(input, Line(0.04f), 0f);
            input.style.borderBottomWidth = new StyleFloat(1f);
            input.style.borderBottomColor = new StyleColor(Line(0.35f));
            input.style.color = new StyleColor(Ink);
            Font(input, FontBody);
            if (!_light) return;
            // light paper: the typed text in the ink even if a theme gives Unity's inner text element a colour of its own
            try
            {
                var inner = UQueryExtensions.Query(input, null, "unity-text-element").ToList();
                for (int i = 0; i < inner.Count; i++) if (!(inner[i] is null)) inner[i].style.color = new StyleColor(Ink);
            }
            catch (Exception x) { Log.ErrOnce("NFHub text box ink", x); }
        }

        /// "NFHub" on a blue felt-tip mark, and what it shows.
        public static VisualElement TitleMark()
        {
            var row = new VisualElement();
            Ui.Row(row);
            var mark = new VisualElement();
            Ui.Box(mark, Marker, 2f);
            Ui.Pad(mark, 10f, 1f);
            try { mark.style.rotate = new StyleRotate(new Rotate(new Angle(-1.5f, AngleUnit.Degree))); } catch { }
            mark.Add(Text("NFHub", 22f, InkStrong, true));
            row.Add(mark);
            var tag = Text("TRUE CA / PA", 10f, Ink2, true);
            Ui.Box(tag, Color.clear, 2f, Rule, 1f);
            Ui.Pad(tag, 5f, 1f);
            Ui.Margin(tag, 10f, 0f, 0f, 0f);
            row.Add(tag);
            return row;
        }

        /// 0.10.22: a small outlined stamp (the newgen N) on NFHub's screens: sky blue bold letters in a hairline box, like the
        /// TRUE CA / PA tag. Letters only (the skin's fonts lack many symbols). Built hidden: the caller shows it.
        public static Label Stamp(string text, float size)
        {
            // sky blue letters (the user's pick, 11 Dec 2026): Skin's Accent (#5AB5F2 on dark paper, a darker blue on light), Classic #79C0FF
            var l = Text(text, size, Hex("#79C0FF"), true);
            Ui.Box(l, Color.clear, 2f, Hex("#FFFFFF", 0.25f), 1f);
            Ui.Pad(l, 4f, 0f);
            l.style.flexShrink = new StyleFloat(0f);
            l.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            l.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            l.pickingMode = PickingMode.Ignore;
            return l;
        }

        // ------------------------------------------------------------ star rows (0.10.23, TRAINING ROLES)

        /// Five stars in a row, like FM's coach stars on Training > Coach Assignments. NFHub draws the star picture itself
        /// (FM's star style lives with FM's own star control, not on the screen's root): white star pictures tinted FM's gold
        /// (StarColor) or a faint line colour, a half star = a gold left half over a faint right half.
        public sealed class StarRow
        {
            public VisualElement Root;
            public readonly Image[] Base = new Image[5], Over = new Image[5];
        }

        static Texture2D _starFull, _starLeft, _starRight;

        /// Built hidden: ShowStars shows it.
        public static StarRow NewStars(float size)
        {
            var s = new StarRow { Root = new VisualElement { name = "nfhub-stars", pickingMode = PickingMode.Ignore } };
            Ui.Row(s.Root);
            s.Root.style.flexShrink = new StyleFloat(0f);
            s.Root.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            for (int i = 0; i < 5; i++)
            {
                var slot = new VisualElement { pickingMode = PickingMode.Ignore };
                slot.style.width = new StyleLength(size);
                slot.style.height = new StyleLength(size);
                slot.style.flexShrink = new StyleFloat(0f);
                if (i < 4) slot.style.marginRight = new StyleLength(1f);
                s.Base[i] = StarImage(slot);
                s.Over[i] = StarImage(slot);
                s.Root.Add(slot);
            }
            return s;
        }

        static Image StarImage(VisualElement slot)
        {
            var img = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            Ui.Absolute(img, 0f, 0f, 0f, 0f);
            img.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            slot.Add(img);
            return img;
        }

        /// stars 0-5 in halves; below 0 hides the row.
        public static void ShowStars(StarRow s, double stars)
        {
            if (s?.Root is null) return;
            try
            {
                bool on = stars >= 0 && StarPictures();
                s.Root.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
                if (!on) return;
                int halves = (int)Math.Round(stars * 2);
                Color gold = StarColor(false), faint = Line(0.22f);
                for (int i = 0; i < 5; i++)
                {
                    int h = halves - i * 2;   // 2 or more a full star, 1 a half, 0 or less an empty one
                    Paint(s.Base[i], h == 1 ? _starLeft : _starFull, h >= 1 ? gold : faint);
                    if (h == 1) Paint(s.Over[i], _starRight, faint);
                    else s.Over[i].style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                }
            }
            catch (Exception x) { Log.ErrOnce("NFHub stars", x); }
        }

        static void Paint(Image img, Texture2D tex, Color c)
        {
            img.image = tex;
            img.tintColor = c;
            img.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
        }

        /// The three star pictures (whole, left half, right half), made once: false if they can't be made.
        static bool StarPictures()
        {
            if (!(_starFull is null) && !(_starLeft is null) && !(_starRight is null)) return true;
            try
            {
                _starFull = StarTexture(0);
                _starLeft = StarTexture(1);
                _starRight = StarTexture(2);
                return true;
            }
            catch (Exception x) { Log.ErrOnce("NFHub star pictures", x); _starFull = _starLeft = _starRight = null; return false; }
        }

        /// A white five-pointed star on a clear 32px square (part 0 whole, 1 its left half, 2 its right half), edges
        /// smoothed by 4 x 4 samples per pixel.
        static Texture2D StarTexture(int part)
        {
            const int N = 32, Sub = 4;
            double R = 15.5, r = R * 0.42, cx = N / 2.0, cy = N / 2.0 + R * 0.0955;   // centred: the star's top is R up, its feet 0.81 R down
            var px = new double[10];
            var py = new double[10];
            for (int k = 0; k < 10; k++)
            {
                double ang = (-90 + 36 * k) * Math.PI / 180, rad = k % 2 == 0 ? R : r;
                px[k] = cx + rad * Math.Cos(ang);
                py[k] = cy + rad * Math.Sin(ang);
            }
            bool Inside(double x, double y)
            {
                bool c = false;
                for (int i = 0, j = 9; i < 10; j = i++)
                    if ((py[i] > y) != (py[j] > y) && x < (px[j] - px[i]) * (y - py[i]) / (py[j] - py[i]) + px[i]) c = !c;
                return c;
            }
            var t = new Texture2D(N, N, TextureFormat.RGBA32, false);
            t.hideFlags = HideFlags.DontUnloadUnusedAsset;   // FM's asset unloads must not free it under the UI (as Facepack)
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int n = 0;
                    for (int sy = 0; sy < Sub; sy++)
                        for (int sx = 0; sx < Sub; sx++)
                        {
                            double fx = x + (sx + 0.5) / Sub, fy = y + (sy + 0.5) / Sub;
                            if (part == 1 && fx >= cx || part == 2 && fx < cx) continue;
                            if (Inside(fx, fy)) n++;
                        }
                    t.SetPixel(x, N - 1 - y, new Color(1f, 1f, 1f, n / (float)(Sub * Sub)));   // texture rows run bottom up
                }
            t.Apply(false, false);
            return t;
        }

        /// The 3px value bar under a CA / PA number: its share of 200 over 40px, in the number's colour (0.10.1; was blue).
        public static void ValueBar(VisualElement bar, int v)
        {
            if (bar is null) return;
            bool on = Skin && v > 0;
            bar.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
            if (!on) return;
            bar.style.width = new StyleLength(Math.Max(2f, Math.Min(200, v) / 200f * 40f));
            bar.style.backgroundColor = new StyleColor(WithA(Tier(v), 0.55f));
        }

        public static VisualElement NewValueBar(VisualElement cell)
        {
            var bar = new VisualElement { pickingMode = PickingMode.Ignore };
            Ui.Absolute(bar, 0f, null, null, 3f);
            bar.style.height = new StyleLength(3f);
            bar.style.backgroundColor = new StyleColor(Bar);
            bar.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            cell.Add(bar);
            return bar;
        }

        /// The colour key under the list (Skin): what the CA / PA colours mean.
        public static VisualElement Legend()
        {
            var row = new VisualElement();
            Ui.Row(row);
            Ui.Pad(row, 10f, 5f);
            row.style.borderTopWidth = new StyleFloat(1f);
            row.style.borderTopColor = new StyleColor(Rule2);
            row.style.flexShrink = new StyleFloat(0f);
            row.Add(Text("CA / PA", 11f, Ink2, true));
            void Key(string label, Color c)
            {
                var l = Text(label, 11f, c, true);
                Ui.Margin(l, 12f, 0f, 0f, 0f);
                row.Add(l);
            }
            if (!_attrNums)
            {
                Key("170+", Tier(170)); Key("150+", Tier(150)); Key("130+", Tier(130));
                Key("110+", Tier(110)); Key("90+", Tier(90)); Key("under 90", Tier(1));
            }
            else
            {
                // one key per colour of the user's profile, highest first (Elite and Outstanding share red by default)
                int i = 0;
                while (i < BandText.Length)
                {
                    int j = i;
                    while (j + 1 < BandText.Length && BandText[j + 1] == BandText[i]) j++;
                    int min = BandMin[j] * 10;
                    string label = j == BandText.Length - 1 ? $"under {BandMin[i - 1 >= 0 ? i - 1 : 0] * 10}" : $"{min}+";
                    if (j == BandText.Length - 1 && i == 0) label = "all";
                    Key(label, BandRead[i]);
                    i = j + 1;
                }
            }
            var note = Text(_attrNums
                ? (_light ? "your FM attribute colours, darker for the light paper, CA / PA ÷ 10" : "your FM attribute colours, CA / PA ÷ 10")
                  + "   ·   bar: out of 200   ·   blue mark: the player opened last"
                : (_light ? "the colours of the CA / PA badge on FM's player profile, darker for the light paper"
                          : "the colours of the CA / PA badge on FM's player profile")
                  + "   ·   bar: out of 200   ·   blue mark: the player opened last", 11f, Ink3);
            Ui.Margin(note, 16f, 0f, 0f, 0f);
            row.Add(note);
            // 0.10.22: the newgen stamp, as the list shows it
            var ng = Stamp("N", 10f);
            ng.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            Ui.Margin(ng, 16f, 0f, 5f, 0f);
            row.Add(ng);
            row.Add(Text("newgen: made by FM in this save", 11f, Ink3));
            // 11 Dec: the loan stamp after a loanee's PLAYING TIME
            var ln = Stamp("L", 10f);
            ln.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            Ui.Margin(ln, 16f, 0f, 5f, 0f);
            row.Add(ln);
            row.Add(Text("on loan: playing time of his own club's contract", 11f, Ink3));
            return row;
        }

        // ------------------------------------------------------------ scroll bars (Skin)

        static readonly List<ScrollView> _scrolls = new();
        static int _scrollMode;   // 0 no bar seen yet, 1 FM's style sheet draws them, 2 drawn here (Flat)

        /// NFHub's scroll bars as FM draws its own (0.10.2: they were Unity's light grey default bars, the brightest
        /// thing on the paper). Every part gets the class of the same part of FM's SIScrollView (FM's UI dumps: a 7px
        /// track, a 4px thumb, no arrow buttons) for FM's style sheet to paint. ScrollTick looks at the first bar shown:
        /// if FM's sheet did not draw it, Flat draws that look here on every NFHub bar.
        public static void Scroll(ScrollView sv)
        {
            if (!Skin || sv is null) return;
            try
            {
                _scrolls.Add(sv);
                if (_scrollMode == 2) { Flat(sv); return; }
                Parts(sv.verticalScroller, true);
                Parts(sv.horizontalScroller, false);
            }
            catch (Exception x) { Log.ErrOnce("NFHub scroll bar", x); }
        }

        static readonly string[] FmScrollClasses = {
            "siscrollview--vertical-scroller", "siscrollview--horizontal-scroller", "siscrollview--repeat-button",
            "siscrollview--repeat-button__low", "siscrollview--repeat-button__high", "siscrollview--slider",
            "siscrollview--slider__vertical", "siscrollview--slider__horizontal", "siscrollview--drag-container",
            "siscrollview--tracker", "siscrollview--dragger-border", "siscrollview--dragger" };

        /// FM's classes off again (before Flat), so a part of FM's sheet that did reach NFHub can't mix in.
        static void Unclass(VisualElement e)
        {
            if (e is null) return;
            foreach (var c in FmScrollClasses) e.RemoveFromClassList(c);
        }

        static void Parts(Scroller s, bool vertical)
        {
            if (s is null) return;
            s.AddToClassList(vertical ? "siscrollview--vertical-scroller" : "siscrollview--horizontal-scroller");
            ArrowButton(s.lowButton, "siscrollview--repeat-button__low");
            ArrowButton(s.highButton, "siscrollview--repeat-button__high");
            var sl = s.slider;
            if (sl is null) return;
            sl.AddToClassList("siscrollview--slider");
            sl.AddToClassList(vertical ? "siscrollview--slider__vertical" : "siscrollview--slider__horizontal");
            Ui.Q(sl, "unity-drag-container", null)?.AddToClassList("siscrollview--drag-container");
            Ui.Q(sl, "unity-tracker", null)?.AddToClassList("siscrollview--tracker");
            Ui.Q(sl, "unity-dragger-border", null)?.AddToClassList("siscrollview--dragger-border");
            Ui.Q(sl, "unity-dragger", null)?.AddToClassList("siscrollview--dragger");
        }

        static void ArrowButton(VisualElement b, string cls)
        {
            if (b is null) return;
            b.AddToClassList("siscrollview--repeat-button");
            b.AddToClassList(cls);
        }

        /// FM's bar drawn here: a faint 7px track, a 4px cream thumb on its far side, no arrow buttons.
        static void Flat(ScrollView sv)
        {
            try { FlatBar(sv.verticalScroller, true); FlatBar(sv.horizontalScroller, false); }
            catch (Exception x) { Log.ErrOnce("NFHub scroll bar (drawn here)", x); }
        }

        static void FlatBar(Scroller s, bool vertical)
        {
            if (s is null) return;
            Unclass(s); Unclass(s.lowButton); Unclass(s.highButton);
            if (vertical) { s.style.width = new StyleLength(7f); s.style.minWidth = new StyleLength(7f); }
            else { s.style.height = new StyleLength(7f); s.style.minHeight = new StyleLength(7f); }
            Ui.Box(s, Line(0.05f), 0f);
            Gone(s.lowButton);
            Gone(s.highButton);
            var sl = s.slider;
            if (sl is null) return;
            Unclass(sl);
            Ui.Margin(sl, 0f, 0f, 0f, 0f);
            foreach (var name in new[] { "unity-drag-container", "unity-tracker" })
            {
                var e = Ui.Q(sl, name, null);
                if (e is null) continue;
                Unclass(e);
                Ui.Box(e, Color.clear, 0f);
                Ui.Margin(e, 0f, 0f, 0f, 0f);
            }
            var db = Ui.Q(sl, "unity-dragger-border", null);
            Unclass(db);
            Gone(db);
            var d = Ui.Q(sl, "unity-dragger", null);
            if (d is null) return;
            Unclass(d);
            Ui.Box(d, Line(0.34f), 2f);
            Ui.Margin(d, 0f, 0f, 0f, 0f);
            if (vertical) { d.style.left = new StyleLength(3f); d.style.width = new StyleLength(4f); }    // Unity sets its top and height
            else { d.style.top = new StyleLength(3f); d.style.height = new StyleLength(4f); }
        }

        static void Gone(VisualElement e)
        {
            if (e is null) return;
            e.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
        }

        /// From NFHub's tick while it is open, until a bar is first shown: did FM's style sheet draw it as FM's own (no
        /// more than 9px wide, no arrow buttons, a thumb that can be seen)? If not, every NFHub bar is drawn here (Flat).
        /// Once; the log says which.
        public static void ScrollTick()
        {
            if (_scrollMode != 0 || !Skin || _scrolls.Count == 0) return;
            try
            {
                foreach (var sv in _scrolls)
                {
                    var vs = sv.verticalScroller;
                    if (vs is null || vs.resolvedStyle.display != DisplayStyle.Flex) continue;
                    float w = vs.resolvedStyle.width;
                    if (w < 0.5f) continue;   // not laid out (a hidden screen) or nothing to scroll
                    float b = vs.lowButton is null ? 0f : vs.lowButton.resolvedStyle.height;
                    var d = vs.slider is null ? null : Ui.Q(vs.slider, "unity-dragger", null);
                    bool thumb = !(d is null) && vs.resolvedStyle.opacity > 0.05f && d.resolvedStyle.opacity > 0.05f
                                 && d.resolvedStyle.visibility == Visibility.Visible
                                 && (d.resolvedStyle.backgroundColor.a > 0.05f || HasPicture(d));
                    bool fm = w <= 9.5f && b <= 1f && thumb;
                    _scrollMode = fm ? 1 : 2;
                    if (!fm) foreach (var s in _scrolls) Flat(s);
                    Log.W(fm ? $"NFHub scroll bars: drawn by FM's style sheet ({w:0}px wide, as FM's own)"
                             : $"NFHub scroll bars: drawn by NFHub (with FM's classes: {w:0}px wide, arrow buttons {b:0}px, thumb {(thumb ? "seen" : "not seen")})");
                    return;
                }
            }
            catch (Exception x)
            {
                _scrollMode = 2;
                Log.ErrOnce("NFHub scroll check", x);
                foreach (var s in _scrolls) Flat(s);
            }
        }

        // ------------------------------------------------------------ the Look button

        static string Wanted()
        {
            try { return string.Equals((Plugin.HubLook?.Value ?? "").Trim(), "Classic", StringComparison.OrdinalIgnoreCase) ? "Classic" : "Skin"; }
            catch { return Skin ? "Skin" : "Classic"; }
        }

        public static string LookButtonText()
        {
            string now = Skin ? "Skin" : "Classic", want = Wanted();
            return want == now ? $"Look: {now}" : $"{want} look after FM restart";
        }

        /// Switches the setting for the next game start (NFHub's screen is built once per start).
        public static void ToggleLook()
        {
            try
            {
                if (Plugin.HubLook == null) return;
                string next = Wanted() == "Classic" ? "Skin" : "Classic";
                Plugin.HubLook.Value = next;   // BepInEx writes the config file at once
                Log.W($"NFHub look set to {next} for the next game start (shown now: {(Skin ? "Skin" : "Classic")})");
            }
            catch (Exception e) { Log.Err("NFHub look switch", e); }
        }

        // ------------------------------------------------------------ once, after the first layout

        static bool _checked;

        /// Once, a moment after NFHub first showed (styles resolved): sheets the skin paints lose their flat edge;
        /// the log says what the skin painted and which fonts the sample labels got.
        public static void LookCheck(params (string what, VisualElement e)[] samples)
        {
            if (!Skin || _checked) return;
            _checked = true;
            try
            {
                int painted = 0;
                foreach (var (sheet, back) in _sheets)
                {
                    if (!HasPicture(back)) continue;
                    painted++;
                    _paintedSheets.Add(sheet);
                    var s = sheet.style;
                    s.borderTopWidth = new StyleFloat(0f); s.borderBottomWidth = new StyleFloat(0f);
                    s.borderLeftWidth = new StyleFloat(0f); s.borderRightWidth = new StyleFloat(0f);
                }
                var sb = new StringBuilder("NFHub look check: paper sheets painted by the skin ");
                sb.Append(painted).Append('/').Append(_sheets.Count);
                sb.Append(", desk ").Append(_desk is null ? "-" : HasPicture(_desk) ? "painted by the skin" : "flat colour");
                foreach (var (what, e) in samples) sb.Append(", ").Append(what).Append(" font ").Append(FontName(e));
                Log.W(sb.ToString());
            }
            catch (Exception x) { Log.ErrOnce("NFHub look check", x); }
            try { PageCheck(); } catch (Exception x) { Log.ErrOnce("NFHub page arrows", x); }
        }

        static bool HasPicture(VisualElement e)
        {
            try
            {
                var bg = e.resolvedStyle.backgroundImage;
                return !(bg.texture is null) || !(bg.sprite is null) || !(bg.vectorImage is null) || !(bg.renderTexture is null);
            }
            catch { return false; }
        }

        static string FontName(VisualElement e)
        {
            try
            {
                if (e is null) return "?";
                var fd = e.resolvedStyle.unityFontDefinition;
                if (!(fd.fontAsset is null)) return fd.fontAsset.name;
                if (!(fd.font is null)) return fd.font.name;
                return "default";
            }
            catch { return "?"; }
        }

        // ------------------------------------------------------------ the user's attribute colours (Jonukas Skin Enhanced)

        // bands high to low; defaults = the user's profile at 0.10.0 (BepInEx/heft-plugin/farben/<.aktiv>.txt)
        static readonly string[] BandNames = { "Elite", "Outstanding", "VeryGood", "Good", "Average", "Competent", "Reasonable", "Unsuited" };
        static readonly Color[] BandText = { C(0xFF0000), C(0xFF0000), C(0x920000), C(0xFCD110), C(0xFCD110), C(0xFFFFFF), C(0xA6A6A6), C(0xA6A6A6) };
        static readonly int[] BandMin = { 20, 16, 15, 12, 10, 7, 4, 0 };
        static readonly string[] ThresholdKeys = { "ThresholdOutstandingElite", "ThresholdVeryGoodOutstanding", "ThresholdGoodVeryGood",
            "ThresholdAverageGood", "ThresholdCompetentAverage", "ThresholdReasonableCompetent", "ThresholdUnsuitedReasonable" };
        static Color PosNatural = C(0x65E53A), PosAccomplished = C(0xC2E028), PosCompetent = C(0xF6CF0C), PosUnconvincing = C(0xF58610);
        static string _profileNote = "(built-in)";
        static Color[] BandRead = (Color[])BandText.Clone();   // BandText as NFHub writes it on the paper (MakeReadable)

        // ------------------------------------------------------------ readable on the paper

        // 3 : 1, the bar for big or bold text: NFHub's coloured numbers are 13-14px in the skin's bold fonts. Higher
        // would turn the user's 16+ red (3.2 : 1) pink and make 15 and 16 look alike.
        const double ReadableContrast = 3.0;

        static double Lin(float x) => x <= 0.04045f ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        static double Lum(Color c) => 0.2126 * Lin(c.r) + 0.7152 * Lin(c.g) + 0.0722 * Lin(c.b);
        static double Contrast(Color a, Color b) { double x = Lum(a), y = Lum(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

        /// A text colour mixed with the skin's cream, a little at a time, until it reads on the paper: it keeps its
        /// family (the user's #920000 for 15, about 1.3 : 1 there, becomes a brick red beside 16's bright red).
        static Color Readable(Color c)
        {
            var cream = C(0xFDF8ED);   // the dark paper's cream (light paper: LightRead)
            c.a = 1f;
            for (int i = 0; i < 30 && Contrast(c, Paper) < ReadableContrast; i++)
                c = new Color(c.r + (cream.r - c.r) * 0.08f, c.g + (cream.g - c.g) * 0.08f, c.b + (cream.b - c.b) * 0.08f, 1f);
            return c;
        }

        static string Hex6(Color c)
        {
            int B(float x) => (int)Math.Round(Math.Max(0f, Math.Min(1f, x)) * 255f);
            return $"#{B(c.r):X2}{B(c.g):X2}{B(c.b):X2}";
        }

        // light paper: a little over 3 : 1, so the colours still read on the header strips and on the marked row
        const double LightContrast = 3.3;

        /// A text colour on light paper. The user's default profile colours have hand-picked darker shades (16+ red
        /// #E00000, 10-14 gold #85700F; white is the ink, light grey the soft grey: each 3 : 1 or more on the paper, the
        /// strips and the marked row, far apart from each other). Other greys: the ink if near white, else kept if they
        /// read, else the soft grey; other colours: darker (same hue) until they read.
        static Color LightRead(Color c)
        {
            c.a = 1f;
            switch (Hex6(c))
            {
                case "#FF0000": return C(0xE00000);
                case "#920000": return C(0x920000);
                case "#FCD110": return C(0x85700F);
                case "#FFFFFF": return Ink;
                case "#A6A6A6": return Ink3;
            }
            float mx = Math.Max(c.r, Math.Max(c.g, c.b)), mn = Math.Min(c.r, Math.Min(c.g, c.b));
            if (mx <= 0f || (mx - mn) / mx < 0.15f)
                return mx >= 0.85f ? Ink : Contrast(c, Paper) >= LightContrast ? c : Ink3;
            for (int i = 0; i < 60 && Contrast(c, Paper) < LightContrast; i++)
                c = new Color(c.r * 0.96f, c.g * 0.96f, c.b * 0.96f, 1f);
            return c;
        }

        /// BandRead from BandText (after LoadProfile; on light paper after ApplyLight); says which colours it changed,
        /// for the log.
        static string MakeReadable()
        {
            var sb = new StringBuilder();
            var read = new Color[BandText.Length];
            for (int i = 0; i < BandText.Length; i++)
            {
                read[i] = _light ? LightRead(BandText[i]) : Readable(BandText[i]);
                bool same = Hex6(read[i]) == Hex6(BandText[i]);
                if (!same && (i == 0 || Hex6(BandText[i]) != Hex6(BandText[i - 1])))
                    sb.Append(sb.Length > 0 ? ", " : "").Append(BandNames[i]).Append(' ').Append(Hex6(BandText[i])).Append(" > ").Append(Hex6(read[i]));
            }
            BandRead = read;
            return sb.ToString();
        }

        static int BandOf(int v)
        {
            for (int i = 0; i < BandMin.Length - 1; i++) if (v >= BandMin[i]) return i;
            return BandMin.Length - 1;
        }

        /// The colour profile Jonukas Skin Enhanced keeps for FM's attribute colours (the one named in .aktiv).
        static void LoadProfile()
        {
            try
            {
                string dir = Path.Combine(BepInEx.Paths.BepInExRootPath, "heft-plugin", "farben");
                string aktiv = Path.Combine(dir, ".aktiv");
                if (!File.Exists(aktiv)) { _profileNote = "(built-in: no Jonukas colour profile)"; return; }
                string name = File.ReadAllText(aktiv).Trim();
                if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { _profileNote = "(built-in: no profile named)"; return; }
                string file = Path.Combine(dir, name + ".txt");
                if (!File.Exists(file)) { _profileNote = $"(built-in: \"{name}\" not found)"; return; }
                var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in File.ReadAllLines(file))
                {
                    var t = line.Trim();
                    if (t.Length == 0 || t[0] == '#') continue;
                    int eq = t.IndexOf('=');
                    if (eq > 0) kv[t.Substring(0, eq).Trim()] = t.Substring(eq + 1).Trim();
                }
                var text = (Color[])BandText.Clone();
                var min = (int[])BandMin.Clone();
                int n = 0;
                for (int i = 0; i < BandNames.Length; i++)
                    if (kv.TryGetValue("TextColour" + BandNames[i], out var tc) && ColorUtility.TryParseHtmlString(tc, out var c) && c.a > 0.05f) { text[i] = c; n++; }
                for (int i = 0; i < ThresholdKeys.Length; i++)
                    if (kv.TryGetValue(ThresholdKeys[i], out var tv) && int.TryParse(tv, out var x) && x >= 1 && x <= 20) { min[i] = x; n++; }
                bool order = true;
                for (int i = 0; i + 1 < min.Length; i++) if (min[i] < min[i + 1]) order = false;
                if (!order) { _profileNote = $"(built-in: \"{name}\" thresholds out of order)"; return; }
                Array.Copy(text, BandText, text.Length);
                Array.Copy(min, BandMin, min.Length);
                Color P(string key, Color fallback) => kv.TryGetValue(key, out var v) && ColorUtility.TryParseHtmlString(v, out var pc) && pc.a > 0.05f ? pc : fallback;
                PosNatural = P("ColourPosNatural", PosNatural);
                PosAccomplished = P("ColourPosAccomplished", PosAccomplished);
                PosCompetent = P("ColourPosCompetent", PosCompetent);
                PosUnconvincing = P("ColourPosUnconvincing", PosUnconvincing);
                _profileNote = $"from \"{name}\" ({n} values)";
            }
            catch (Exception e) { _profileNote = "(built-in: " + e.GetType().Name + ")"; }
        }
    }
}
