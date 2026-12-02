using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Seonyx.Web.Services
{
    /// <summary>
    /// The project's overlay stylesheet (overlay-styles.css, the one the
    /// EPUB bundles) turned into ODT character-style properties, so the
    /// review ODT draws overlays as the EPUB does.
    ///
    ///   - "Overlay" is the base character style: what CSS gives an inline
    ///     overlay with no type (span.overlay).
    ///   - Each overlay type gets "Overlay-{suffix}" (suffix as the EPUB
    ///     class name, RunsToXhtml.NormaliseClassSuffix), with parent
    ///     "Overlay" and only the properties that differ from it. A type
    ///     with no rule of its own gets an empty style, so it shows the base
    ///     look (Amendment 2 section 2.2) and keeps its name for fine-tuning
    ///     in LibreOffice.
    ///
    /// Only selectors made of an optional "span" and the classes "overlay" /
    /// "overlay-{suffix}" are read (.overlay, span.overlay, .overlay-hud,
    /// .overlay.overlay-hud ...). The ODT always uses spans, so aside rules
    /// (whole-paragraph blocks) and anything else are ignored. Rules are
    /// combined as CSS does: !important, then specificity, then source order.
    ///
    /// Mapped: background colour, colour, font family / size / weight /
    /// style / small caps, text-transform, letter-spacing, underline and
    /// line-through, borders and padding. Everything else (border-radius,
    /// margin, line-height, shadows, opacity, images, the font shorthand,
    /// var(), calc(), semi-transparent colours ...) is dropped silently.
    ///
    /// Black and white drops background colour and text colour; fonts and
    /// borders (in their written colour) stay.
    ///
    /// No database access, so it can be tested on its own.
    /// </summary>
    public static class OverlayCssToOdt
    {
        public const string BaseStyleName = "Overlay";

        // Body text of the review ODT, for em lengths.
        private const double BodyPt = 12.0;

        /// <summary>The character style for an overlay type: "Overlay-{suffix}", or "Overlay" when the type has no usable name.</summary>
        public static string StyleNameFor(string overlayType)
        {
            var suffix = RunsToXhtml.NormaliseClassSuffix(overlayType);
            return suffix == null ? BaseStyleName : BaseStyleName + "-" + suffix;
        }

        public class OdtStyle
        {
            public string Name { get; set; }
            /// <summary>Null for the base style.</summary>
            public string ParentName { get; set; }
            /// <summary>Qualified ODT attribute ("fo:color", "style:font-name" ...) to value, in a fixed order.</summary>
            public SortedDictionary<string, string> Properties { get; set; }
        }

        public class FontFace
        {
            public string Name { get; set; }
            /// <summary>roman / swiss / modern, or null.</summary>
            public string Generic { get; set; }
            public bool FixedPitch { get; set; }
        }

        public class Result
        {
            public OdtStyle Base { get; set; }
            /// <summary>One per distinct style name other than "Overlay", sorted by name.</summary>
            public List<OdtStyle> Types { get; set; }
            /// <summary>Fonts the styles name with style:font-name.</summary>
            public List<FontFace> Fonts { get; set; }
        }

        public static Result Build(string css, IEnumerable<string> overlayTypes, bool blackAndWhite)
        {
            var rules = Parse(css ?? "");
            var fonts = new Dictionary<string, FontFace>(StringComparer.OrdinalIgnoreCase);

            var baseProps = ToOdt(Resolve(rules, null), blackAndWhite, fonts);
            var result = new Result
            {
                Base = new OdtStyle { Name = BaseStyleName, Properties = Collapse(baseProps) },
                Types = new List<OdtStyle>()
            };

            var suffixes = (overlayTypes ?? Enumerable.Empty<string>())
                .Select(RunsToXhtml.NormaliseClassSuffix)
                .Where(s => s != null)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(s => s, StringComparer.Ordinal);

            foreach (var suffix in suffixes)
            {
                var typeProps = ToOdt(Resolve(rules, suffix), blackAndWhite, fonts);
                var diff = new SortedDictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in typeProps)
                {
                    string baseValue;
                    if (!baseProps.TryGetValue(kv.Key, out baseValue) || baseValue != kv.Value)
                        diff[kv.Key] = kv.Value;
                }
                result.Types.Add(new OdtStyle
                {
                    Name = BaseStyleName + "-" + suffix,
                    ParentName = BaseStyleName,
                    Properties = Collapse(diff)
                });
            }

            // Only fonts a written style still names.
            var used = new HashSet<string>(
                new[] { result.Base }.Concat(result.Types)
                    .SelectMany(s => s.Properties)
                    .Where(kv => kv.Key == "style:font-name")
                    .Select(kv => kv.Value),
                StringComparer.OrdinalIgnoreCase);
            result.Fonts = fonts.Values.Where(f => used.Contains(f.Name))
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
            return result;
        }

        // =====================================================================
        // Parsing
        // =====================================================================

        private class Declaration
        {
            public string Property;   // longhand, lower case
            public string Value;
            public bool Important;
            public int Specificity;
            public int Order;
            public string Suffix;     // null = applies to every overlay; else only that type
            public bool AnyType;      // selector has no overlay-x class
        }

        private class Rule
        {
            public List<string> Selectors = new List<string>();
            public List<KeyValuePair<string, string>> Declarations = new List<KeyValuePair<string, string>>();
        }

        private static readonly Regex Comment = new Regex(@"/\*.*?\*/", RegexOptions.Singleline);
        private static readonly Regex SelectorShape = new Regex(@"^(span)?((?:\.[A-Za-z0-9_-]+)+)$", RegexOptions.IgnoreCase);

        private static List<Declaration> Parse(string css)
        {
            css = Comment.Replace(css, " ");
            var rules = new List<Rule>();
            int i = 0;
            while (i < css.Length)
            {
                int open = IndexOutsideQuotes(css, '{', i);
                if (open < 0) break;
                var prelude = css.Substring(i, open - i).Trim();
                int close = MatchingBrace(css, open);
                if (close < 0) break;
                var body = css.Substring(open + 1, close - open - 1);
                i = close + 1;

                // @media, @font-face ...: not used for the ODT.
                if (prelude.StartsWith("@", StringComparison.Ordinal)) continue;
                // A nested block inside a plain rule is not CSS we read.
                if (body.IndexOf('{') >= 0) continue;

                var rule = new Rule();
                rule.Selectors.AddRange(SplitOutsideQuotes(prelude, ',').Select(s => s.Trim()).Where(s => s.Length > 0));
                foreach (var decl in SplitOutsideQuotes(body, ';'))
                {
                    int colon = decl.IndexOf(':');
                    if (colon <= 0) continue;
                    var name = decl.Substring(0, colon).Trim().ToLowerInvariant();
                    var value = decl.Substring(colon + 1).Trim();
                    if (name.Length == 0 || value.Length == 0) continue;
                    rule.Declarations.Add(new KeyValuePair<string, string>(name, value));
                }
                rules.Add(rule);
            }

            var result = new List<Declaration>();
            int order = 0;
            foreach (var rule in rules)
            {
                foreach (var selector in rule.Selectors)
                {
                    var m = SelectorShape.Match(selector);
                    if (!m.Success) continue;
                    var classes = m.Groups[2].Value.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
                    string suffix = null;
                    bool ok = true;
                    foreach (var c in classes)
                    {
                        if (c == "overlay") continue;
                        if (c.StartsWith("overlay-", StringComparison.Ordinal) && c.Length > "overlay-".Length)
                        {
                            var s = c.Substring("overlay-".Length);
                            if (suffix != null && suffix != s) { ok = false; break; }   // two types: matches nothing
                            suffix = s;
                            continue;
                        }
                        ok = false;   // some other class
                        break;
                    }
                    if (!ok) continue;
                    int specificity = classes.Length * 10 + (m.Groups[1].Success ? 1 : 0);

                    foreach (var d in rule.Declarations)
                    {
                        var value = d.Value;
                        bool important = false;
                        var imp = Regex.Match(value, @"!\s*important\s*$", RegexOptions.IgnoreCase);
                        if (imp.Success)
                        {
                            important = true;
                            value = value.Substring(0, imp.Index).Trim();
                        }
                        foreach (var lh in Expand(d.Key, value))
                        {
                            result.Add(new Declaration
                            {
                                Property = lh.Key, Value = lh.Value, Important = important,
                                Specificity = specificity, Order = order, Suffix = suffix, AnyType = suffix == null
                            });
                        }
                        order++;
                    }
                }
            }
            return result;
        }

        private static int IndexOutsideQuotes(string s, char target, int from)
        {
            char quote = '\0';
            for (int i = from; i < s.Length; i++)
            {
                char c = s[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if (c == '"' || c == '\'') { quote = c; continue; }
                if (c == target) return i;
            }
            return -1;
        }

        private static int MatchingBrace(string s, int open)
        {
            int depth = 0;
            char quote = '\0';
            for (int i = open; i < s.Length; i++)
            {
                char c = s[i];
                if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
                if (c == '"' || c == '\'') { quote = c; continue; }
                if (c == '{') depth++;
                else if (c == '}' && --depth == 0) return i;
            }
            return -1;
        }

        private static List<string> SplitOutsideQuotes(string s, char sep)
        {
            var parts = new List<string>();
            var sb = new StringBuilder();
            char quote = '\0';
            int paren = 0;
            foreach (char c in s)
            {
                if (quote != '\0') { if (c == quote) quote = '\0'; sb.Append(c); continue; }
                if (c == '"' || c == '\'') { quote = c; sb.Append(c); continue; }
                if (c == '(') paren++;
                if (c == ')' && paren > 0) paren--;
                if (c == sep && paren == 0) { parts.Add(sb.ToString()); sb.Clear(); continue; }
                sb.Append(c);
            }
            parts.Add(sb.ToString());
            return parts;
        }

        // Value tokens split on spaces, keeping rgb(...) and quoted names whole.
        private static List<string> Tokens(string value)
        {
            var tokens = new List<string>();
            var sb = new StringBuilder();
            char quote = '\0';
            int paren = 0;
            foreach (char c in value)
            {
                if (quote != '\0') { sb.Append(c); if (c == quote) quote = '\0'; continue; }
                if (c == '"' || c == '\'') { quote = c; sb.Append(c); continue; }
                if (c == '(') paren++;
                if (c == ')' && paren > 0) paren--;
                if (char.IsWhiteSpace(c) && paren == 0)
                {
                    if (sb.Length > 0) { tokens.Add(sb.ToString()); sb.Clear(); }
                    continue;
                }
                sb.Append(c);
            }
            if (sb.Length > 0) tokens.Add(sb.ToString());
            return tokens;
        }

        // =====================================================================
        // Shorthands to longhands
        // =====================================================================

        private static readonly string[] Sides = { "top", "right", "bottom", "left" };

        private static readonly HashSet<string> BorderStyles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "none", "hidden", "solid", "dotted", "dashed", "double", "groove", "ridge", "inset", "outset" };

        private static readonly HashSet<string> Passed = new HashSet<string>(StringComparer.Ordinal)
        {
            "background-color", "color", "font-family", "font-size", "font-weight", "font-style",
            "font-variant", "text-transform", "letter-spacing", "text-decoration", "text-decoration-line"
        };

        private static IEnumerable<KeyValuePair<string, string>> Expand(string name, string value)
        {
            if (Passed.Contains(name))
            {
                yield return Pair(name == "text-decoration-line" ? "text-decoration" : name, value);
                yield break;
            }

            if (name == "background")
            {
                // Only its colour is mapped; "none" leaves no fill.
                var toks = Tokens(value);
                if (toks.Count == 1 && toks[0].Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    yield return Pair("background-color", "transparent");
                    yield break;
                }
                var colour = toks.FirstOrDefault(t => ParseColour(t) != null);
                // A colour that can't be mapped (semi-transparent, hsl ...):
                // drop the whole declaration rather than guess.
                if (colour == null && toks.Any(LooksLikeColour)) yield break;
                // CSS resets the colour to transparent when the shorthand
                // names none (e.g. background: url(x)).
                yield return Pair("background-color", colour ?? "transparent");
                yield break;
            }

            if (name == "padding")
            {
                var four = Four(Tokens(value));
                if (four == null) yield break;
                for (int i = 0; i < 4; i++) yield return Pair("padding-" + Sides[i], four[i]);
                yield break;
            }
            if (name.StartsWith("padding-", StringComparison.Ordinal) && Sides.Contains(name.Substring(8)))
            {
                yield return Pair(name, value);
                yield break;
            }

            if (name == "border" || (name.StartsWith("border-", StringComparison.Ordinal) && Sides.Contains(name.Substring(7))))
            {
                // Shorthand: anything not given goes back to its initial value.
                string width = "medium", style = "none", colour = "currentcolor";
                foreach (var t in Tokens(value))
                {
                    if (BorderStyles.Contains(t)) style = t.ToLowerInvariant();
                    else if (ParseColour(t) != null || t.Equals("currentcolor", StringComparison.OrdinalIgnoreCase)) colour = t;
                    else width = t;
                }
                var sides = name == "border" ? Sides : new[] { name.Substring(7) };
                foreach (var side in sides)
                {
                    yield return Pair("border-" + side + "-width", width);
                    yield return Pair("border-" + side + "-style", style);
                    yield return Pair("border-" + side + "-color", colour);
                }
                yield break;
            }

            foreach (var part in new[] { "width", "style", "color" })
            {
                if (name == "border-" + part)
                {
                    var four = Four(Tokens(value));
                    if (four == null) yield break;
                    for (int i = 0; i < 4; i++) yield return Pair("border-" + Sides[i] + "-" + part, four[i]);
                    yield break;
                }
                foreach (var side in Sides)
                {
                    if (name == "border-" + side + "-" + part)
                    {
                        yield return Pair(name, value);
                        yield break;
                    }
                }
            }
            // Anything else cannot be mapped: dropped.
        }

        private static KeyValuePair<string, string> Pair(string k, string v)
        {
            return new KeyValuePair<string, string>(k, v);
        }

        // CSS 1-4 value box shorthand to top, right, bottom, left.
        private static string[] Four(List<string> t)
        {
            switch (t.Count)
            {
                case 1: return new[] { t[0], t[0], t[0], t[0] };
                case 2: return new[] { t[0], t[1], t[0], t[1] };
                case 3: return new[] { t[0], t[1], t[2], t[1] };
                case 4: return new[] { t[0], t[1], t[2], t[3] };
                default: return null;
            }
        }

        // =====================================================================
        // Cascade
        // =====================================================================

        // Effective longhands for a span with classes "overlay" and, when
        // suffix is not null, "overlay-{suffix}".
        private static Dictionary<string, string> Resolve(List<Declaration> decls, string suffix)
        {
            var winners = new Dictionary<string, Declaration>(StringComparer.Ordinal);
            foreach (var d in decls)
            {
                if (!d.AnyType && d.Suffix != suffix) continue;
                Declaration current;
                if (!winners.TryGetValue(d.Property, out current) || Beats(d, current))
                    winners[d.Property] = d;
            }
            return winners.ToDictionary(kv => kv.Key, kv => kv.Value.Value, StringComparer.Ordinal);
        }

        private static bool Beats(Declaration a, Declaration b)
        {
            if (a.Important != b.Important) return a.Important;
            if (a.Specificity != b.Specificity) return a.Specificity > b.Specificity;
            return a.Order > b.Order;
        }

        // =====================================================================
        // Longhands to ODT properties
        // =====================================================================

        // Per-side keys ("fo:border-top", "fo:padding-left" ...); Collapse
        // turns four equal sides into fo:border / fo:padding at the end.
        private static Dictionary<string, string> ToOdt(Dictionary<string, string> css, bool blackAndWhite,
            Dictionary<string, FontFace> fonts)
        {
            var odt = new Dictionary<string, string>(StringComparer.Ordinal);
            string v;

            // Font size first: em lengths below are measured against it.
            double scale = 1.0;
            if (css.TryGetValue("font-size", out v))
            {
                string size;
                if (FontSize(v, out size, out scale)) odt["fo:font-size"] = size;
            }

            string textColour = null;
            if (css.TryGetValue("color", out v)) textColour = ParseColour(v);
            if (!blackAndWhite)
            {
                if (textColour != null && textColour != "transparent") odt["fo:color"] = textColour;
                if (css.TryGetValue("background-color", out v))
                {
                    var bg = ParseColour(v);
                    if (bg != null) odt["fo:background-color"] = bg;
                }
            }

            if (css.TryGetValue("font-family", out v))
            {
                var font = FontFor(v);
                if (font != null)
                {
                    if (!fonts.ContainsKey(font.Name)) fonts[font.Name] = font;
                    odt["style:font-name"] = font.Name;
                }
            }

            if (css.TryGetValue("font-weight", out v))
            {
                var w = v.Trim().ToLowerInvariant();
                if (w == "normal" || w == "bold" || Regex.IsMatch(w, "^[1-9]00$")) odt["fo:font-weight"] = w;
            }
            if (css.TryGetValue("font-style", out v))
            {
                var s = v.Trim().ToLowerInvariant();
                if (s == "normal" || s == "italic" || s == "oblique") odt["fo:font-style"] = s;
            }
            if (css.TryGetValue("font-variant", out v))
            {
                var s = v.Trim().ToLowerInvariant();
                if (s == "normal" || s == "small-caps") odt["fo:font-variant"] = s;
            }
            if (css.TryGetValue("text-transform", out v))
            {
                var s = v.Trim().ToLowerInvariant();
                if (s == "none" || s == "uppercase" || s == "lowercase" || s == "capitalize") odt["fo:text-transform"] = s;
            }
            if (css.TryGetValue("letter-spacing", out v))
            {
                if (v.Trim().Equals("normal", StringComparison.OrdinalIgnoreCase)) odt["fo:letter-spacing"] = "normal";
                else
                {
                    double pt;
                    if (LengthPt(v, scale, out pt)) odt["fo:letter-spacing"] = Pt(pt);
                }
            }
            if (css.TryGetValue("text-decoration", out v))
            {
                var toks = Tokens(v.ToLowerInvariant());
                if (toks.Contains("none"))
                {
                    odt["style:text-underline-style"] = "none";
                    odt["style:text-line-through-style"] = "none";
                }
                else
                {
                    if (toks.Contains("underline"))
                    {
                        odt["style:text-underline-style"] = "solid";
                        odt["style:text-underline-width"] = "auto";
                        odt["style:text-underline-color"] = "font-color";
                    }
                    if (toks.Contains("line-through")) odt["style:text-line-through-style"] = "solid";
                }
            }

            foreach (var side in Sides)
            {
                string w, s, c;
                bool any = css.TryGetValue("border-" + side + "-width", out w)
                         | css.TryGetValue("border-" + side + "-style", out s)
                         | css.TryGetValue("border-" + side + "-color", out c);
                if (any)
                {
                    var border = Border(w ?? "medium", s ?? "none", c ?? "currentcolor", textColour, blackAndWhite, scale);
                    if (border != null) odt["fo:border-" + side] = border;
                }

                if (css.TryGetValue("padding-" + side, out v))
                {
                    double pt;
                    if (LengthPt(v, scale, out pt) && pt >= 0) odt["fo:padding-" + side] = Pt(pt);
                }
            }
            return odt;
        }

        private static string Border(string width, string style, string colour, string textColour,
            bool blackAndWhite, double scale)
        {
            style = style.Trim().ToLowerInvariant();
            if (!BorderStyles.Contains(style)) return null;
            if (style == "none" || style == "hidden") return "none";

            double pt;
            var w = width.Trim().ToLowerInvariant();
            if (w == "thin") pt = 0.75;
            else if (w == "medium") pt = 2.25;
            else if (w == "thick") pt = 3.75;
            else if (!LengthPt(w, scale, out pt)) return null;
            if (pt <= 0) return "none";

            string c;
            if (colour.Trim().Equals("currentcolor", StringComparison.OrdinalIgnoreCase))
                c = blackAndWhite || textColour == null || textColour == "transparent" ? "#000000" : textColour;
            else
                c = ParseColour(colour);
            if (c == null || c == "transparent") return null;

            // ODT border styles are the XSL-FO ones; LibreOffice has no
            // groove/ridge/inset/outset look for character borders.
            if (style != "solid" && style != "dotted" && style != "dashed" && style != "double") style = "solid";
            return Pt(pt) + " " + style + " " + c;
        }

        // Four equal sides become one fo:border / fo:padding.
        private static SortedDictionary<string, string> Collapse(Dictionary<string, string> props)
        {
            return Collapse(new SortedDictionary<string, string>(props, StringComparer.Ordinal));
        }

        private static SortedDictionary<string, string> Collapse(SortedDictionary<string, string> props)
        {
            var result = new SortedDictionary<string, string>(props, StringComparer.Ordinal);
            foreach (var box in new[] { "fo:border", "fo:padding" })
            {
                var values = Sides.Select(s => { string x; return result.TryGetValue(box + "-" + s, out x) ? x : null; }).ToList();
                if (values.All(x => x != null) && values.Distinct().Count() == 1)
                {
                    foreach (var s in Sides) result.Remove(box + "-" + s);
                    result[box] = values[0];
                }
            }
            return result;
        }

        // =====================================================================
        // Values
        // =====================================================================

        private static readonly Regex Number = new Regex(@"^([+-]?(?:\d+\.?\d*|\.\d+))([a-z%]*)$", RegexOptions.IgnoreCase);

        private static bool FontSize(string value, out string odt, out double scale)
        {
            odt = null;
            scale = 1.0;
            var v = value.Trim().ToLowerInvariant();
            if (v == "smaller") { odt = "83%"; scale = 0.83; return true; }
            if (v == "larger") { odt = "120%"; scale = 1.2; return true; }
            var m = Number.Match(v);
            if (!m.Success) return false;
            double n = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (n <= 0) return false;
            switch (m.Groups[2].Value)
            {
                case "em":
                case "rem":
                    scale = n; odt = Num(n * 100) + "%"; return true;
                case "%":
                    scale = n / 100; odt = Num(n) + "%"; return true;
                case "pt":
                    scale = n / BodyPt; odt = Pt(n); return true;
                case "px":
                    scale = n * 0.75 / BodyPt; odt = Pt(n * 0.75); return true;
                default:
                    return false;
            }
        }

        // A length in points; em is measured against the overlay's own size.
        private static bool LengthPt(string value, double scale, out double pt)
        {
            pt = 0;
            var m = Number.Match(value.Trim().ToLowerInvariant());
            if (!m.Success) return false;
            double n = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            switch (m.Groups[2].Value)
            {
                case "":
                    if (n != 0) return false;
                    pt = 0; return true;
                case "pt": pt = n; return true;
                case "px": pt = n * 0.75; return true;
                case "em": pt = n * BodyPt * scale; return true;
                case "rem": pt = n * BodyPt; return true;
                case "in": pt = n * 72; return true;
                case "cm": pt = n * 72 / 2.54; return true;
                case "mm": pt = n * 72 / 25.4; return true;
                default: return false;
            }
        }

        private static string Pt(double pt)
        {
            return Num(pt) + "pt";
        }

        private static string Num(double n)
        {
            return Math.Round(n, 2).ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static readonly Dictionary<string, string> Named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "black", "#000000" }, { "white", "#ffffff" }, { "red", "#ff0000" }, { "green", "#008000" },
            { "lime", "#00ff00" }, { "blue", "#0000ff" }, { "yellow", "#ffff00" }, { "cyan", "#00ffff" },
            { "aqua", "#00ffff" }, { "magenta", "#ff00ff" }, { "fuchsia", "#ff00ff" }, { "gray", "#808080" },
            { "grey", "#808080" }, { "silver", "#c0c0c0" }, { "maroon", "#800000" }, { "olive", "#808000" },
            { "navy", "#000080" }, { "purple", "#800080" }, { "teal", "#008080" }, { "orange", "#ffa500" },
            { "pink", "#ffc0cb" }, { "brown", "#a52a2a" }, { "gold", "#ffd700" }, { "darkgray", "#a9a9a9" },
            { "darkgrey", "#a9a9a9" }, { "lightgray", "#d3d3d3" }, { "lightgrey", "#d3d3d3" },
            { "darkred", "#8b0000" }, { "darkgreen", "#006400" }, { "darkblue", "#00008b" },
            { "lightblue", "#add8e6" }, { "lightyellow", "#ffffe0" }, { "beige", "#f5f5dc" },
            { "ivory", "#fffff0" }, { "khaki", "#f0e68c" }, { "crimson", "#dc143c" }, { "indigo", "#4b0082" },
            { "violet", "#ee82ee" }, { "coral", "#ff7f50" }, { "salmon", "#fa8072" }, { "tomato", "#ff6347" },
            { "steelblue", "#4682b4" }, { "slategray", "#708090" }, { "slategrey", "#708090" },
            { "whitesmoke", "#f5f5f5" }, { "gainsboro", "#dcdcdc" }, { "lavender", "#e6e6fa" },
            { "transparent", "transparent" }
        };

        private static readonly Regex Rgb = new Regex(
            @"^rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*(?:,\s*([\d.]+)\s*)?\)$", RegexOptions.IgnoreCase);

        private static bool LooksLikeColour(string token)
        {
            var t = token.Trim().ToLowerInvariant();
            return t.StartsWith("#") || t.StartsWith("rgb") || t.StartsWith("hsl") || t.StartsWith("hwb")
                || t.StartsWith("lab(") || t.StartsWith("lch(") || t.StartsWith("oklab") || t.StartsWith("oklch")
                || t.StartsWith("color(");
        }

        /// <summary>"#rrggbb", "transparent", or null when it can't be mapped.</summary>
        private static string ParseColour(string value)
        {
            var v = (value ?? "").Trim();
            if (v.Length == 0) return null;
            if (v[0] == '#')
            {
                var hex = v.Substring(1).ToLowerInvariant();
                if (!Regex.IsMatch(hex, "^[0-9a-f]+$")) return null;
                if (hex.Length == 3) return "#" + hex[0] + hex[0] + hex[1] + hex[1] + hex[2] + hex[2];
                if (hex.Length == 6) return "#" + hex;
                return null;   // #rgba / #rrggbbaa: transparency can't be mapped
            }
            string named;
            if (Named.TryGetValue(v, out named)) return named;
            var m = Rgb.Match(v);
            if (m.Success)
            {
                if (m.Groups[4].Success)
                {
                    double a;
                    if (!double.TryParse(m.Groups[4].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out a)) return null;
                    if (a == 0) return "transparent";
                    if (a < 1) return null;
                }
                int r = int.Parse(m.Groups[1].Value), g = int.Parse(m.Groups[2].Value), b = int.Parse(m.Groups[3].Value);
                if (r > 255 || g > 255 || b > 255) return null;
                return "#" + r.ToString("x2") + g.ToString("x2") + b.ToString("x2");
            }
            return null;
        }

        // The first family listed; generic families become a common font.
        private static FontFace FontFor(string value)
        {
            var first = SplitOutsideQuotes(value, ',').Select(f => f.Trim().Trim('"', '\'').Trim()).FirstOrDefault(f => f.Length > 0);
            if (first == null) return null;
            switch (first.ToLowerInvariant())
            {
                case "sans-serif": return new FontFace { Name = "Arial", Generic = "swiss" };
                case "serif": return new FontFace { Name = "Times New Roman", Generic = "roman" };
                case "monospace": return new FontFace { Name = "Courier New", Generic = "modern", FixedPitch = true };
                case "inherit":
                case "initial":
                case "unset":
                    return null;
            }
            if (first.IndexOf('(') >= 0) return null;   // var() ...
            return new FontFace { Name = first };
        }
    }
}
